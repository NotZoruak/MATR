package com.aliothmoon.maafw.runner

import com.aliothmoon.maafw.i18n.isResource
import com.aliothmoon.maafw.domain.RemoteBackend
import com.aliothmoon.maafw.privileged.RemoteAccessFailure
import com.aliothmoon.maafw.privileged.ServiceConnectResult
import com.aliothmoon.maafw.ITextInputSink
import com.aliothmoon.maafw.MaaDispatchers
import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.RemoteService
import com.aliothmoon.maafw.constant.AppPaths
import com.aliothmoon.maafw.constant.DefaultDisplayConfig
import com.aliothmoon.maafw.constant.PrivilegedGrant
import com.aliothmoon.maafw.constant.VirtualDisplayBackendMode
import com.aliothmoon.maafw.domain.ControllerDefinition
import com.aliothmoon.maafw.domain.ResourceDefinition
import com.aliothmoon.maafw.domain.RunConfigurationId
import com.aliothmoon.maafw.domain.RunMode
import com.aliothmoon.maafw.domain.VirtualDisplayBackend
import com.aliothmoon.maafw.i18n.uiTextOf
import com.aliothmoon.maafw.privileged.FakePrivilegedService
import com.aliothmoon.maafw.privileged.FakePrivilegedServicePort
import com.aliothmoon.maafw.privileged.FakeRemoteAccessPort
import com.aliothmoon.maafw.privileged.PrivilegedServiceState
import com.aliothmoon.maafw.privileged.RemoteAccessState
import com.aliothmoon.maafw.project.PiInstaller
import io.mockk.clearMocks
import io.mockk.every
import io.mockk.mockk
import io.mockk.mockkObject
import io.mockk.slot
import io.mockk.unmockkObject
import io.mockk.verify
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.ExperimentalForInheritanceCoroutinesApi
import kotlinx.coroutines.async
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.StandardTestDispatcher
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.advanceUntilIdle
import kotlinx.coroutines.test.runTest
import org.junit.AfterClass
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.BeforeClass
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File

@OptIn(kotlinx.coroutines.ExperimentalCoroutinesApi::class)
class MaaFrameworkRunnerPortTest {

    @get:Rule
    val temp = TemporaryFolder()

    private val dispatcher = StandardTestDispatcher()

    // 同 bindRunnerCallback：JVM 单测构造不了 AIDL Stub，只拿接口本身验注册
    private val textInputSink = mockk<ITextInputSink>()

    @Before
    fun setUp() {
        clearMocks(MaaDispatchers, AppPaths)
        every { MaaDispatchers.IO } returns dispatcher
        every { MaaDispatchers.Default } returns dispatcher
        val root = temp.newFolder("external")
        every { AppPaths.ROOT } returns root
        every { AppPaths.LOG_DIR } returns File(root, "log").apply { mkdirs() }
    }

    private fun plan() = RunPlan(
        projectName = "demo",
        projectVersion = "1",
        controller = ControllerDefinition(),
        resource = ResourceDefinition("官服", listOf("./base")),
        runConfigurationId = RunConfigurationId("c1"),
        tasks = listOf(RuntimeTask("启动游戏", "Start", emptyList())),
    )

    private fun twoTaskPlan() = plan().copy(
        tasks = listOf(
            RuntimeTask("启动游戏", "Start", emptyList(), label = "启动"),
            RuntimeTask("领取奖励", "Reward", emptyList(), label = "领奖"),
        ),
    )

    private fun TestScope.recordCallbacks(
        runner: MaaFrameworkRunnerPort,
    ): Pair<MutableList<MaaFrameworkRunnerPort.ExecutionCallback>, MutableList<RunnerEventEnvelope>> {
        val callbacks = mutableListOf<MaaFrameworkRunnerPort.ExecutionCallback>()
        val events = mutableListOf<RunnerEventEnvelope>()
        runner.bindRunnerCallback = { _, callback -> callbacks += callback }
        backgroundScope.launch(UnconfinedTestDispatcher(testScheduler)) {
            runner.events.collect { events += it }
        }
        return callbacks to events
    }

