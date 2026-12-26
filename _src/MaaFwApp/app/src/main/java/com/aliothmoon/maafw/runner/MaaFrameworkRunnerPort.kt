package com.aliothmoon.maafw.runner

import android.os.Process
import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.IMaaRunnerCallback
import com.aliothmoon.maafw.ITextInputSink
import com.aliothmoon.maafw.RemoteService
import com.aliothmoon.maafw.constant.AppPaths
import com.aliothmoon.maafw.constant.DefaultDisplayConfig
import com.aliothmoon.maafw.constant.PrivilegedGrant
import com.aliothmoon.maafw.domain.RemoteBackend
import com.aliothmoon.maafw.domain.RunMode
import com.aliothmoon.maafw.domain.VirtualDisplayBackend
import com.aliothmoon.maafw.i18n.UiText
import com.aliothmoon.maafw.i18n.uiTextFromFramework
import com.aliothmoon.maafw.i18n.uiTextOf
import com.aliothmoon.maafw.privileged.DISPLAY_CALL_TIMEOUT_MS
import com.aliothmoon.maafw.privileged.PrivilegedServicePort
import com.aliothmoon.maafw.privileged.PrivilegedServiceState
import com.aliothmoon.maafw.privileged.RemoteAccessPort
import com.aliothmoon.maafw.privileged.RemoteCallStuckException
import com.aliothmoon.maafw.privileged.START_DISPLAY_TIMEOUT_MS
import com.aliothmoon.maafw.privileged.ServiceConnectResult
import com.aliothmoon.maafw.privileged.message
import com.aliothmoon.maafw.privileged.remoteAccessMessage
import com.aliothmoon.maafw.privileged.remoteAccessMessageOrNull
import com.aliothmoon.maafw.project.PiInstaller
import com.aliothmoon.maafw.remote.AgentRuntimeDescriptor
import com.aliothmoon.maafw.remote.AgentRuntimeEntry
import com.aliothmoon.maafw.schedule.WakeUnlockAgentBridge
import com.aliothmoon.maafw.MaaDispatchers
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.flow.updateAndGet
import kotlinx.coroutines.withContext
import timber.log.Timber
import java.io.File

/**
 * RunnerPort 的真实实现：本对象跑在 app 进程，MaaFramework 实例在特权进程里，两者经 binder 通信
 * 这里不持有任何 native handle，也不理解 C API 调用序列（docs/privileged-runtime.md §6）
 */
