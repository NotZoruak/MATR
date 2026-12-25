package com.aliothmoon.maafw.runner

import com.aliothmoon.maafw.BuildConfig
import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.config.UserConfigurationStore
import com.aliothmoon.maafw.domain.Diagnostic
import com.aliothmoon.maafw.domain.RunConfigurationId
import com.aliothmoon.maafw.domain.RunMode
import com.aliothmoon.maafw.i18n.AppLocales
import com.aliothmoon.maafw.i18n.UiText
import com.aliothmoon.maafw.i18n.uiTextOf
import com.aliothmoon.maafw.project.ProjectRepository
import com.aliothmoon.maafw.project.ProjectState
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.TimeoutCancellationException
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeout
import kotlinx.coroutines.withTimeoutOrNull
import timber.log.Timber
import java.util.concurrent.atomic.AtomicInteger
import java.util.concurrent.atomic.AtomicReference

/**
 * 执行期间把 app 进程钉住的手段
 *
 * 抽成接口只为让挂载物不必认识 Context、Service 与 PowerManager；
 * 生产实现是 [com.aliothmoon.maafw.service.ForegroundRunKeepAlive]
 */
interface RunKeepAlive {
    fun start()
    fun stop() {}
}

/** [RunLauncher.launch] 的结局；文案由调用方挑，这里只给分类 */
sealed interface RunLaunchResult {
    /** 已受理；进度与终态看 [RunnerPort.state] */
    data object Started : RunLaunchResult

    /** 项目还在加载或加载失败，没有可编译的 Definition */
    data object ProjectNotReady : RunLaunchResult
    data object NoExecutableTasks : RunLaunchResult

    /** 点名要跑的那份运行配置已经被删了 */
    data object ConfigurationMissing : RunLaunchResult
    data class Invalid(val diagnostics: List<Diagnostic>) : RunLaunchResult

    /** RunnerPort 拒绝原因；UiText 随 locale 解析（外壳自产走 resId，底层原文走 uiTextFromFramework） */
    data class Rejected(val reason: UiText, val error: Throwable? = null) : RunLaunchResult

    /** 被某道 [RunPrecheck] 拦下，或 gating 挂载物挂了；[source] 指明是哪一道 */
    data class Blocked(val reason: UiText, val source: BlockSource, val error: Throwable? = null) : RunLaunchResult

    /** 同一个 [RunRequestId] 已经处理过；不是失败，是这次请求本就该被丢掉 */
    data object DuplicateRequest : RunLaunchResult

    /** [WhenBusy.Queue] 等到时限也没轮到 */
    data object QueueTimedOut : RunLaunchResult

    /**
     * 要用户点头。调用方弹框，用户同意后带上 token 重新 [RunLauncher.launch]
     *
     * 只有 [RunTrigger.Manual] 会拿到；定时与悬浮窗没人可问，编排层已把它放行（提醒）或降级成 [Blocked]
     */
    data class NeedsConfirmation(val token: ConfirmToken, val prompt: UiText) : RunLaunchResult
}

/**
 * [RunLaunchResult.Blocked] 拦在哪一道
 *
 * 定时记账、触发日志的「去修复」、没跑起来的通知都要按它分档；[RunLaunchResult.Blocked.reason]
 * 是给人看的，随语言变，不能拿来判断
 */
sealed interface BlockSource {
    /** 投递段被占着：另一次 launch 正在检查或挂载，还没交棒 */
    data object Busy : BlockSource

    /** [RunPrecheck] 的 Block，或没人能点头时降级来的 NeedsConfirmation；[id] 即 [RunPrecheck.id] */
    data class Precheck(val id: String) : BlockSource

    /** gating 挂载物失败；[cause] 分开用户取消（倒计时）与真失败，[id] 即 [RunEnvHook.id] */
    data class Hook(val id: String, val cause: NotRunCause) : BlockSource
}

sealed interface WhenBusy {
    /** 当场报「正在启动中」或由 RunnerPort 拒；上一轮已停、收尾还没走完的，等它收完 */
    data object Reject : WhenBusy

    /** 掐掉在跑的那一轮，等它收尾完再上 */
    data object Preempt : WhenBusy

    /** 等前一轮连收尾都走完再上；[maxWaitMs] 内没轮到就 [RunLaunchResult.QueueTimedOut] */
    data class Queue(val maxWaitMs: Long) : WhenBusy {
        companion object {
            const val PROGRESS_ID = "queue"
        }
    }
}