    /** 下一次读 `_state` 返回后立刻跑 [action]，把别的线程抢进来的时机钉死 */
    @OptIn(ExperimentalForInheritanceCoroutinesApi::class)
    private fun MaaFrameworkRunnerPort.afterNextStateRead(action: () -> Unit) {
        val field = MaaFrameworkRunnerPort::class.java.getDeclaredField("_state").apply { isAccessible = true }
        @Suppress("UNCHECKED_CAST")
        val real = field.get(this) as MutableStateFlow<RunnerState>
        var pending: (() -> Unit)? = action
        field.set(this, object : MutableStateFlow<RunnerState> by real {
            override var value: RunnerState
                get() = real.value.also { pending?.let { run -> pending = null; run() } }
                set(new) { real.value = new }
        })
    }

    private fun port(
        scope: TestScope,
        service: FakePrivilegedService = FakePrivilegedService(),
        servicePort: FakePrivilegedServicePort = FakePrivilegedServicePort(service),
        accessPort: FakeRemoteAccessPort = FakeRemoteAccessPort(
            RemoteAccessState(shizukuAvailable = true, shizukuGranted = true),
        ),
        saveOnError: () -> Boolean = { true },
        resolutionPreset: () -> ResolutionPreset = { ResolutionPresets.builtIn.first() },
        virtualDisplayBackend: () -> VirtualDisplayBackend = { VirtualDisplayBackend.LEGACY },
        debugMode: () -> Boolean = { false },
        webViewHost: WebViewHost = mockk(relaxed = true),
        packageName: String = "",
        appUid: Int = 0,
    ): Pair<MaaFrameworkRunnerPort, FakePrivilegedServicePort> {
        val installer = mockk<PiInstaller>()
        every { installer.installedDir() } returns temp.newFolder("pi")
        val runner = MaaFrameworkRunnerPort(
            installer = installer,
            apkPath = "/apk",
            nativeLibraryDir = "/lib",
            runMode = { RunMode.BACKGROUND },
            resolutionPreset = resolutionPreset,
            virtualDisplayBackend = virtualDisplayBackend,
            debugMode = debugMode,
            saveOnError = saveOnError,
            scope = scope.backgroundScope,
            servicePort = servicePort,
            accessPort = accessPort,
            wakeUnlockBridge = mockk(relaxed = true),
            textInputSink = { textInputSink },
            webViewHost = webViewHost,
            packageName = packageName,
            appUid = appUid,
        )
        // JVM 单测构造不了 AIDL Stub，需要回调的用例通过 recordCallbacks 取得本轮回调。
        runner.bindRunnerCallback = { _, _ -> }
        return runner to servicePort
    }

    @Test
    fun `loss of Shizuku alone keeps the live remote execution running`() = runTest(dispatcher) {
        val access = FakeRemoteAccessPort(RemoteAccessState(shizukuAvailable = true, shizukuGranted = true))
        val (runner, remote) = port(this, accessPort = access)
        val (callbacks, events) = recordCallbacks(runner)
        runner.start(plan(), "e1")
        callbacks.single().onTaskStarted("first", 0, 1)
        access.emit(RemoteAccessState(shizukuAvailable = false, shizukuGranted = false))
        advanceTimeBy(1_100)
        assertEquals(RunnerPhase.Running, runner.state.value.phase)
        assertEquals(0, remote.unbindCount)
        assertTrue(events.none { it.event is RunnerEvent.ExecutionFinished })
        callbacks.single().onFinished(RunOutcome.COMPLETED, null)
        assertTrue(runner.state.value.latestResult is ExecutionResult.Completed)
    }

    @Test
    fun `remote exit after first task started is a running failure`() = runTest(dispatcher) {
        val (runner, remote) = port(this)
        val (callbacks, _) = recordCallbacks(runner)
        runner.start(plan(), "e1")
        callbacks.single().onTaskStarted("first", 0, 1)
        remote.emit(PrivilegedServiceState.Died)
        advanceTimeBy(1_100)
        assertEquals(FailureStage.RUNNING, (runner.state.value.latestResult as ExecutionResult.Failed).stage)
    }