class MaaFrameworkRunnerPort(
    private val installer: PiInstaller,
    /** 本包 APK 的绝对路径；特权进程从中读 agent 运行时的 assets */
    private val apkPath: String,
    /** 已解压的 native 库目录；agent child 靠它 dlopen libMaaAgentServer.so 及其依赖 */
    private val nativeLibraryDir: String,
    /** 每轮开始时现读，不缓存：用户可能在两轮之间改了运行模式 */
    private val runMode: () -> RunMode,
    /** 同上：分辨率预设可能两轮之间被改 */
    private val resolutionPreset: () -> ResolutionPreset,
    /** 同上：后台虚拟屏后端（Legacy / VDM）可能两轮之间被改 */
    private val virtualDisplayBackend: () -> VirtualDisplayBackend = { VirtualDisplayBackend.LEGACY },
    /** 调试模式：传给特权进程 setup 的 isDebug，开启 MaaFramework 详细日志 */
    private val debugMode: () -> Boolean,
    /** 同上：出错存图可能两轮之间被改，每轮 setup 后现读 */
    private val saveOnError: () -> Boolean,
    private val scope: CoroutineScope,
    private val servicePort: PrivilegedServicePort,
    private val accessPort: RemoteAccessPort,
    private val wakeUnlockBridge: WakeUnlockAgentBridge,
    /** 取值函数而不是实例：sink → RunJournal → FocusDispatcher → RunnerPort 成环，构造时解析会栈溢出 */
    private val textInputSink: () -> ITextInputSink,
    private val webViewHost: WebViewHost,
    /** 开跑前刷新本应用省电白名单与后台不受限用 */
    private val packageName: String = "",
    private val appUid: Int = 0,
) : RunnerPort {

    private val _state = MutableStateFlow(RunnerState())
    override val state: StateFlow<RunnerState> = _state.asStateFlow()

    // binder 线程上只能 tryEmit，有限容量在 app 被后台节流时会丢 focus 与 agent 行；缓冲按需增长
    private val _events = MutableSharedFlow<RunnerEventEnvelope>(extraBufferCapacity = Int.MAX_VALUE)
    override val events: Flow<RunnerEventEnvelope> = _events.asSharedFlow()

    /**
     * 配方给 agent 起的显示名，按序号对应；与特权进程读的是同一个 APK 里的同一份描述
     * 在 app 侧就地查而不经 binder 传：回调的签名一改，挺过升级的旧特权进程就会解错参数
     */
    private val agentRuntimes: List<AgentRuntimeEntry> by lazy {
        runCatching { AgentRuntimeDescriptor.readFromApk(apkPath)?.runtimes }
            .onFailure { Timber.w(it, "agent runtime descriptor unreadable, agent names fall back to executables") }
            .getOrNull()
            .orEmpty()
    }

    private fun agentName(index: Int): String? = agentRuntimes.getOrNull(index)?.name

    private fun agentLaunchFailure(index: Int?): UiText {
        val failed = index?.let {
            val entry = agentRuntimes.getOrNull(it)
            uiTextOf(R.string.msg_fail_agent_launch, agentLabel(entry?.name, entry?.executable.orEmpty(), it))
        } ?: uiTextOf(R.string.msg_fail_agent_launch_any)
        return withDebugHint(failed)
    }

    /** agent 自己的输出要调试模式才收 */
    private fun withDebugHint(failed: UiText): UiText =
        if (debugMode()) failed else uiTextOf(R.string.msg_fail_debug_hint, failed)

    init {
        // 特权进程没了 onFinished 就永远不会来，phase 卡在 Running，configurationLocked
        // 跟着卡死，UI 全灰且再也发不起下一轮。没了不只 Died 一种：主动 unbind 与换身份重起
        // 都会 destroy 远端，而死亡通知在那之前就解绑了，状态只落到 Disconnected / Connecting
        scope.launch {
            servicePort.serviceState.collect { serviceState ->
                val current = _state.value
                val executionId = current.activeExecution?.executionId ?: return@collect
                if (current.phase.isBusy && remoteGone(serviceState, current.phase)) {
                    // 只认独立特权进程的断连。它已退出时，才额外确认 Shizuku 是否也停了，供提示重连。
                    // 问配置的后端：发 Died 之前 currentBackend 已清掉
                    val shizukuGone = serviceState == PrivilegedServiceState.Died &&
                        accessPort.state.value.configuredBackend == RemoteBackend.SHIZUKU &&
                        accessPort.awaitShizukuGone()
                    val reason = if (shizukuGone) {
                        uiTextOf(R.string.service_died_shizuku_stopped)
                    } else {
                        uiTextOf(R.string.msg_fail_privileged_exited)
                    }
                    abortRun(
                        executionId, reason,
                        "privileged process gone mid-run ($serviceState, shizukuGone=$shizukuGone), forcing abort",
                        disconnected = serviceState != PrivilegedServiceState.Died,
                    )
                }
            }
        }
        scope.launch { reconcileWhileRunning() }
    }

    /**
     * 定期反问特权进程「还在跑吗」，答否就收回执行态
     *
     * 状态全靠回调推进，`onFinished` 丢一次 phase 就永久卡在 Running。死亡通知只兜得住
     * 进程没了这一种丢法，binder 拥塞丢包、远端异常没走到 finally 都兜不住，这里是通用的
     * 那条兜底（桌面端 MXU 干脆全程只认 `MaaTaskerRunning` 的现查结果）
     *
     * Preparing 时 startRun 还没发出去，那边本来就没在跑，不问。
     * Stopping 也要问：PostStop 之后 onFinished 丢了，phase 会永远停在 Stopping
     */
    private suspend fun reconcileWhileRunning() {
        _state.map { it.phase to it.activeExecution?.executionId }.distinctUntilChanged().collectLatest { (phase, executionId) ->
            if (executionId == null || (phase != RunnerPhase.Running && phase != RunnerPhase.Stopping)) return@collectLatest
            while (true) {
                delay(RECONCILE_INTERVAL_MS)
                if (remoteRunning() != false) continue
                delay(RECONCILE_GRACE_MS)
                // onFinished 在宽限期内落地了，一切正常
                if (!_state.value.phase.isBusy) return@collectLatest
                if (remoteRunning() != false) continue
                abortRun(
                    executionId, uiTextOf(R.string.msg_fail_privileged_reported_finished),
                    "reconciliation found run already finished but result missing, forcing abort",
                )
                return@collectLatest
            }
        }
    }

    /**
     * Preparing 里 `start` 自己在连：换后端时 `connect` 会先 unbind 再重绑，冒出来的
     * Disconnected / Connecting 是正常过程，那时收回执行态会让 `start` 在新进程上投出孤儿轮；
     * 这段的失败由 `start` 自己的错误路径收。投出去之后再见到它们，只能是远端被 destroy 了
     */
    private fun remoteGone(serviceState: PrivilegedServiceState, phase: RunnerPhase): Boolean = when (serviceState) {
        PrivilegedServiceState.Died -> true
        PrivilegedServiceState.Disconnected, PrivilegedServiceState.Connecting ->
            phase == RunnerPhase.Running || phase == RunnerPhase.Stopping
        else -> false
    }

    /** null = 问不出来（没连上或调用失败），不能据此判定，只有明确的 false 才算数 */
    private suspend fun remoteRunning(): Boolean? = withContext(MaaDispatchers.IO) {
        runCatching { servicePort.serviceOrNull()?.isRunning() }.getOrNull()
    }

    // startRun 只表示远端接单，加载资源与启动 agent 都在首个 onTaskStarted 之前。
    private fun ActiveExecution.failureStage(): FailureStage =
        if (currentTaskName == null && taskResults.isEmpty()) FailureStage.PREPARING else FailureStage.RUNNING

    /** 死讯诊断和对账都可能挂起，回来时只能收回原来那轮，且只有抢到终态才做收尾。 */
    private fun abortRun(executionId: String, resultReason: UiText, logMessage: String, disconnected: Boolean = false) {
        while (true) {
            val current = _state.value
            val execution = current.activeExecution ?: return
            if (!current.phase.isBusy || execution.executionId != executionId) return
            val stage = if (disconnected) FailureStage.DISCONNECTED else execution.failureStage()
            val result = ExecutionResult.Failed(resultReason, execution.taskResults, stage)
            if (!_state.compareAndSet(current, RunnerState(phase = RunnerPhase.Idle, latestResult = result))) continue
            webViewHost.close(executionId)
            _events.tryEmit(RunnerEventEnvelope(executionId, execution.currentTaskLabel, RunnerEvent.ExecutionFinished(result)))
            Timber.w(logMessage)
            return
        }
    }

    /**
     * JVM 单测里 [IMaaRunnerCallback.Stub] 会调未 mock 的 Binder.attachInterface
     * 测 start/stop/对账时换成空操作，避免为测 phase 去构造 AIDL Stub
     */
    internal var bindRunnerCallback: (RemoteService, ExecutionCallback) -> Unit = { service, callback ->
        service.setRunnerCallback(
            object : IMaaRunnerCallback.Stub() {
                override fun onEvent(message: String?, detailsJson: String?) =
                    callback.onEvent(message, detailsJson)

                override fun onAgentOutput(line: String?, fromStderr: Boolean) =
                    callback.onAgentOutput(line, fromStderr)

                override fun onAgentConnected(index: Int, total: Int, exec: String?) =
                    callback.onAgentConnected(index, total, exec)

                override fun onAgentExited(index: Int, exec: String?, exitCode: Int, crashReport: String?) =
                    callback.onAgentExited(index, exec, exitCode, crashReport)

                override fun onTaskStarted(taskName: String?, index: Int, total: Int) =
                    callback.onTaskStarted(taskName, index, total)

                override fun onTaskFinished(taskName: String?, success: Boolean, message: String?, cancelled: Boolean) =
                    callback.onTaskFinished(taskName, success, message, cancelled)

                override fun onFinished(outcome: Int, reason: String?) =
                    callback.onFinished(outcome, reason)

                override fun onWebViewRequested(id: Long, url: String, script: String, output: String, deadlineMs: Long) =
                    callback.onWebViewRequested(service, id, url, script, output, deadlineMs)

                override fun onWebViewClosed(id: Long) = callback.onWebViewClosed(id)
            },
        )
    }

    /** 按轮新建，排队中的旧轮调用改不动新一轮；同一 Stub 的 oneway 调用按序到达，收到时的 [taskLabel] 就是事件所属任务 */
    internal inner class ExecutionCallback(
        val executionId: String,
        private val taskLabels: Map<String, String>,
    ) {
        @Volatile
        private var taskLabel: String? = null

        @Volatile
        private var taskIndex: Int = -1

        fun onWebViewRequested(service: RemoteService, id: Long, url: String, script: String, output: String, deadlineMs: Long) {
            val request = WebViewRequest(executionId, id, url, script, output, deadlineMs, service)
            if (_state.value.activeExecution?.executionId != executionId) {
                request.reply(false)
                return
            }
            webViewHost.open(request)
        }

        fun onWebViewClosed(id: Long) = webViewHost.close(executionId, id)

        fun onEvent(message: String?, detailsJson: String?) {
            emit(toRunnerEvent(message.orEmpty(), detailsJson.orEmpty()))
        }

        fun onAgentOutput(line: String?, fromStderr: Boolean) {
            emit(RunnerEvent.AgentOutput(line.orEmpty(), fromStderr))
        }

        fun onAgentConnected(index: Int, total: Int, exec: String?) {
            emit(RunnerEvent.AgentConnected(index, total, exec.orEmpty(), agentName(index)))
        }

        fun onAgentExited(index: Int, exec: String?, exitCode: Int, crashReport: String?) {
            emit(RunnerEvent.AgentExited(index, exec.orEmpty(), exitCode, crashReport, agentName(index)))
        }

        // 不碰 completedTaskCount：那是 onTaskFinished 的账，两边各记一套会在丢事件时永久漂
        fun onTaskStarted(taskName: String?, index: Int, total: Int) {
            val name = taskName.orEmpty()
            taskLabel = taskLabels[name]?.takeIf(String::isNotBlank) ?: name
            taskIndex = index
            updateOwn { it.copy(currentTaskName = name, totalTaskCount = total) }
            emit(RunnerEvent.Progress(name, index, total))
        }

        fun onTaskFinished(taskName: String?, success: Boolean, message: String?, cancelled: Boolean) {
            val result = TaskResult(taskName.orEmpty(), success, message)
            updateOwn { execution ->
                val results = execution.taskResults + result
                execution.copy(completedTaskCount = results.size, taskResults = results)
            }
            emit(RunnerEvent.TaskFinished(taskIndex, success, cancelled))
        }

        fun onFinished(outcome: Int, reason: String?) {
            // 已被对账或死亡通知收回的那轮，终局 marker 在 abortRun 里发过了
            val execution = _state.value.activeExecution?.takeIf { it.executionId == executionId } ?: return
            // 同一 Stub 的回调按序到达，此刻 taskResults 已是全量，marker 与 state 用同一份结局
            val results = execution.taskResults
            val result = when (outcome) {
                RunOutcome.COMPLETED -> ExecutionResult.Completed(results)
                RunOutcome.COMPLETED_WITH_FAILURES -> ExecutionResult.CompletedWithFailures(results)
                RunOutcome.CANCELLED -> ExecutionResult.Cancelled(results)
                RunOutcome.AGENT_LAUNCH_FAILED -> ExecutionResult.Failed(agentLaunchFailure(reason?.toIntOrNull()), results, FailureStage.PREPARING)
                RunOutcome.PREPARE_FAILED -> ExecutionResult.Failed(withDebugHint(prepareFailureText(reason)), results, FailureStage.PREPARING)
                else -> ExecutionResult.Failed(
                    if (reason.isNullOrBlank()) uiTextOf(R.string.msg_fail_default) else uiTextFromFramework(reason),
                    results, execution.failureStage(),
                )
            }
            emit(RunnerEvent.ExecutionFinished(result))
            _state.update { current ->
                if (current.activeExecution?.executionId != executionId) return@update current
                RunnerState(phase = RunnerPhase.Idle, latestResult = result)
            }
        }

        private inline fun updateOwn(crossinline transform: (ActiveExecution) -> ActiveExecution) {
            _state.update { current ->
                val execution = current.activeExecution
                if (execution?.executionId != executionId) return@update current
                current.copy(activeExecution = transform(execution))
            }
        }

        private fun emit(event: RunnerEvent) {
            _events.tryEmit(RunnerEventEnvelope(executionId, taskLabel, event))
        }
    }

    override suspend fun start(plan: RunPlan, executionId: String): RunnerCommandResult {
        if (_state.value.phase.isBusy) {
            return RunnerCommandResult.Rejected(uiTextOf(R.string.msg_reject_already_running))
        }
        _state.value = RunnerState(
            phase = RunnerPhase.Preparing,
            activeExecution = ActiveExecution(
                executionId = executionId,
                runConfigurationId = plan.runConfigurationId,
                currentTaskName = null,
                completedTaskCount = 0,
                totalTaskCount = plan.tasks.size,
                taskResults = emptyList(),
                taskLabels = plan.taskLabelMap(),
            ),
            latestResult = null,
        )

        return withContext(MaaDispatchers.IO) {
            try {
                connectFailure()?.let { (reason, error) ->
                    return@withContext failPreparation(reason, executionId, error)
                }
                val rejection = launchOnService(plan, executionId)
                if (rejection != null) return@withContext failPreparation(rejection, executionId)
                // Stop 可能在 Preparing 窗口里已经把 phase 打成 Stopping，甚至 onFinished 已收回 Idle
                // 无条件写成 Running 会把停止意图丢掉，任务继续跑到结束
                val accepted = _state.updateAndGet { current ->
                    if (current.phase == RunnerPhase.Preparing && current.activeExecution?.executionId == executionId) {
                        current.copy(phase = RunnerPhase.Running)
                    } else {
                        current
                    }
                }
                if (accepted.phase == RunnerPhase.Idle) {
                    RunnerCommandResult.Rejected(
                        accepted.latestResult.let { result ->
                            (result as? ExecutionResult.Failed)?.reason
                                ?: uiTextOf(R.string.msg_fail_default)
                        },
                    )
                } else {
                    RunnerCommandResult.Accepted
                }
            } catch (cancellation: CancellationException) {
                failPreparation(uiTextOf(R.string.msg_fail_default), executionId)
                throw cancellation
            } catch (stuck: RemoteCallStuckException) {
                Timber.e(stuck, "Privileged process stuck during start")
                failPreparation(uiTextOf(R.string.msg_fail_privileged_stuck), executionId, error = stuck)
            } catch (throwable: Throwable) {
                Timber.e(throwable, "Failed to start run")
                failPreparation(
                    throwable.remoteAccessMessageOrNull()
                        ?: uiTextFromFramework(throwable.message ?: throwable.javaClass.simpleName),
                    executionId,
                    error = throwable,
                )
            }
        }
    }

    override suspend fun stop(): RunnerCommandResult {
        // 判断与改写必须同一次原子更新：onFinished 插在中间会留下没有 activeExecution 的 Stopping，对账与死讯都收不回
        val next = _state.updateAndGet { current ->
            if (current.phase.isBusy) current.copy(phase = RunnerPhase.Stopping) else current
        }
        // 幂等：没在跑也算受理，UI 不必先查状态
        if (!next.phase.isBusy) return RunnerCommandResult.Accepted
        return withContext(MaaDispatchers.IO) {
            runCatching { servicePort.serviceOrNull()?.stopRun() }
                .fold(
                    onSuccess = { RunnerCommandResult.Accepted },
                    onFailure = {
                        Timber.w(it, "Failed to stop run")
                        RunnerCommandResult.Rejected(if (it.message.isNullOrBlank()) uiTextOf(R.string.msg_reject_stop_failed) else uiTextFromFramework(it.message))
                    },
                )
        }
    }

    /**
     * 先连上再投递：连不上时 useService 抛出来的只剩一句英文 message，当不了文案
     * connect 会先刷新授权、必要时发起授权请求，后端换了也会重新绑定
     */
    private suspend fun connectFailure(): Pair<UiText, Throwable?>? = when (val result = servicePort.connect()) {
        ServiceConnectResult.Connected -> null
        is ServiceConnectResult.NotReady -> remoteAccessMessage(result.backend, result.failure) to null
        is ServiceConnectResult.Failed -> result.message() to result.error
    }

    /**
     * 返回 null 表示已受理，否则返回拒绝原因
     * 前面已经 connect 过，这里的 useService 只是取现成连接；中途断了照常抛
     */
    private suspend fun launchOnService(plan: RunPlan, executionId: String): UiText? {
        val piRoot = installer.installedDir()
        return servicePort.useService { service -> prepareAndStart(plan, piRoot, service, executionId) }
    }

    private suspend fun prepareAndStart(
        plan: RunPlan,
        piRoot: File,
        service: RemoteService,
        executionId: String,
    ): UiText? {
        grantSelfBatteryExemption(service)
        if (!service.setup(piRoot.absolutePath, AppPaths.LOG_DIR.absolutePath, debugMode())) {
            return uiTextOf(R.string.msg_reject_setup_failed)
        }
        // 环境性开关，不作为拒跑理由：设不上只是不存图，下一轮再试
        runCatching { service.setSaveOnError(saveOnError()) }
            .onFailure { Timber.w(it, "setSaveOnError failed") }
        runCatching { service.setTextInputSink(textInputSink()) }
            .onFailure { Timber.w(it, "setTextInputSink failed") }
        val mode = runMode()
        if (!service.bounded("setVirtualDisplayMode") { it.setVirtualDisplayMode(mode.displayMode) }) {
            return uiTextOf(R.string.msg_reject_switch_display_mode, mode)
        }
        // 主屏模式不建屏也不设分辨率：尺寸是设备当下的物理尺寸，由特权进程侧的采集器供数
        val displayBackend = if (mode == RunMode.BACKGROUND) virtualDisplayBackend() else VirtualDisplayBackend.LEGACY
        val (width, height) = if (mode == RunMode.BACKGROUND) {
            if (!switchVirtualDisplayBackend(service, displayBackend)) {
                return uiTextOf(R.string.msg_reject_display_backend_switch_blocked)
            }
            val preset = resolutionPreset()
            preset.resolution.also { (w, h) ->
                // 屏还在时改分辨率会重建采集，同样可能卡在 native 收尾
                service.bounded("setVirtualDisplayResolution") { it.setVirtualDisplayResolution(w, h, preset.dpi) }
            }
        } else {
            DisplayResolution(0, 0)
        }
        if (service.bounded("startVirtualDisplay", START_DISPLAY_TIMEOUT_MS) { it.startVirtualDisplay() } == DefaultDisplayConfig.DISPLAY_NONE) {
            return when {
                mode == RunMode.FOREGROUND -> uiTextOf(R.string.msg_reject_primary_capture)
                displayBackend == VirtualDisplayBackend.VDM -> uiTextOf(R.string.msg_reject_vdm_display_failed)
                else -> uiTextOf(R.string.msg_reject_virtual_display)
            }
        }

        bindRunnerCallback(service, ExecutionCallback(executionId, plan.taskLabelMap()))

        val payload = RunPlanPayload(
            resourcePaths = plan.resourceBundlePaths().map { File(piRoot, it).absolutePath },
            screenWidth = width,
            screenHeight = height,
            displayMode = mode.displayMode,
            tasks = plan.tasks.map {
                RuntimeTaskPayload(
                    taskName = it.taskName,
                    entry = it.entry,
                    pipelineOverrides = it.pipelineOverrides,
                )
            },
            agents = plan.agents.map { AgentPayload(it.childExec, it.childArgs) },
            apkPath = apkPath,
            nativeLibraryDir = nativeLibraryDir,
            // 便携式布局下 PI_USER_DATA_DIR 即 agent 工作目录（PI 解包根）；plan 未显式指定时在此补齐
            piEnv = if (plan.agents.isEmpty()) {
                plan.piEnv
            } else {
                buildMap {
                    putAll(plan.piEnv)
                    put(PiAgentEnv.USER_DATA_DIR_KEY, piRoot.absolutePath)
                    put("PI_MATR_PROGRESS_DIR", File(piRoot.parentFile, "matr-progress").absolutePath)
                    putAll(wakeUnlockBridge.agentEnvironment())
                }
            },
        )
        if (!service.startRun(runPlanWireJson.encodeToString(payload))) {
            return uiTextOf(R.string.msg_reject_service_rejected)
        }
        if (shouldRetryStop(executionId)) {
            runCatching { service.stopRun() }
                .onFailure { Timber.w(it, "Failed to retry stop after run start") }
        }
        return null
    }

    /**
     * 首次切换被拒通常是上一轮遗留的虚拟屏仍在运行：先关掉旧屏再试一次；
     * 仍被拒则由外层明确拒跑，不静默回退到旧后端
     */
    private suspend fun switchVirtualDisplayBackend(
        service: RemoteService,
        backend: VirtualDisplayBackend,
    ): Boolean {
        val mode = backend.aidlMode
        if (service.bounded("setVirtualDisplayBackend") { it.setVirtualDisplayBackend(mode) }) {
            return true
        }
        Timber.i("setVirtualDisplayBackend(%s) rejected while old display active, stopping display and retrying", backend)
        service.bounded("stopVirtualDisplay") { it.stopVirtualDisplay() }
        return service.bounded("setVirtualDisplayBackend") { it.setVirtualDisplayBackend(mode) }
    }

    /** 开跑前经 15s bounded 刷新本应用省电白名单与后台不受限，避免长时间跑任务被 ROM 杀后台 */
    private suspend fun grantSelfBatteryExemption(service: RemoteService) {
        if (packageName.isEmpty() || appUid <= 0) return
        try {
            service.bounded("grantSelfBatteryExemption", PERMISSION_GRANT_TIMEOUT_MS) {
                it.grantPermissions(packageName, appUid, PrivilegedGrant.BATTERY or PrivilegedGrant.BACKGROUND)
            }
        } catch (e: CancellationException) {
            throw e
        } catch (e: RemoteCallStuckException) {
            throw e
        } catch (e: Exception) {
            Timber.w(e, "Failed to refresh battery exemption for self")
        }
    }

    private suspend fun <R> RemoteService.bounded(
        call: String,
        timeoutMs: Long = DISPLAY_CALL_TIMEOUT_MS,
        block: (RemoteService) -> R,
    ): R = servicePort.callOrRestart(this, call, timeoutMs, block)

    private fun shouldRetryStop(executionId: String): Boolean {
        val current = _state.value
        return current.phase == RunnerPhase.Stopping &&
            current.activeExecution?.executionId == executionId
    }

    /**
     * 准备失败才把 phase 收回 Idle；onFinished / abort 已经写过终态的不要盖掉
     */
    private fun failPreparation(reason: UiText, executionId: String, error: Throwable? = null): RunnerCommandResult {
        val next = _state.updateAndGet { current ->
            if (current.phase == RunnerPhase.Preparing && current.activeExecution?.executionId == executionId) {
                RunnerState(phase = RunnerPhase.Idle, latestResult = ExecutionResult.Failed(reason, stage = FailureStage.PREPARING))
            } else if (current.phase == RunnerPhase.Stopping &&
                current.activeExecution?.executionId == executionId
            ) {
                RunnerState(phase = RunnerPhase.Idle, latestResult = ExecutionResult.Cancelled(emptyList()))
            } else {
                current
            }
        }
        val rejected = (next.latestResult as? ExecutionResult.Failed)?.reason ?: reason
        return RunnerCommandResult.Rejected(rejected, error)
    }

    /**
     * 原样转成事件，两段分开带；按前缀分类是消费方的事，这里不预先拼串也不丢字段
     *
     * PI 声明了模板就只投递模板：那句话是作者写给用户的，同一条回调再刷一份原始转储只是噪音
     */
    private fun toRunnerEvent(message: String, detailsJson: String): RunnerEvent {
        if (message.isEmpty()) return RunnerEvent.MalformedCallback(detailsJson)
        FocusParser.parse(message, detailsJson)?.let { return RunnerEvent.Focus(it, detailsJson) }
        return RunnerEvent.Callback(message, detailsJson)
    }

    private companion object {
        /** 对账间隔：Running / Stopping 期问，问一次是一次 binder 往返，不必更密 */
        const val RECONCILE_INTERVAL_MS = 5_000L

        /**
         * 一次否定读数之后的宽限
         *
         * 特权进程收尾时先收回 running 再发 onFinished，中间那一瞬问到的就是
         * 「没在跑」。onFinished 是 oneway 调用，微秒级就该落地，等这么久足够分辨
         */
        const val RECONCILE_GRACE_MS = 2_000L

        /** 开跑前刷新省电与后台权限上限：后台权限最多串行两条 5s shell，15s 留足正常慢机余量 */
        const val PERMISSION_GRANT_TIMEOUT_MS = 15_000L
    }
}