/**
 * 发起一轮执行的编排：检查 → 改环境 → 投递 → 受理后补挂 → 等结束 → 逆序收尾
 *
 * 落在进程级而不是 ViewModel 级：这几步没有一步需要 UI 状态，而定时触发落在 Service 里，
 * 那里既没有 ViewModelStoreOwner 也拿不到 Activity 作用域的 SessionViewModel
 *
 * 阶段的划分依据见 docs/runner-execution.md §5
 */
class RunLauncher(
    private val projectRepository: ProjectRepository,
    private val configurationStore: UserConfigurationStore,
    private val runnerPort: RunnerPort,
    /** 有序；顺序即判定顺序，短路在第一个非 Pass 上 */
    private val prechecks: List<RunPrecheck>,
    private val hooks: List<RunEnvHook>,
    /** 每轮现读，不缓存：用户可能在两轮之间改了运行模式 */
    private val runMode: () -> RunMode,
    /** 收尾要守着整轮，活得比 launch 的调用方久 */
    private val scope: CoroutineScope,
    private val journal: RunJournal,
    /** 没跑起来与整轮失败的原因要写进 app.log；那份文件给人读，资源 id 得先渲染 */
    private val renderText: (UiText) -> String,
) {

    /** 只护投递这一段，不护整轮；运行中的第二次 Start 由 RunnerPort 拒 */
    private val gate = Mutex()

    /** 已受理过的请求 id；只留最近若干条，闹钟重投的间隔是秒级，不需要长记忆 */
    private val handled = ArrayDeque<RunRequestId>()

    /** 抢占时要撤掉上一轮的收尾登记，否则旧的自动熄屏会落到新一轮头上 */
    private val settling = AtomicReference<Job?>(null)

    /** 正在投递的 launch 与在 [awaitTurn] 里等着的（排队的定时、等着重解 PI 的）个数 */
    private val waiting = AtomicInteger(0)
    private val _hasWaiters = MutableStateFlow(false)

    /**
     * 后面还有一轮要上；收尾里要断开特权进程、收起界面的挂载物与关机倒计时看它，免得把那一轮要用的连接断掉
     *
     * 投递全程都算，不只等收尾那一下：本轮的检查与挂载期间，上一轮的收尾随时可能正好走到那一项
     */
    val hasWaiters: Boolean get() = waiting.get() > 0

    val hasWaitersFlow: StateFlow<Boolean> = _hasWaiters.asStateFlow()

    private fun enterWaiting() {
        _hasWaiters.value = waiting.incrementAndGet() > 0
    }

    private fun leaveWaiting() {
        _hasWaiters.value = waiting.decrementAndGet() > 0
    }

    /**
     * 关机倒计时走完后尝试独占投递闸门：有新任务排队或在跑时返回 null 放弃关机，
     * 拿到后在 [block] 期间拦住新到达的投递
     */
    suspend fun <T> withShutdownGuard(block: suspend () -> T): T? {
        if (!gate.tryLock()) return null
        return try {
            if (hasWaiters || runnerPort.state.value.phase.isBusy) return null
            block()
        } finally {
            gate.unlock()
        }
    }

    /**
     * @param configurationId null 跑当前激活的那份；定时规则可以指定别的
     * @param requestId 非 null 时做幂等：同一个 id 第二次进来直接 [RunLaunchResult.DuplicateRequest]
     * @param steps 非 null 时把每个挂载物的落点抄一份给调用方，用于记账
     * @param signals 用户的打断面；只有会等待的挂载物（倒计时）读它
     * @param progress 挂载物的进度上报口；调用方决定往哪显示
     * @param range 非 null 时这一轮只跑配置里的一段任务，见 [TaskRange]
     */
    suspend fun launch(
        trigger: RunTrigger,
        acknowledged: Set<ConfirmToken> = emptySet(),
        configurationId: RunConfigurationId? = null,
        requestId: RunRequestId? = null,
        whenBusy: WhenBusy = WhenBusy.Reject,
        steps: RunStepSink? = null,
        signals: RunSignals = RunSignals(),
        progress: RunProgress = RunProgress { _, _ -> },
        range: TaskRange? = null,
    ): RunLaunchResult {
        enterWaiting()
        val result = try {
            dispatch(trigger, acknowledged, configurationId, requestId, whenBusy, steps, signals, progress, range)
        } finally {
            leaveWaiting()
        }
        return result.also { logOutcome(trigger, configurationId, it) }
    }

    private suspend fun dispatch(
        trigger: RunTrigger,
        acknowledged: Set<ConfirmToken>,
        configurationId: RunConfigurationId?,
        requestId: RunRequestId?,
        whenBusy: WhenBusy,
        steps: RunStepSink?,
        signals: RunSignals,
        progress: RunProgress,
        range: TaskRange?,
    ): RunLaunchResult {
        if (whenBusy is WhenBusy.Queue) {
            var held = false
            withTimeoutOrNull(whenBusy.maxWaitMs) { awaitTurn(progress); held = true }
            // 超时可能紧贴着拿到闸门触发，块里拿到了 withTimeoutOrNull 照样回 null：按拿到算，否则这把锁永远没人放
            if (!held) return RunLaunchResult.QueueTimedOut
        } else if (!gate.tryLock()) {
            return RunLaunchResult.Blocked(uiTextOf(R.string.msg_launch_in_progress), BlockSource.Busy)
        }
        val engaged = ArrayDeque<Release>()
        try {
            if (requestId != null && requestId in handled) {
                Timber.i("duplicate run request, skipping: %s", requestId.value)
                return RunLaunchResult.DuplicateRequest
            }
            val project = projectRepository.state.value
            if (project !is ProjectState.Ready) return RunLaunchResult.ProjectNotReady

            val config = configurationStore.data.first()
            // 指定了但已被删：与「配置存在但没有可执行任务」分开报，
            // 否则用户看到「没有可用的任务」会去翻一个根本不存在的配置
            if (configurationId != null && config.configuration(configurationId) == null) {
                return RunLaunchResult.ConfigurationMissing
            }
            val built = RunPlanBuilder.build(
                project.definition,
                config,
                configurationId,
                clientVersion = BuildConfig.VERSION_NAME,
                clientLanguage = AppLocales.currentProjectTag(),
                range = range,
            )
            val plan = when (built) {
                RunPlanResult.NoExecutableTasks -> return RunLaunchResult.NoExecutableTasks
                is RunPlanResult.Invalid -> return RunLaunchResult.Invalid(built.diagnostics)
                is RunPlanResult.Success -> built.plan
            }

            val ctx = RunContext(trigger, runMode(), plan, acknowledged, signals, progress, journal)
            runPrechecks(ctx)?.let { return it }

            // 上一轮已落回 Idle、收尾还在关应用、断特权进程时就 engage，会被它的收尾掐掉。排在检查之后：
            // 进门时还在跑、检查期间才停下的也在这里接住。仍在跑的 Reject 不等，交给 RunnerPort 拒
            if (whenBusy == WhenBusy.Preempt) {
                preemptRunning()
            } else if (!runnerPort.state.value.phase.isBusy) {
                settling.get()?.join()
            }

            engage(Anchor.BeforeDispatch, ctx, engaged, steps)?.let { halt ->
                finalize(engaged, halt.cause)
                return halt.toBlocked()
            }

            when (val command = runnerPort.start(plan, ctx.executionId)) {
                RunnerCommandResult.Accepted -> Unit
                is RunnerCommandResult.Rejected -> {
                    finalize(engaged, RunEndReason.NotRun(NotRunCause.Rejected, command.reason, command.error))
                    return RunLaunchResult.Rejected(command.reason, command.error)
                }
            }
            requestId?.let(::remember)

            engage(Anchor.AfterAccepted, ctx, engaged, steps)?.let { halt ->
                finalize(engaged, halt.cause)
                return halt.toBlocked()
            }

            // 交棒给守着整轮的协程。此刻 phase 一定是 busy——两个 RunnerPort 实现都在
            // 返回 Accepted 之前就置了 Preparing，屏障不会当场看到 Idle 就退
            val pending = engaged.toList()
            engaged.clear()
            val label = logLabel(trigger, configurationId)
            settling.set(scope.launch { awaitSettledThenFinalize(pending, label) })
            return RunLaunchResult.Started
        } catch (cancellation: CancellationException) {
            finalize(engaged, RunEndReason.NotRun(NotRunCause.Cancelled))
            throw cancellation
        } finally {
            gate.unlock()
        }
    }

    /**
     * 没跑起来的每一种结局都在这里落一行 app.log：界面上那句提示一闪就没了，
     * 定时触发更是没人看。拿到异常就带上堆栈
     */
    private fun logOutcome(trigger: RunTrigger, configurationId: RunConfigurationId?, result: RunLaunchResult) {
        val label = logLabel(trigger, configurationId)
        when (result) {
            RunLaunchResult.Started, RunLaunchResult.DuplicateRequest -> Unit
            is RunLaunchResult.NeedsConfirmation ->
                Timber.i("run %s awaits confirmation: %s", label, renderText(result.prompt))
            is RunLaunchResult.Rejected ->
                Timber.w(result.error, "run %s rejected: %s", label, renderText(result.reason))
            is RunLaunchResult.Blocked ->
                Timber.w(result.error, "run %s blocked by %s: %s", label, result.source, renderText(result.reason))
            is RunLaunchResult.Invalid ->
                Timber.w("run %s not started: %d plan diagnostics", label, result.diagnostics.size)
            RunLaunchResult.ProjectNotReady, RunLaunchResult.NoExecutableTasks, RunLaunchResult.ConfigurationMissing,
            RunLaunchResult.QueueTimedOut ->
                Timber.w("run %s not started: %s", label, result)
        }
    }

    private fun logLabel(trigger: RunTrigger, configurationId: RunConfigurationId?): String {
        val config = configurationId?.value ?: "active"
        // Schedule 自带整条规则的选项，toString 一长串；日志里认得出是哪条就够
        val source = when (trigger) {
            RunTrigger.Manual -> "manual"
            RunTrigger.Overlay -> "overlay"
            is RunTrigger.Schedule -> "schedule:${trigger.strategyId}"
        }
        return "$source ($config)"
    }

    private fun remember(requestId: RunRequestId) {
        handled.addLast(requestId)
        while (handled.size > HANDLED_HISTORY) handled.removeFirst()
    }

    /**
     * 返回时持有 [gate]
     *
     * 只等闸门不够：前一轮受理后闸门就放了，那时它还在跑；只等 phase 也不够，
     * 落回 Idle 后它的收尾还在撤屏保、熄屏，与本轮的 engage 交错
     */
    private suspend fun awaitTurn(progress: RunProgress) {
        enterWaiting()
        try {
            acquireTurn(progress)
        } finally {
            leaveWaiting()
        }
    }

    private suspend fun acquireTurn(progress: RunProgress) {
        if (gate.tryLock()) {
            if (previousRoundSettled()) return
            gate.unlock()
        }
        progress.report(WhenBusy.Queue.PROGRESS_ID, uiTextOf(R.string.run_queue_waiting))
        while (true) {
            gate.lock()
            if (previousRoundSettled()) return
            gate.unlock()
            runnerPort.state.first { !it.phase.isBusy }
            settling.get()?.join()
        }
    }

    /**
     * 改特权进程会读的文件（重新解压 PI）只能走这里：等上一轮连收尾都走完，持着投递闸门做完 [block]
     *
     * 只在入口查一次 busy 不够：解包那几秒项目仍是旧的 Ready，到点的定时、悬浮窗的开始照常投递，
     * 特权进程读到的是删了一半的 PI 根。持闸期间 Reject 模式的起跑报「正在启动中」，排队的定时等它做完
     */
    suspend fun <T> whenIdle(block: suspend () -> T): T {
        awaitTurn(RunProgress { _, _ -> })
        try {
            return block()
        } finally {
            gate.unlock()
        }
    }

    private fun previousRoundSettled(): Boolean =
        !runnerPort.state.value.phase.isBusy && settling.get()?.isCompleted != false

    /**
     * 掐掉在跑的那一轮并等它停稳，然后把它的收尾跑完
     *
     * 顺序不能换：先 stop 让 Runner 收敛，再 join 上一轮的收尾协程——反过来会让新一轮的
     * engage 与旧一轮的 release 交错，屏保刚盖上就被上一轮撤掉
     */
    private suspend fun preemptRunning() {
        if (runnerPort.state.value.phase.isBusy) {
            Timber.i("preempt: aborting the running round")
            runnerPort.stop()
        }
        // 已落回 Idle 也要等：收尾还没走完的话，同样会与本轮的 engage 交错
        settling.getAndSet(null)?.join()
    }

    /**
     * 返回非 null 即整套没过。顺序敏感：短路在第一个非 Pass 上，
     * 后面的检查可能依赖前面的前提，收齐了一起报会问出无意义的问题
     */
    private suspend fun runPrechecks(ctx: RunContext): RunLaunchResult? {
        for (check in prechecks) {
            val source = BlockSource.Precheck(check.id)
            when (val verdict = check.evaluate(ctx)) {
                Verdict.Pass -> Unit

                is Verdict.Block -> return RunLaunchResult.Blocked(verdict.reason, source)

                is Verdict.NeedsConfirmation -> when {
                    // 检查没认出自己上一轮问过的 token，再放行就是死循环弹框。
                    // 把编程错误挡成一次明确失败，而不是让用户点到手软
                    verdict.token in ctx.acknowledged ->
                        return RunLaunchResult.Blocked(uiTextOf(R.string.msg_precheck_ignored_confirmation), source)

                    ctx.trigger == RunTrigger.Manual ->
                        return RunLaunchResult.NeedsConfirmation(verdict.token, verdict.prompt)

                    // 没人能点头（定时、悬浮窗）：提醒照跑，其余拦下。
                    // 降级统一在这里，不在检查里：放进检查的话每加一道都得记得降级，
                    // 忘一次就在定时触发时弹出没人能点的框
                    verdict.advisory -> Unit

                    else -> return RunLaunchResult.Blocked(verdict.prompt, source)
                }
            }
        }
        return null
    }

    /** 非 null = gating 失败，调用方撤栈并 [RunLaunchResult.Blocked] */
    private suspend fun engage(
        anchor: Anchor,
        ctx: RunContext,
        engaged: ArrayDeque<Release>,
        steps: RunStepSink?,
    ): Halt? {
        for (hook in hooks.asSequence().filter { it.anchor == anchor }.sortedBy { it.order }) {
            // Accepted 之后再拦会留下远端在跑、编排报 Blocked 的孤儿轮
            check(!(anchor == Anchor.AfterAccepted && hook.gating)) {
                "gating hook ${hook.id} cannot use AfterAccepted"
            }
            val result = try {
                withTimeout(hook.engageTimeoutMs) { hook.engage(ctx) }
            } catch (timeout: TimeoutCancellationException) {
                EngageResult.Failed(uiTextOf(R.string.msg_hook_timeout, hook.id))
            } catch (cancellation: CancellationException) {
                throw cancellation
            } catch (t: Throwable) {
                Timber.w(t, "env hook %s engage crashed", hook.id)
                EngageResult.Failed(uiTextOf(R.string.msg_hook_failed, hook.id), error = t)
            }
            val release = when (result) {
                is EngageResult.Engaged -> result.release
                is EngageResult.Skipped -> result.release
                is EngageResult.Failed -> null
            }
            val outcome = when (result) {
                is EngageResult.Engaged -> HookOutcome.ENGAGED
                is EngageResult.Skipped ->
                    if (release != null) HookOutcome.ENGAGED else HookOutcome.SKIPPED
                is EngageResult.Failed -> HookOutcome.FAILED
            }
            steps?.record(RunStep(hook.id, outcome))
            if (release != null) engaged.addLast(release)
            if (result is EngageResult.Failed && hook.gating) {
                return Halt(hook.id, result.reason, RunEndReason.NotRun(result.notRun, result.reason, result.error))
            }
        }
        return null
    }

    private class Halt(val hookId: String, val reason: UiText, val cause: RunEndReason.NotRun) {
        fun toBlocked() = RunLaunchResult.Blocked(reason, BlockSource.Hook(hookId, cause.cause), cause.error)
    }

    private suspend fun awaitSettledThenFinalize(pending: List<Release>, label: String) {
        val settled = runnerPort.state.first { !it.phase.isBusy }
        val result = settled.latestResult ?: run {
            Timber.e("runner became idle without a result, synthesizing Failed")
            ExecutionResult.Failed(uiTextOf(R.string.msg_fail_default))
        }
        if (result is ExecutionResult.Failed) {
            Timber.e("run %s failed: %s", label, renderText(result.reason))
        }
        finalize(ArrayDeque(pending), RunEndReason.Ran(result))
    }

    /** 逆序、不可取消、逐项隔离：一项挂了或卡了，后面照撤 */
    private suspend fun finalize(engaged: ArrayDeque<Release>, reason: RunEndReason) {
        if (engaged.isEmpty()) return
        withContext(NonCancellable) {
            while (engaged.isNotEmpty()) {
                val release = engaged.removeLast()
                try {
                    withTimeout(RELEASE_TIMEOUT_MS) { release(reason) }
                } catch (t: Throwable) {
                    Timber.w(t, "release failed, continuing with the rest")
                }
            }
        }
    }

    private companion object {
        const val RELEASE_TIMEOUT_MS = 10_000L

        /** 闹钟重投的间隔是秒级，记这么多足够，也不至于无限长 */
        const val HANDLED_HISTORY = 32
    }
}