    @Test
    fun `exception before first task callback is a preparation failure`() = runTest(dispatcher) {
        val (runner, _) = port(this)
        val (callbacks, _) = recordCallbacks(runner)
        runner.start(plan(), "e1")
        callbacks.single().onFinished(RunOutcome.FAILED, "resource loading failed")
        assertEquals(FailureStage.PREPARING, (runner.state.value.latestResult as ExecutionResult.Failed).stage)
    }

    @Test
    fun `remote exit before first task is a preparation failure`() = runTest(dispatcher) {
        val (runner, remote) = port(this)
        assertEquals(RunnerCommandResult.Accepted, runner.start(plan(), "e1"))
        // 远端已接单，加载资源时还没走到 onTaskStarted 就退出。
        assertEquals(null, runner.state.value.activeExecution?.currentTaskName)
        remote.emit(PrivilegedServiceState.Died)
        advanceTimeBy(1_100)
        testScheduler.runCurrent()
        val result = runner.state.value.latestResult as ExecutionResult.Failed
        assertEquals(FailureStage.PREPARING, result.stage)
    }

    @Test
    fun `delayed death diagnosis for a failed start cannot abort the next run`() = runTest(dispatcher) {
        val hold = CompletableDeferred<Unit>()
        val (runner, remote) = port(this)
        remote.holdUseService = hold
        val first = async { runner.start(plan(), "e1") }
        testScheduler.runCurrent()
        assertEquals(RunnerPhase.Preparing, runner.state.value.phase)
        remote.service = null
        remote.emit(PrivilegedServiceState.Died)
        advanceTimeBy(100)
        hold.complete(Unit)
        testScheduler.runCurrent()
        assertTrue(first.await() is RunnerCommandResult.Rejected)
        assertEquals(RunnerPhase.Idle, runner.state.value.phase)
        remote.service = FakePrivilegedService()
        remote.emit(PrivilegedServiceState.Connected)
        assertEquals(RunnerCommandResult.Accepted, runner.start(plan(), "e2"))
        assertEquals("e2", runner.state.value.activeExecution?.executionId)
        advanceTimeBy(1_100)
        testScheduler.runCurrent()
        assertEquals("e2", runner.state.value.activeExecution?.executionId)
    }

    @Test
    fun `stop during prepare is retried after start returns`() = runTest(dispatcher) {
        val service = FakePrivilegedService()
        val hold = CompletableDeferred<Unit>()
        val servicePort = FakePrivilegedServicePort(service).apply { holdUseService = hold }
        val (runner, _) = port(this, service, servicePort)

        val started = async { runner.start(plan(), "e1") }
        advanceUntilIdle()
        assertEquals(RunnerPhase.Preparing, runner.state.value.phase)

        assertEquals(RunnerCommandResult.Accepted, runner.stop())
        assertEquals(RunnerPhase.Stopping, runner.state.value.phase)

        hold.complete(Unit)
        advanceUntilIdle()

        assertEquals(RunnerCommandResult.Accepted, started.await())
        assertEquals(RunnerPhase.Stopping, runner.state.value.phase)
        assertEquals(2, service.stopRunCount)
    }

    @Test
    fun `a run finishing while stop reads the state stays Idle`() = runTest(dispatcher) {
        val (runner, _) = port(this)
        val (callbacks, _) = recordCallbacks(runner)
        runner.start(plan(), "e1")
        testScheduler.runCurrent()
        // onFinished 走 binder 线程，可能落在 stop 读到 Running 之后、写 Stopping 之前
        runner.afterNextStateRead { callbacks.single().onFinished(RunOutcome.COMPLETED, null) }

        assertEquals(RunnerCommandResult.Accepted, runner.stop())

        assertEquals(RunnerPhase.Idle, runner.state.value.phase)
        assertTrue(runner.state.value.latestResult is ExecutionResult.Completed)
        assertEquals(RunnerCommandResult.Accepted, runner.start(plan(), "e2"))
    }

    @Test
    fun `saveOnError is read per run and pushed to the service`() = runTest(dispatcher) {
        val service = FakePrivilegedService()
        val (runner, _) = port(this, service, saveOnError = { false })

        assertEquals(RunnerCommandResult.Accepted, runner.start(plan(), "e1"))
        advanceUntilIdle()

        assertFalse(service.saveOnError)
    }

    @Test
    fun `backend switch rejected once stops residual virtual display and retries`() = runTest(dispatcher) {
        val service = FakePrivilegedService()
        service.setVirtualDisplayBackendHandler = { service.stopVirtualDisplayCount > 0 }
        val (runner, _) = port(this, service, virtualDisplayBackend = { VirtualDisplayBackend.VDM })

        assertEquals(RunnerCommandResult.Accepted, runner.start(plan(), "e1"))
        advanceUntilIdle()

        assertEquals(1, service.stopVirtualDisplayCount)
        assertEquals(
            listOf(VirtualDisplayBackendMode.VDM, VirtualDisplayBackendMode.VDM),
            service.setVirtualDisplayBackendCalls,
        )
    }

    @Test
    fun `vdm display creation failure rejects with dedicated vdm error message`() = runTest(dispatcher) {
        val service = FakePrivilegedService().apply {
            startVirtualDisplayResult = DefaultDisplayConfig.DISPLAY_NONE
        }
        val (runner, _) = port(this, service, virtualDisplayBackend = { VirtualDisplayBackend.VDM })

        val result = runner.start(plan(), "e1") as RunnerCommandResult.Rejected
        assertEquals(uiTextOf(R.string.msg_reject_vdm_display_failed), result.reason)
    }

    /** dpi 跟着预设走，不再是写死的常量 */
    @Test
    fun `background run builds the virtual display from the selected preset`() = runTest(dispatcher) {
        val service = FakePrivilegedService()
        val preset = ResolutionPresets.builtIn[1]
        val (runner, _) = port(this, service, resolutionPreset = { preset })

        assertEquals(RunnerCommandResult.Accepted, runner.start(plan(), "e1"))
        advanceUntilIdle()

        assertEquals(Triple(1920, 1080, 280), service.lastVirtualDisplayResolution)
    }

    /** 卡死的那次调用由 callOrRestart 重启特权进程，这一轮按「无响应」拒绝收尾，不再往下投 startRun */
    @Test
    fun `stuck display call rejects the run and returns to Idle`() = runTest(dispatcher) {
        val service = FakePrivilegedService()
        val servicePort = FakePrivilegedServicePort(service).apply { stuckCall = "startVirtualDisplay" }
        val (runner, _) = port(this, service, servicePort)

        val rejected = runner.start(plan(), "e1") as RunnerCommandResult.Rejected
        advanceUntilIdle()

        assertTrue(rejected.reason.isResource(R.string.msg_fail_privileged_stuck))
        assertEquals(RunnerPhase.Idle, runner.state.value.phase)
        assertEquals(null, service.lastRunPlanJson)
    }

    /** 对齐 MaaPiCli：先 resource.path，再 controller.attach_resource_path */
    @Test
    fun `controller attach resource paths are loaded after resource paths`() = runTest(dispatcher) {
        val service = FakePrivilegedService()
        val (runner, _) = port(this, service)
        val attached = plan().copy(
            controller = ControllerDefinition(attachResourcePaths = listOf("resource_adb")),
        )

        assertEquals(RunnerCommandResult.Accepted, runner.start(attached, "e1"))
        advanceUntilIdle()

        val payload = runPlanWireJson.decodeFromString(RunPlanPayload.serializer(), service.lastRunPlanJson!!)
        val piRoot = File(temp.root, "pi")
        assertEquals(
            listOf(File(piRoot, "./base").absolutePath, File(piRoot, "resource_adb").absolutePath),
            payload.resourcePaths,
        )
    }

    /** 特权进程可能在两轮之间重启过，sink 要每轮都注册，不能只在绑定时注册一次 */
    @Test
    fun `text input sink is registered on every run`() = runTest(dispatcher) {
        val service = FakePrivilegedService()
        val (runner, _) = port(this, service)

        assertEquals(RunnerCommandResult.Accepted, runner.start(plan(), "e1"))
        advanceUntilIdle()

        assertTrue(service.textInputSink === textInputSink)
    }

    @Test
    fun `start rejection during Stopping returns to Idle`() = runTest(dispatcher) {
        val service = FakePrivilegedService()
        val hold = CompletableDeferred<Unit>()
        val servicePort = FakePrivilegedServicePort(service).apply { holdUseService = hold }
        val (runner, _) = port(this, service, servicePort)

        val started = async { runner.start(plan(), "e1") }
        advanceUntilIdle()
        assertEquals(RunnerPhase.Preparing, runner.state.value.phase)

        assertEquals(RunnerCommandResult.Accepted, runner.stop())
        service.startRunResult = false
        hold.complete(Unit)
        advanceUntilIdle()

        assertTrue(started.await() is RunnerCommandResult.Rejected)
        assertEquals(RunnerPhase.Idle, runner.state.value.phase)
        assertTrue(runner.state.value.latestResult is ExecutionResult.Cancelled)
    }

    /** 以前是 IllegalStateException 的英文 message 原样进触发日志 */
    @Test
    fun `a backend that is not ready rejects with a localized reason`() = runTest(dispatcher) {
        val servicePort = FakePrivilegedServicePort().apply {
            connectResult = ServiceConnectResult.NotReady(RemoteBackend.SHIZUKU, RemoteAccessFailure.UNAVAILABLE)
        }
        val (runner, _) = port(this, servicePort = servicePort)

        val rejected = runner.start(plan(), "e1") as RunnerCommandResult.Rejected

        assertTrue(rejected.reason.isResource(R.string.msg_backend_not_running))
        assertEquals(RunnerPhase.Idle, runner.state.value.phase)
    }

    @Test
    fun `cancellation during prepare rethrows and returns to Idle`() = runTest(dispatcher) {
        val hold = CompletableDeferred<Unit>()
        val servicePort = FakePrivilegedServicePort().apply { holdUseService = hold }
        val (runner, _) = port(this, servicePort = servicePort)

        val started = async { runner.start(plan(), "e1") }
        advanceUntilIdle()
        assertEquals(RunnerPhase.Preparing, runner.state.value.phase)

        started.cancel()
        advanceUntilIdle()

        try {
            started.await()
            error("expected CancellationException")
        } catch (_: CancellationException) {
        }
        assertEquals(RunnerPhase.Idle, runner.state.value.phase)
        assertTrue(runner.state.value.latestResult is ExecutionResult.Failed)
    }

    @Test
    fun `events carry the task that was current when they arrived`() = runTest(dispatcher) {
        val (runner, _) = port(this)
        val (callbacks, events) = recordCallbacks(runner)

        runner.start(twoTaskPlan(), "e1")
        val callback = callbacks.single()
        callback.onTaskStarted("启动游戏", 0, 2)
        callback.onEvent("Tasker.Task.Failed", """{"entry":"Start"}""")
        callback.onTaskStarted("领取奖励", 1, 2)

        val failed = events.single { (it.event as? RunnerEvent.Callback)?.message == "Tasker.Task.Failed" }
        assertEquals("e1", failed.executionId)
        assertEquals("启动", failed.taskLabel)
        assertEquals("领取奖励", runner.state.value.activeExecution?.currentTaskName)
    }

    @Test
    fun `a task cut short by stop is marked cancelled on its finish marker`() = runTest(dispatcher) {
        val (runner, _) = port(this)
        val (callbacks, events) = recordCallbacks(runner)

        runner.start(twoTaskPlan(), "e1")
        val callback = callbacks.single()
        callback.onTaskStarted("启动游戏", 0, 2)
        callback.onTaskFinished("启动游戏", false, "Failed", true)

        val finished = events.single { it.event is RunnerEvent.TaskFinished }.event
        assertEquals(RunnerEvent.TaskFinished(0, success = false, cancelled = true), finished)
    }

    @Test
    fun `a burst while the collector is parked drops nothing`() = runTest(dispatcher) {
        val (runner, _) = port(this)
        val (callbacks, _) = recordCallbacks(runner)
        val received = mutableListOf<RunnerEvent>()
        backgroundScope.launch { runner.events.collect { received += it.event } }
        runner.start(plan(), "e1")
        testScheduler.runCurrent()
        received.clear()

        val callback = callbacks.single()
        callback.onAgentOutput("买到了", false)
        repeat(1_000) { callback.onEvent("Node.PipelineNode.Starting", """{"name":"n$it"}""") }
        assertEquals(0, received.size)
        testScheduler.runCurrent()

        assertEquals(RunnerEvent.AgentOutput("买到了", false), received.first())
        assertEquals(1_001, received.size)
    }

    @Test
    fun `the terminal marker is emitted before state turns idle`() = runTest(dispatcher) {
        val (runner, _) = port(this)
        val (callbacks, events) = recordCallbacks(runner)
        var phaseAtMarker: RunnerPhase? = null
        backgroundScope.launch(UnconfinedTestDispatcher(testScheduler)) {
            runner.events.collect {
                if (it.event is RunnerEvent.ExecutionFinished) phaseAtMarker = runner.state.value.phase
            }
        }

        runner.start(plan(), "e1")
        callbacks.single().onFinished(RunOutcome.COMPLETED, null)

        assertEquals(RunnerPhase.Running, phaseAtMarker)
        assertEquals(RunnerPhase.Idle, runner.state.value.phase)
        assertEquals(listOf("e1"), events.filter { it.event is RunnerEvent.ExecutionFinished }.map { it.executionId })
    }

    /** 测试用的 APK 路径读不到描述，名字退到 agent[n] */
    @Test
    fun `an agent launch failure names the agent and points at debug mode`() = runTest(dispatcher) {
        val (runner, _) = port(this)
        val (callbacks, _) = recordCallbacks(runner)

        runner.start(plan(), "e1")
        callbacks.single().onFinished(RunOutcome.AGENT_LAUNCH_FAILED, "1")

        assertEquals(
            uiTextOf(R.string.msg_fail_debug_hint, uiTextOf(R.string.msg_fail_agent_launch, "agent[1]")),
            (runner.state.value.latestResult as ExecutionResult.Failed).reason,
        )
    }

    @Test
    fun `an agent launch failure drops the hint once debug mode is on`() = runTest(dispatcher) {
        var debug = false
        val (runner, _) = port(this, debugMode = { debug })
        val (callbacks, _) = recordCallbacks(runner)

        runner.start(plan(), "e1")
        debug = true
        callbacks.single().onFinished(RunOutcome.AGENT_LAUNCH_FAILED, "")

        assertEquals(
            uiTextOf(R.string.msg_fail_agent_launch_any),
            (runner.state.value.latestResult as ExecutionResult.Failed).reason,
        )
    }

    @Test
    fun `web requests and closes are forwarded with the execution and original service`() = runTest(dispatcher) {
        val host = mockk<WebViewHost>(relaxed = true)
        val service = FakePrivilegedService()
        val (runner, _) = port(this, service, webViewHost = host)
        val (callbacks, _) = recordCallbacks(runner)
        runner.start(plan(), "e1")
        val callback = callbacks.single()
        callback.onWebViewRequested(service, 7, "https://example.org/", "script.js", "out.json", 123)
        val request = slot<WebViewRequest>()
        verify { host.open(capture(request)) }
        with(request.captured) {
            assertEquals("e1", executionId)
            assertEquals(7L, id)
            assertTrue(this.service === service)
            assertEquals("https://example.org/", url)
            assertEquals("script.js", script)
            assertEquals("out.json", output)
            assertEquals(123L, deadlineMs)
        }
        callback.onWebViewClosed(7)
        verify { host.close("e1", 7) }
    }

    @Test
    fun `stale web request replies to its original service without opening a window`() = runTest(dispatcher) {
        val host = mockk<WebViewHost>(relaxed = true)
        val oldService = mockk<RemoteService>(relaxed = true)
        val (runner, _) = port(this, webViewHost = host)
        val (callbacks, _) = recordCallbacks(runner)
        runner.start(plan(), "e1")
        val stale = callbacks.single()
        stale.onFinished(RunOutcome.COMPLETED, null)
        runner.start(plan(), "e2")

        stale.onWebViewRequested(oldService, 7, "https://example.org/", "script.js", "out.json", 123)

        verify(exactly = 1) { oldService.finishWebView(7, false) }
        verify(exactly = 0) { host.open(any()) }
    }

    @Test
    fun `a callback from the previous run cannot touch the next one`() = runTest(dispatcher) {
        val (runner, _) = port(this)
        val (callbacks, events) = recordCallbacks(runner)

        runner.start(plan(), "e1")
        val stale = callbacks.single()
        stale.onFinished(RunOutcome.COMPLETED, null)
        runner.start(plan(), "e2")

        stale.onEvent("Tasker.Task.Failed", """{"entry":"Start"}""")
        stale.onTaskFinished("启动游戏", false, "late", false)
        stale.onFinished(RunOutcome.FAILED, "late")

        val active = runner.state.value.activeExecution
        assertEquals("e2", active?.executionId)
        assertEquals(emptyList<TaskResult>(), active?.taskResults)
        assertEquals(RunnerPhase.Running, runner.state.value.phase)
        assertEquals("e1", events.last().executionId)
        assertEquals(1, events.count { it.event is RunnerEvent.ExecutionFinished })
    }

    @Test
    fun `an aborted run still emits its terminal marker`() = runTest(dispatcher) {
        val servicePort = FakePrivilegedServicePort()
        val (runner, _) = port(this, servicePort = servicePort)
        val (_, events) = recordCallbacks(runner)

        runner.start(plan(), "e1")
        servicePort.emit(PrivilegedServiceState.Died)
        advanceTimeBy(1_500)
        testScheduler.runCurrent()

        assertEquals(RunnerPhase.Idle, runner.state.value.phase)
        assertEquals(listOf("e1"), events.filter { it.event is RunnerEvent.ExecutionFinished }.map { it.executionId })
    }

    @Test
    fun `privileged death followed by Shizuku stopping within 1s reports Shizuku stopped`() = runTest(dispatcher) {
        val servicePort = FakePrivilegedServicePort()
        val accessPort = FakeRemoteAccessPort(RemoteAccessState(shizukuAvailable = true, shizukuGranted = true))
        val (runner, _) = port(this, servicePort = servicePort, accessPort = accessPort)

        runner.start(plan(), "e1")
        servicePort.emit(PrivilegedServiceState.Died)
        advanceTimeBy(300)
        testScheduler.runCurrent()
        // Shizuku 死讯晚到 300ms
        accessPort.emit(RemoteAccessState(shizukuAvailable = false, shizukuGranted = false))
        testScheduler.runCurrent()

        assertEquals(RunnerPhase.Idle, runner.state.value.phase)
        val result = runner.state.value.latestResult as ExecutionResult.Failed
        assertTrue(result.reason.isResource(R.string.service_died_shizuku_stopped))
    }

    @Test
    fun `privileged death while Shizuku stays alive reports generic privileged exit`() = runTest(dispatcher) {
        val servicePort = FakePrivilegedServicePort()
        val accessPort = FakeRemoteAccessPort(RemoteAccessState(shizukuAvailable = true, shizukuGranted = true))
        val (runner, _) = port(this, servicePort = servicePort, accessPort = accessPort)

        runner.start(plan(), "e1")
        servicePort.emit(PrivilegedServiceState.Died)
        advanceTimeBy(1_100)
        testScheduler.runCurrent()

        assertEquals(RunnerPhase.Idle, runner.state.value.phase)
        val result = runner.state.value.latestResult as ExecutionResult.Failed
        assertTrue(result.reason.isResource(R.string.msg_fail_privileged_exited))
    }

    @Test
    fun `privileged death on Root backend aborts immediately without waiting for Shizuku`() = runTest(dispatcher) {
        val servicePort = FakePrivilegedServicePort().apply { currentBackend = RemoteBackend.ROOT }
        val accessPort = FakeRemoteAccessPort(RemoteAccessState(shizukuAvailable = false, configuredBackend = RemoteBackend.ROOT))
        val (runner, _) = port(this, servicePort = servicePort, accessPort = accessPort)

        runner.start(plan(), "e1")
        servicePort.emit(PrivilegedServiceState.Died)
        repeat(4) { testScheduler.runCurrent() }

        assertEquals(RunnerPhase.Idle, runner.state.value.phase)
        val result = runner.state.value.latestResult as ExecutionResult.Failed
        assertTrue(result.reason.isResource(R.string.msg_fail_privileged_exited))
    }

    /** 主动断开会 destroy 远端，死亡通知先解绑了，只看得到 Disconnected；不收回就永远锁着 */
    @Test
    fun `an unbind mid-run aborts instead of waiting forever`() = runTest(dispatcher) {
        val servicePort = FakePrivilegedServicePort()
        val (runner, _) = port(this, servicePort = servicePort)

        runner.start(plan(), "e1")
        servicePort.emit(PrivilegedServiceState.Disconnected)
        repeat(4) { testScheduler.runCurrent() }

        assertEquals(RunnerPhase.Idle, runner.state.value.phase)
        val result = runner.state.value.latestResult as ExecutionResult.Failed
        assertTrue(result.reason.isResource(R.string.msg_fail_privileged_exited))
    }

    /** 换身份重起：旧进程被 destroy，状态从 Connected 直接进 Connecting，同样要收回 */
    @Test
    fun `a respawn mid-run aborts the round`() = runTest(dispatcher) {
        val servicePort = FakePrivilegedServicePort()
        val (runner, _) = port(this, servicePort = servicePort)

        runner.start(plan(), "e1")
        assertEquals(RunnerPhase.Running, runner.state.value.phase)
        servicePort.emit(PrivilegedServiceState.Connecting)
        repeat(4) { testScheduler.runCurrent() }

        assertEquals(RunnerPhase.Idle, runner.state.value.phase)
    }

    /** 投递前那段在连特权进程，换后端时先断再连是正常过程，不能当成远端没了 */
    @Test
    fun `reconnecting while preparing does not abort`() = runTest(dispatcher) {
        val service = FakePrivilegedService()
        val hold = CompletableDeferred<Unit>()
        val servicePort = FakePrivilegedServicePort(service).apply { holdUseService = hold }
        val (runner, _) = port(this, service, servicePort)

        val started = async { runner.start(plan(), "e1") }
        advanceUntilIdle()
        assertEquals(RunnerPhase.Preparing, runner.state.value.phase)
        servicePort.emit(PrivilegedServiceState.Disconnected)
        advanceUntilIdle()
        servicePort.emit(PrivilegedServiceState.Connecting)
        advanceUntilIdle()
        assertEquals(RunnerPhase.Preparing, runner.state.value.phase)
        servicePort.emit(PrivilegedServiceState.Connected)
        hold.complete(Unit)
        advanceUntilIdle()

        assertEquals(RunnerCommandResult.Accepted, started.await())
        assertEquals(RunnerPhase.Running, runner.state.value.phase)
    }

    @Test
    fun `start refreshes self battery and background exemption before setup`() = runTest(dispatcher) {
        val service = FakePrivilegedService()
        val (runner, _) = port(this, service, packageName = "com.example.maafw", appUid = 10200)

        assertEquals(RunnerCommandResult.Accepted, runner.start(plan(), "e1"))
        assertEquals(
            listOf(Triple("com.example.maafw", 10200, PrivilegedGrant.BATTERY or PrivilegedGrant.BACKGROUND)),
            service.grantPermissionsCalls,
        )
    }

    @Test
    fun `non-stuck battery exemption failure does not block starting run`() = runTest(dispatcher) {
        val service = FakePrivilegedService().apply {
            grantPermissionsError = IllegalStateException("transient failure")
        }
        val (runner, _) = port(this, service, packageName = "com.example.maafw", appUid = 10200)

        assertEquals(RunnerCommandResult.Accepted, runner.start(plan(), "e1"))
        assertEquals(RunnerPhase.Running, runner.state.value.phase)
    }

    @Test
    fun `stuck battery exemption fails preparation with stuck error`() = runTest(dispatcher) {
        val service = FakePrivilegedService()
        val servicePort = FakePrivilegedServicePort(service).apply { stuckCall = "grantSelfBatteryExemption" }
        val (runner, _) = port(this, service, servicePort, packageName = "com.example.maafw", appUid = 10200)

        val result = runner.start(plan(), "e1") as RunnerCommandResult.Rejected
        assertTrue(result.reason.isResource(R.string.msg_fail_privileged_stuck))
        assertEquals(RunnerPhase.Idle, runner.state.value.phase)
    }

    companion object {
        @JvmStatic
        @BeforeClass
        fun mockObjects() = mockkObject(MaaDispatchers, AppPaths)

        @JvmStatic
        @AfterClass
        fun unmockObjects() = unmockkObject(MaaDispatchers, AppPaths)
    }
}
