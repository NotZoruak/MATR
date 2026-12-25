package com.aliothmoon.maafw.session

import com.aliothmoon.maafw.MaaDispatchers
import com.aliothmoon.maafw.config.InMemoryUserConfigurationStore
import com.aliothmoon.maafw.constant.AppFiles
import com.aliothmoon.maafw.constant.AppPaths
import com.aliothmoon.maafw.domain.ConfiguredTask
import com.aliothmoon.maafw.domain.ControllerDefinition
import com.aliothmoon.maafw.domain.ProjectDefinition
import com.aliothmoon.maafw.domain.ProjectMetadata
import com.aliothmoon.maafw.domain.ResourceDefinition
import com.aliothmoon.maafw.domain.RunConfiguration
import com.aliothmoon.maafw.domain.RunConfigurationId
import com.aliothmoon.maafw.domain.RunMode
import com.aliothmoon.maafw.domain.TaskDefinition
import com.aliothmoon.maafw.domain.TaskGroupDefinition
import com.aliothmoon.maafw.domain.ThemeMode
import com.aliothmoon.maafw.domain.UserConfiguration
import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.i18n.AppLocales
import com.aliothmoon.maafw.i18n.isResource
import com.aliothmoon.maafw.privileged.FakeDisplaySizeGateway
import com.aliothmoon.maafw.privileged.FakePermissionGateway
import com.aliothmoon.maafw.privileged.FakePrivilegedService
import com.aliothmoon.maafw.privileged.FakePrivilegedServicePort
import com.aliothmoon.maafw.privileged.PrivilegedServiceState
import com.aliothmoon.maafw.privileged.ShizukuReadiness
import com.aliothmoon.maafw.privileged.ShizukuReadinessStage
import com.aliothmoon.maafw.privileged.RemoteAccessState
import com.aliothmoon.maafw.domain.RemoteBackend
import com.aliothmoon.maafw.settings.FakeAppSettingsGateway
import com.aliothmoon.maafw.project.FakeProjectRepository
import com.aliothmoon.maafw.project.PiInstallCoordinator
import com.aliothmoon.maafw.project.PiInstaller
import com.aliothmoon.maafw.project.PiPackage
import com.aliothmoon.maafw.project.ProjectState
import com.aliothmoon.maafw.project.WelcomeResolver
import com.aliothmoon.maafw.runner.RUN_LOG_CAPACITY
import com.aliothmoon.maafw.runner.RecordingEventRunnerPort
import com.aliothmoon.maafw.runner.RecordingPreviewPort
import com.aliothmoon.maafw.runner.DisplayHazardPrecheck
import com.aliothmoon.maafw.runner.DisplayHazards
import com.aliothmoon.maafw.runner.ForegroundModePrecheck
import com.aliothmoon.maafw.runner.KeepAliveHook
import com.aliothmoon.maafw.runner.RecordingRunKeepAlive
import com.aliothmoon.maafw.runner.ResolutionPresets
import com.aliothmoon.maafw.runner.DiscardingRunJournal
import com.aliothmoon.maafw.runner.RunLauncher
import com.aliothmoon.maafw.runner.RunLogRecorder
import com.aliothmoon.maafw.runner.RunSessionLogStore
import com.aliothmoon.maafw.i18n.UiText
import com.aliothmoon.maafw.runner.FocusChannel
import com.aliothmoon.maafw.runner.FocusContentResolver
import com.aliothmoon.maafw.runner.FocusDispatcher
import com.aliothmoon.maafw.runner.FocusMessage
import com.aliothmoon.maafw.runner.GameFpsReader
import com.aliothmoon.maafw.runner.GameFpsWatcher
import com.aliothmoon.maafw.runner.PassthroughFocusContentResolver
import com.aliothmoon.maafw.runner.RunLogKind
import com.aliothmoon.maafw.runner.RunnerEvent
import com.aliothmoon.maafw.runner.RunnerPhase
import com.aliothmoon.maafw.runner.RunnerPort
import com.aliothmoon.maafw.runner.StubRunnerPort
import com.aliothmoon.maafw.runner.StubRunnerScenario
import com.aliothmoon.maafw.runner.TaskRange
import com.aliothmoon.maafw.runner.isBusy
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.advanceUntilIdle
import io.mockk.Runs
import io.mockk.clearMocks
import io.mockk.every
import io.mockk.just
import io.mockk.mockkObject
import io.mockk.unmockkObject
import io.mockk.verify
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.test.setMain
import kotlinx.serialization.json.JsonObject
import java.io.File
import java.io.FileNotFoundException
import java.io.InputStream
import kotlin.io.path.createTempDirectory
import org.junit.After
import org.junit.AfterClass
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.BeforeClass
import org.junit.Test

/** 不带任何条目的 PI 包；解包走完整条路径但一个文件都不落 */
private object EmptyPiPackage : PiPackage {
    override fun manifest(): List<String> = emptyList()

    override fun open(path: String): InputStream = throw FileNotFoundException(path)
}

@OptIn(ExperimentalCoroutinesApi::class)
class SessionViewModelTest {

    private val mainDispatcher = UnconfinedTestDispatcher()
    private val emptyJson = JsonObject(emptyMap())

    private val definition = ProjectDefinition(
        name = "demo",
        version = "1",
        controllers = listOf(ControllerDefinition()),
        resources = listOf(ResourceDefinition("官服", listOf("./base"))),
        tasks = listOf(
            TaskDefinition(
                name = "启动游戏",
                entry = "Start",
                label = "启动游戏",
                description = null,
                groups = emptyList(),
                optionNames = emptyList(),
                pipelineOverride = emptyJson,
                controllers = emptyList(),
                resources = emptyList(),
                defaultCheck = true,
            ),
        ),
        groups = listOf(TaskGroupDefinition(name = "ungrouped", isUngrouped = true)),
        options = emptyMap(),
        templates = emptyList(),
        translations = mapOf("tip.canister" to "显影罐不足"),
    )

    @Before
    fun setUp() {
        clearMocks(MaaDispatchers, AppPaths, AppLocales)
        every { MaaDispatchers.Default } returns mainDispatcher
        every { MaaDispatchers.IO } returns mainDispatcher
        // VM init 就会去解包，落点必须先指走：AppPaths 在单测里没 init 过，直读 lateinit 会抛
        every { AppPaths.ROOT } returns createTempDirectory("pi-install").toFile()
        every { AppPaths.LOG_DIR } returns createTempDirectory("run-log").toFile()
        // SetLanguage 直落 AppLocales，桩掉免得单测碰 AppCompatDelegate
        every { AppLocales.apply(any()) } just Runs
        Dispatchers.setMain(mainDispatcher)
    }

    @After
    fun tearDown() {
        Dispatchers.resetMain()
    }

    private fun readyStore(
        configId: RunConfigurationId = RunConfigurationId("c1"),
        tasks: List<ConfiguredTask> = listOf(ConfiguredTask("启动游戏", instanceId = "t1")),
    ) = InMemoryUserConfigurationStore(
        UserConfiguration(
            initialized = true,
            activeResourceName = "官服",
            configurations = listOf(RunConfiguration(configId, "日常", tasks)),
            activeConfigurationId = configId,
        ),
    )

    /**
     * 带上真实的前台拦截（只拦定时）与保活挂载物：手动路径不受影响，
     * overlay Start 的用例才证明它真的送到了 runner
     */
    private fun TestScope.launcherFor(
        project: FakeProjectRepository,
        store: InMemoryUserConfigurationStore,
        runner: RunnerPort,
        settings: FakeAppSettingsGateway,
        hazards: DisplayHazards = DisplayHazards(),
    ) = RunLauncher(
        projectRepository = project,
        configurationStore = store,
        runnerPort = runner,
        prechecks = listOf(ForegroundModePrecheck, DisplayHazardPrecheck { hazards }),
        hooks = listOf(KeepAliveHook(RecordingRunKeepAlive())),
        runMode = { settings.runMode.value },
        scope = backgroundScope,
        journal = DiscardingRunJournal,
        renderText = { it.toString() },
    )

    private fun TestScope.createVm(
        store: InMemoryUserConfigurationStore = readyStore(),
        project: FakeProjectRepository = FakeProjectRepository(ProjectState.Ready(definition, emptyList())),
        runner: StubRunnerPort = StubRunnerPort(
            scope = kotlinx.coroutines.CoroutineScope(mainDispatcher),
            scenario = StubRunnerScenario(prepareDelayMillis = 0, taskDelayMillis = 0),
        ),
        permissions: FakePermissionGateway = FakePermissionGateway(),
        servicePort: FakePrivilegedServicePort = FakePrivilegedServicePort(),
        settings: FakeAppSettingsGateway = FakeAppSettingsGateway(),
        displaySize: FakeDisplaySizeGateway = FakeDisplaySizeGateway(),
        preview: RecordingPreviewPort = RecordingPreviewPort(),
        welcomeResolver: WelcomeResolver = WelcomeResolver { null },
        hazards: DisplayHazards = DisplayHazards(),
    ): Triple<SessionViewModel, InMemoryUserConfigurationStore, StubRunnerPort> {
        val focusDispatcher = focusDispatcherFor(runner)
        val vm = SessionViewModel(
            projectRepository = project,
            configurationStore = store,
            runnerPort = runner,
            runLauncher = launcherFor(project, store, runner, settings, hazards),
            previewPort = preview,
            permissionGateway = permissions,
            servicePort = servicePort,
            displaySize = displaySize,
            appSettings = settings,
            focusDispatcher = focusDispatcher,
            recorder = recorderFor(focusDispatcher),
            gameFpsWatcher = GameFpsWatcher(
                object : GameFpsReader {
                    override suspend fun readGameFps(): Float? = 60f
                },
                DiscardingRunJournal,
                backgroundScope,
            ),
            piInstall = emptyPiInstall(),
            welcomeResolver = welcomeResolver,
        )
        return Triple(vm, store, runner)
    }

    /** 只换 RunnerPort 的构造点；createVm 的返回三元组绑死了 StubRunnerPort */
    private fun TestScope.createVmWithRunner(
        runner: RunnerPort,
        focusDispatcher: FocusDispatcher = focusDispatcherFor(runner),
    ): SessionViewModel {
        val project = FakeProjectRepository(ProjectState.Ready(definition, emptyList()))
        val store = readyStore()
        val settings = FakeAppSettingsGateway()
        return SessionViewModel(
            projectRepository = project,
            configurationStore = store,
            runnerPort = runner,
            runLauncher = launcherFor(project, store, runner, settings),
            previewPort = RecordingPreviewPort(),
            permissionGateway = FakePermissionGateway(),
            servicePort = FakePrivilegedServicePort(),
            displaySize = FakeDisplaySizeGateway(),
            appSettings = settings,
            focusDispatcher = focusDispatcher,
            recorder = recorderFor(focusDispatcher),
            gameFpsWatcher = GameFpsWatcher(
                object : GameFpsReader {
                    override suspend fun readGameFps(): Float? = 60f
                },
                DiscardingRunJournal,
                backgroundScope,
            ),
            piInstall = emptyPiInstall(),
            welcomeResolver = WelcomeResolver { null },
        )
    }

    /**
     * 运行日志的产地；VM 只转发它的流
     *
     * 落盘那条路走不到——单测不经 `SessionLogHook` 开会话，[RunSessionLogStore] 的目录
     * 因此从头到尾没被碰过
     */
    private fun TestScope.recorderFor(focusDispatcher: FocusDispatcher) = RunLogRecorder(
        focusDispatcher = focusDispatcher,
        store = RunSessionLogStore(),
        renderText = { it.toString() },
        includeDetails = { false },
        scope = backgroundScope,
    )

    /**
     * 空清单的解包：VM 这一层只关心它放不放行 reload，解包本身另有 PiInstallerTest 覆盖
     */
    private fun emptyPiInstall() =
        PiInstallCoordinator(PiInstaller(EmptyPiPackage, versionCode = 1))

    /** 运行日志只从它那条流取事件，必须接在 VM 用的同一个 runner 上 */
    private fun TestScope.focusDispatcherFor(
        runner: RunnerPort,
        resolver: FocusContentResolver = PassthroughFocusContentResolver,
    ) = FocusDispatcher(
        projectRepository = FakeProjectRepository(ProjectState.Ready(definition, emptyList())),
        resolver = resolver,
        runnerPort = runner,
        scope = backgroundScope,
    )

    @Test
    fun `preview touch carries the contact through to the port`() = runTest(mainDispatcher) {
        val preview = RecordingPreviewPort()
        val (vm, _, _) = createVm(preview = preview)
        advanceUntilIdle()

        vm.onIntent(SessionIntent.PreviewTouch(10, 20, PreviewTouchAction.Down, contact = 15))
        vm.onIntent(SessionIntent.PreviewTouch(11, 21, PreviewTouchAction.Move, contact = 15))
        vm.onIntent(SessionIntent.PreviewTouch(12, 22, PreviewTouchAction.Up, contact = 15))
        advanceUntilIdle()

        assertEquals(
            listOf(
                RecordingPreviewPort.Touch(10, 20, "down", 15),
                RecordingPreviewPort.Touch(11, 21, "move", 15),
                RecordingPreviewPort.Touch(12, 22, "up", 15),
            ),
            preview.touches,
        )
    }

    @Test
    fun `run log keeps only the latest entries and clears on intent`() = runTest(mainDispatcher) {
        val runner = RecordingEventRunnerPort()
        val vm = createVmWithRunner(runner)

        repeat(RUN_LOG_CAPACITY + 20) { index -> runner.emit(RunnerEvent.Log("line $index")) }
        // 屏上那份攒批发布：第一条即时，随后要等 FLUSH_INTERVAL
        advanceTimeBy(100)
        advanceUntilIdle()

        assertEquals(RUN_LOG_CAPACITY, vm.runLog.value.all.size)
        // 丢的是最老的，最新一条必须还在
        assertEquals(UiText.Verbatim("line ${RUN_LOG_CAPACITY + 19}"), vm.runLog.value.all.last().text)

        vm.onIntent(SessionIntent.ClearRunLog)
        advanceUntilIdle()
        assertTrue(vm.runLog.value.all.isEmpty())
    }

    /** 合成规则由 RunLogComposerTest 覆盖，这里只验 ViewModel 确实把事件送进了合成器 */
    @Test
    fun `run log routes events through the composer`() = runTest(mainDispatcher) {
        val runner = RecordingEventRunnerPort()
        val vm = createVmWithRunner(runner)

        runner.emit(RunnerEvent.Callback("Tasker.Task.Succeeded", """{"entry":"启动游戏"}"""))
        runner.emit(RunnerEvent.Callback("Node.Action.Failed", """{"name":"NodeA"}"""))
        runner.emit(RunnerEvent.MalformedCallback("{}"))
        advanceTimeBy(100)
        advanceUntilIdle()

        // 认不出的节点回调被合成器丢掉
        assertEquals(
            listOf(RunLogKind.Success, RunLogKind.Error),
            vm.runLog.value.all.map { it.kind },
        )
    }

    /**
     * 补完之后按渠道分流；补完本身的规则见 FocusDispatcherTest
     *
     * dispatcher 与 VM 共用同一个 RunnerPort，事件才走得通那条补完流
     */
    @Test
    fun `focus with the log channel reaches the run log`() = runTest(mainDispatcher) {
        val runner = RecordingEventRunnerPort()
        val vm = createVmWithRunner(runner)

        runner.emit(RunnerEvent.Focus(FocusMessage(
                message = "Node.PipelineNode.Succeeded",
                content = "显影罐不足",
                channels = setOf(FocusChannel.Log),
                trace = false,
            )))
        advanceUntilIdle()

        assertEquals(RunLogKind.Focus, vm.runLog.value.all.single().kind)
        assertEquals(UiText.Verbatim("显影罐不足"), vm.runLog.value.all.single().text)
    }

    /** 只声明 toast 的模板不进日志 */
    @Test
    fun `toast only focus does not reach the log`() = runTest(mainDispatcher) {
        val runner = RecordingEventRunnerPort()
        val vm = createVmWithRunner(runner)

        runner.emit(RunnerEvent.Focus(FocusMessage(
                message = "Node.PipelineNode.Succeeded",
                content = "弹一下",
                channels = setOf(FocusChannel.Toast),
                trace = false,
            )))
        advanceUntilIdle()

        assertTrue(vm.runLog.value.all.isEmpty())
    }

    /** 「只看关键」留下合成过的，滤掉没被合成的原始回调 */
    @Test
    fun `essential filter drops raw callbacks`() = runTest(mainDispatcher) {
        val runner = RecordingEventRunnerPort()
        val vm = createVmWithRunner(runner)

        runner.emit(RunnerEvent.Callback("Controller.Action.Succeeded", """{"action":"Screencap"}"""))
        runner.emit(RunnerEvent.Callback("Node.Recognition.Failed", """{"name":"NodeB"}"""))
        runner.emit(RunnerEvent.Callback("Tasker.Task.Starting", """{"entry":"启动游戏"}"""))
        advanceTimeBy(100)
        advanceUntilIdle()

        // 只剩「任务开始」；截图动作与节点识别失败都是原始回调，节点失败在协议里是正常控制流
        assertEquals(
            listOf(RunLogKind.Info),
            vm.runLog.value.progress.map { it.kind },
        )
    }

    /** 回归：指纹曾算在 URL 上，远端公告改了内容也不再弹 */
    @Test
    fun `URL welcome prompts again once its content changes`() = runTest(mainDispatcher) {
        val url = "https://example.com/anno.md"
        var body = "旧公告"
        val project = FakeProjectRepository(
            ProjectState.Ready(
                definition.copy(metadata = ProjectMetadata(welcome = listOf(url), welcomeDeclarations = listOf(url))),
                emptyList(),
            ),
        )
        val (vm, store, _) = createVm(project = project, welcomeResolver = WelcomeResolver { body })
        advanceUntilIdle()
        assertEquals(listOf("旧公告"), vm.uiState.value.welcomePrompt)

        vm.onIntent(SessionIntent.DismissWelcome)
        advanceUntilIdle()
        assertTrue(vm.uiState.value.welcomePrompt.isEmpty())

        body = "新公告"
        val (relaunched, _, _) = createVm(store = store, project = project, welcomeResolver = WelcomeResolver { body })
        advanceUntilIdle()
        assertEquals(listOf("新公告"), relaunched.uiState.value.welcomePrompt)
    }

    @Test
    fun `URL welcome that fails to load does not prompt`() = runTest(mainDispatcher) {
        val url = "https://example.com/anno.md"
        val project = FakeProjectRepository(
            ProjectState.Ready(
                definition.copy(metadata = ProjectMetadata(welcome = listOf(url), welcomeDeclarations = listOf(url))),
                emptyList(),
            ),
        )
        val (vm, store, _) = createVm(project = project)
        advanceUntilIdle()
        assertTrue(vm.uiState.value.welcomePrompt.isEmpty())

        vm.onIntent(SessionIntent.DismissWelcome)
        advanceUntilIdle()
        assertEquals(null, store.current.welcomeFingerprint)
    }

    @Test
    fun `unsupported controller tasks cannot be added or checked`() = runTest(mainDispatcher) {
        val pcTask = definition.tasks.single().copy(name = "PC", entry = "PC", label = "PC", controllers = listOf("Win32"))
        val project = FakeProjectRepository(
            ProjectState.Ready(definition.copy(tasks = definition.tasks + pcTask), emptyList()),
        )
        val store = readyStore(tasks = listOf(ConfiguredTask("PC", enabled = false, instanceId = "pc")))
        val (vm, _, _) = createVm(store = store, project = project)
        advanceUntilIdle()

        vm.onIntent(SessionIntent.ToggleTask(RunConfigurationId("c1"), "pc", true))
        vm.onIntent(SessionIntent.ConfirmAddTasks(RunConfigurationId("c1"), listOf("PC", "启动游戏")))
        advanceUntilIdle()

        val tasks = store.current.configurations.single().tasks
        assertEquals(listOf("PC" to false, "启动游戏" to true), tasks.map { it.taskName to it.enabled })
    }

    @Test
    fun `initialize runs once when project ready and config uninitialized`() = runTest(mainDispatcher) {
        val store = InMemoryUserConfigurationStore(UserConfiguration())
        val project = FakeProjectRepository(ProjectState.Ready(definition, emptyList()))
        createVm(store = store, project = project)
        advanceUntilIdle()
        assertTrue(store.current.initialized)
        assertEquals("官服", store.current.activeResourceName)
    }

    @Test
    fun `stale resource selection is cleared and noticed only until the next launch`() = runTest(mainDispatcher) {
        val store = InMemoryUserConfigurationStore(
            UserConfiguration(initialized = true, activeResourceName = "universal"),
        )
        val (vm, _, _) = createVm(store = store)
        backgroundScope.launch { vm.uiState.collect {} }
        advanceUntilIdle()

        assertNull(store.current.activeResourceName)
        assertEquals("官服", vm.uiState.value.environment?.resource?.name)
        assertEquals(
            1,
            vm.uiState.value.sessionDiagnostics.count {
                it.message.isResource(R.string.diagnostic_resource_selection_missing)
            },
        )

        // 同一份 store 换一个 VM = 下次启动：存的已经是 null，提示也没带过来
        val (reopened, _, _) = createVm(store = store)
        backgroundScope.launch { reopened.uiState.collect {} }
        advanceUntilIdle()
        assertTrue(reopened.uiState.value.sessionDiagnostics.isEmpty())
    }

    @Test
    fun `selecting a resource drops the stale resource notice`() = runTest(mainDispatcher) {
        val store = InMemoryUserConfigurationStore(
            UserConfiguration(initialized = true, activeResourceName = "universal"),
        )
        val project = FakeProjectRepository(
            ProjectState.Ready(
                definition.copy(resources = definition.resources + ResourceDefinition("B 服", listOf("./bili"))),
                emptyList(),
            ),
        )
        val (vm, _, _) = createVm(store = store, project = project)
        backgroundScope.launch { vm.uiState.collect {} }
        advanceUntilIdle()
        assertEquals(1, vm.uiState.value.sessionDiagnostics.size)

        vm.onIntent(SessionIntent.SelectResource("B 服"))
        advanceUntilIdle()
        assertEquals("B 服", store.current.activeResourceName)
        assertTrue(vm.uiState.value.sessionDiagnostics.isEmpty())
    }

    @Test
    fun `create configuration appends and activates`() = runTest(mainDispatcher) {
        val (vm, store, _) = createVm()
        advanceUntilIdle()
        vm.onIntent(SessionIntent.CreateConfiguration("新配置"))
        advanceUntilIdle()
        assertEquals(2, store.current.configurations.size)
        assertEquals("新配置", store.current.configurations.last().name)
        assertEquals(store.current.configurations.last().id, store.current.activeConfigurationId)
    }

    @Test
    fun `update configuration writes name and duration limit together`() = runTest(mainDispatcher) {
        val (vm, store, _) = createVm()
        advanceUntilIdle()
        val id = store.current.configurations.first().id

        vm.onIntent(SessionIntent.UpdateConfiguration(id, name = "改名", runDurationLimitMinutes = 30))
        advanceUntilIdle()

        val updated = store.current.configurations.first { it.id == id }
        assertEquals("改名", updated.name)
        assertEquals(30, updated.runDurationLimitMinutes)
    }

    @Test
    fun `busy runner rejects configuration mutation`() = runTest(mainDispatcher) {
        val runner = StubRunnerPort(
            scope = backgroundScope,
            scenario = StubRunnerScenario(prepareDelayMillis = 60_000, taskDelayMillis = 60_000),
        )
        val (vm, store, _) = createVm(runner = runner)
        advanceUntilIdle()

        val effects = mutableListOf<SessionEffect>()
        backgroundScope.launch { vm.effects.collect { effects += it } }

        vm.onIntent(SessionIntent.Start())
        advanceUntilIdle()
        assertTrue(runner.state.value.phase.isBusy)

        val before = store.current
        vm.onIntent(SessionIntent.CreateConfiguration("locked"))
        vm.onIntent(
            SessionIntent.UpdateConfiguration(before.configurations.first().id, name = "locked", runDurationLimitMinutes = 30),
        )
        advanceUntilIdle()

        assertEquals(before, store.current)
        assertTrue(
            effects.any {
                it is SessionEffect.ShowMessage &&
                    it.message.isResource(R.string.msg_locked_while_running)
            },
        )
    }

    /** 两项都开着：逐个问，前面点过的跟着累积，全点完才开跑 */
    @Test
    fun `display hazards are confirmed one by one before starting`() = runTest(mainDispatcher) {
        val hazards = DisplayHazards(smartResolution = true, eyeProtectionSource = "xiaomi:screen_paper_mode_enabled")
        val runner = StubRunnerPort(
            scope = backgroundScope,
            scenario = StubRunnerScenario(prepareDelayMillis = 60_000, taskDelayMillis = 60_000),
        )
        val (vm, _, _) = createVm(runner = runner, hazards = hazards)
        advanceUntilIdle()
        val effects = mutableListOf<SessionEffect>()
        backgroundScope.launch { vm.effects.collect { effects += it } }

        vm.onIntent(SessionIntent.Start())
        advanceUntilIdle()
        val first = effects.filterIsInstance<SessionEffect.ConfirmStart>().single()
        assertTrue(first.prompt.isResource(R.string.precheck_smart_resolution_enabled))
        assertEquals(setOf(DisplayHazardPrecheck.SMART_RESOLUTION), first.acknowledged)
        assertEquals(RunnerPhase.Idle, runner.state.value.phase)

        vm.onIntent(SessionIntent.Start(acknowledged = first.acknowledged))
        advanceUntilIdle()
        val second = effects.filterIsInstance<SessionEffect.ConfirmStart>().last()
        assertTrue(second.prompt.isResource(R.string.precheck_eye_protection_enabled))
        assertEquals(
            setOf(DisplayHazardPrecheck.SMART_RESOLUTION, DisplayHazardPrecheck.EYE_PROTECTION),
            second.acknowledged,
        )

        vm.onIntent(SessionIntent.Start(acknowledged = second.acknowledged))
        advanceUntilIdle()
        assertEquals(2, effects.filterIsInstance<SessionEffect.ConfirmStart>().size)
        assertTrue(runner.state.value.phase.isBusy)
    }

    /** 点过头重发的那一轮仍只跑原来那一段，不变成整份 */
    @Test
    fun `confirmed start keeps the task range`() = runTest(mainDispatcher) {
        val runner = StubRunnerPort(
            scope = backgroundScope,
            scenario = StubRunnerScenario(prepareDelayMillis = 60_000, taskDelayMillis = 60_000),
        )
        val store = readyStore(
            tasks = listOf(
                ConfiguredTask("启动游戏", instanceId = "t1"),
                ConfiguredTask("启动游戏", instanceId = "t2"),
            ),
        )
        val (vm, _, _) = createVm(store = store, runner = runner, hazards = DisplayHazards(smartResolution = true))
        advanceUntilIdle()
        val effects = mutableListOf<SessionEffect>()
        backgroundScope.launch { vm.effects.collect { effects += it } }

        vm.onIntent(SessionIntent.Start(range = TaskRange.Only("t2")))
        advanceUntilIdle()
        val confirm = effects.filterIsInstance<SessionEffect.ConfirmStart>().single()
        assertEquals(TaskRange.Only("t2"), confirm.range)
        assertEquals(RunnerPhase.Idle, runner.state.value.phase)

        vm.onIntent(SessionIntent.Start(acknowledged = confirm.acknowledged, range = confirm.range))
        advanceUntilIdle()
        assertTrue(runner.state.value.phase.isBusy)
        assertEquals(1, runner.state.value.activeExecution?.totalTaskCount)
    }

    private fun TestScope.adbInputVm(permissions: FakePermissionGateway, runner: StubRunnerPort) =
        createVm(runner = runner, permissions = permissions, hazards = DisplayHazards(adbInputRestricted = true)).first

    private fun TestScope.slowRunner() = StubRunnerPort(
        scope = backgroundScope,
        scenario = StubRunnerScenario(prepareDelayMillis = 60_000, taskDelayMillis = 60_000),
    )

    /** 改系统安全设置要用户点头：弹窗只给按钮，点了才开，开成功接着跑 */
    @Test
    fun `adb input is enabled with root only after the user taps`() = runTest(mainDispatcher) {
        val permissions = FakePermissionGateway().apply { setBackend(RemoteBackend.ROOT) }
        val runner = slowRunner()
        val vm = adbInputVm(permissions, runner)
        advanceUntilIdle()
        val effects = mutableListOf<SessionEffect>()
        backgroundScope.launch { vm.effects.collect { effects += it } }

        vm.onIntent(SessionIntent.Start())
        advanceUntilIdle()
        val confirm = effects.filterIsInstance<SessionEffect.ConfirmStart>().single()
        assertTrue(confirm.canEnableAdbInput)
        assertEquals(0, permissions.enableAdbInputCount)
        assertEquals(RunnerPhase.Idle, runner.state.value.phase)

        vm.onIntent(SessionIntent.EnableAdbInputAndStart(confirm.acknowledged, confirm.range))
        advanceUntilIdle()
        assertEquals(1, permissions.enableAdbInputCount)
        assertTrue(runner.state.value.phase.isBusy)
    }

    @Test
    fun `failing to enable adb input does not start the run`() = runTest(mainDispatcher) {
        val permissions = FakePermissionGateway().apply {
            setBackend(RemoteBackend.ROOT)
            enableAdbInputResult = false
        }
        val runner = slowRunner()
        val vm = adbInputVm(permissions, runner)
        advanceUntilIdle()
        val effects = mutableListOf<SessionEffect>()
        backgroundScope.launch { vm.effects.collect { effects += it } }

        vm.onIntent(SessionIntent.EnableAdbInputAndStart(setOf(DisplayHazardPrecheck.ADB_INPUT)))
        advanceUntilIdle()
        assertTrue(effects.hasMessage(R.string.precheck_enable_adb_input_failed))
        assertEquals(RunnerPhase.Idle, runner.state.value.phase)
    }

    /** shell 写不了那几个属性，Shizuku 下不给按钮 */
    @Test
    fun `adb input prompt has no root button on shizuku`() = runTest(mainDispatcher) {
        val vm = adbInputVm(FakePermissionGateway(), slowRunner())
        advanceUntilIdle()
        val effects = mutableListOf<SessionEffect>()
        backgroundScope.launch { vm.effects.collect { effects += it } }

        vm.onIntent(SessionIntent.Start())
        advanceUntilIdle()
        assertFalse(effects.filterIsInstance<SessionEffect.ConfirmStart>().single().canEnableAdbInput)
    }

    /** 悬浮窗里弹不了框：提醒照跑，不问 */
    @Test
    fun `overlay start runs through display hazards without asking`() = runTest(mainDispatcher) {
        val hazards = DisplayHazards(smartResolution = true, eyeProtectionSource = "xiaomi:screen_paper_mode_enabled")
        val runner = StubRunnerPort(
            scope = backgroundScope,
            scenario = StubRunnerScenario(prepareDelayMillis = 60_000, taskDelayMillis = 60_000),
        )
        val (vm, _, _) = createVm(runner = runner, hazards = hazards)
        advanceUntilIdle()
        val effects = mutableListOf<SessionEffect>()
        backgroundScope.launch { vm.effects.collect { effects += it } }

        vm.onIntent(SessionIntent.Start(TaskSurface.Overlay))
        advanceUntilIdle()

        assertTrue(effects.none { it is SessionEffect.ConfirmStart })
        assertTrue(runner.state.value.phase.isBusy)
    }

    private val debugSettings get() = FakeAppSettingsGateway().apply { debugMode.value = true }

    private fun List<SessionEffect>.hasMessage(res: Int) =
        any { it is SessionEffect.ShowMessage && it.message.isResource(res) }

    @Test
    fun `manual screenshot saves the display frame without a run`() = runTest(mainDispatcher) {
        val service = FakePrivilegedService()
        val (vm, _, _) = createVm(servicePort = FakePrivilegedServicePort(service), settings = debugSettings)
        advanceUntilIdle()
        val effects = mutableListOf<SessionEffect>()
        backgroundScope.launch { vm.effects.collect { effects += it } }

        vm.onIntent(SessionIntent.CaptureVirtualDisplay)
        advanceUntilIdle()

        val saved = File(service.savedFramePaths.single())
        assertEquals(File(AppPaths.LOG_DIR, AppFiles.MANUAL_SCREENSHOT_DIR), saved.parentFile)
        assertTrue(effects.hasMessage(R.string.msg_screenshot_saved))
    }

    @Test
    fun `manual screenshot keeps only the newest frames on disk`() = runTest(mainDispatcher) {
        val dir = File(AppPaths.LOG_DIR, AppFiles.MANUAL_SCREENSHOT_DIR).apply { mkdirs() }
        val old = (0 until 25).map { i ->
            File(dir, "manual_$i.png").apply {
                writeText("x")
                setLastModified(1_000_000L + i * 1_000L)
            }
        }
        val (vm, _, _) = createVm(
            servicePort = FakePrivilegedServicePort(FakePrivilegedService()),
            settings = debugSettings,
        )
        advanceUntilIdle()

        vm.onIntent(SessionIntent.CaptureVirtualDisplay)
        advanceUntilIdle()

        val kept = dir.listFiles().orEmpty().map { it.name }.toSet()
        assertEquals(old.takeLast(20).map { it.name }.toSet(), kept)
    }

    @Test
    fun `manual screenshot failure reports it`() = runTest(mainDispatcher) {
        val service = FakePrivilegedService().apply { saveDisplayFrameResult = false }
        val (vm, _, _) = createVm(servicePort = FakePrivilegedServicePort(service), settings = debugSettings)
        advanceUntilIdle()
        val effects = mutableListOf<SessionEffect>()
        backgroundScope.launch { vm.effects.collect { effects += it } }

        vm.onIntent(SessionIntent.CaptureVirtualDisplay)
        advanceUntilIdle()

        assertTrue(effects.hasMessage(R.string.msg_screenshot_failed))
    }

    @Test
    fun `manual screenshot works with debug mode disabled`() = runTest(mainDispatcher) {
        val service = FakePrivilegedService()
        val (vm, _, _) = createVm(servicePort = FakePrivilegedServicePort(service))
        advanceUntilIdle()

        vm.onIntent(SessionIntent.CaptureVirtualDisplay)
        advanceUntilIdle()

        assertEquals(1, service.savedFramePaths.size)
    }

    @Test
    fun `manual screenshot rejects foreground mode before ipc`() = runTest(mainDispatcher) {
        val service = FakePrivilegedService()
        val settings = debugSettings.apply { runMode.value = RunMode.FOREGROUND }
        val (vm, _, _) = createVm(servicePort = FakePrivilegedServicePort(service), settings = settings)
        advanceUntilIdle()

        vm.onIntent(SessionIntent.CaptureVirtualDisplay)
        advanceUntilIdle()

        assertTrue(service.savedFramePaths.isEmpty())
    }

    @Test
    fun `start with no executable tasks emits message`() = runTest(mainDispatcher) {
        val store = readyStore(tasks = listOf(ConfiguredTask("启动游戏", enabled = false, instanceId = "t1")))
        val (vm, _, _) = createVm(store = store)
        advanceUntilIdle()

        val effects = mutableListOf<SessionEffect>()
        backgroundScope.launch { vm.effects.collect { effects += it } }

        vm.onIntent(SessionIntent.Start())
        advanceUntilIdle()

        assertTrue(
            effects.any {
                it is SessionEffect.ShowMessage &&
                    it.message.isResource(R.string.msg_no_executable_tasks)
            },
        )
        assertEquals(RunnerPhase.Idle, vm.uiState.value.runner.phase)
    }

    /**
     * 控制层的三道关：后端没连上 → 比例不对 → 都过了也只给「还没做好」
     *
     * 三条都断言**没发出** [SessionEffect.ShowOverlay]：面板真接通之前，
     * 任何一条漏到那儿都会挂出一个空壳窗口
     */
    // ── 首页「请求权限」：Shizuku 没装 / 没起时照样引导（上游 359f49f8）──────────

    /** 点过「跳过检查」后首页按钮不该白点：没起来就弹引导，不去请求 */
    @Test
    fun `requesting access while Shizuku is not running shows the guide even after skipping`() = runTest(mainDispatcher) {
        val permissions = FakePermissionGateway().apply {
            readiness.value = ShizukuReadiness(ShizukuReadinessStage.Ready)
            readinessIgnoringSkip.value = ShizukuReadiness(ShizukuReadinessStage.NotRunning)
        }
        val (vm, _, _) = createVm(permissions = permissions)
        advanceUntilIdle()

        vm.onIntent(SessionIntent.RequestRemoteAccess)
        advanceUntilIdle()

        assertEquals(ShizukuReadinessStage.NotRunning, vm.uiState.value.shizukuReadiness.stage)
        assertEquals(0, permissions.requestCount)

        // 关掉只是收起，跳过早就记过了，不再写一遍
        vm.onIntent(SessionIntent.SkipShizukuCheck)
        advanceUntilIdle()
        assertEquals(ShizukuReadinessStage.Ready, vm.uiState.value.shizukuReadiness.stage)
        assertEquals(0, permissions.skipCount)
    }

    @Test
    fun `requesting access when only authorization is missing asks directly`() = runTest(mainDispatcher) {
        val permissions = FakePermissionGateway().apply {
            readinessIgnoringSkip.value = ShizukuReadiness(ShizukuReadinessStage.NeedAuth)
        }
        val (vm, _, _) = createVm(permissions = permissions)
        advanceUntilIdle()

        vm.onIntent(SessionIntent.RequestRemoteAccess)
        advanceUntilIdle()

        assertEquals(1, permissions.requestCount)
        assertEquals(ShizukuReadinessStage.Ready, vm.uiState.value.shizukuReadiness.stage)
    }

    /** Root 各家管理器不同，引导不了 */
    @Test
    fun `requesting root access asks directly`() = runTest(mainDispatcher) {
        val permissions = FakePermissionGateway().apply {
            state.value = RemoteAccessState(configuredBackend = RemoteBackend.ROOT)
            readinessIgnoringSkip.value = ShizukuReadiness(ShizukuReadinessStage.NotInstalled)
        }
        val (vm, _, _) = createVm(permissions = permissions)
        advanceUntilIdle()

        vm.onIntent(SessionIntent.RequestRemoteAccess)
        advanceUntilIdle()

        assertEquals(1, permissions.requestCount)
    }

    @Test
    fun `overlay is blocked until the privileged service is connected`() = runTest(mainDispatcher) {
        val permissions = FakePermissionGateway()
        val (vm, _, _) = createVm(permissions = permissions)
        advanceUntilIdle()

        val effects = mutableListOf<SessionEffect>()
        backgroundScope.launch { vm.effects.collect { effects += it } }

        vm.onIntent(SessionIntent.ShowOverlay)
        advanceUntilIdle()

        assertTrue(
            effects.any {
                it is SessionEffect.ShowMessage &&
                    it.message.isResource(R.string.foreground_service_required)
            },
        )
        assertTrue(effects.none { it is SessionEffect.ShowOverlay })
    }

    @Test
    fun `overlay is blocked while the screen is not 16 to 9`() = runTest(mainDispatcher) {
        val permissions = FakePermissionGateway()
            .apply { serviceState.value = PrivilegedServiceState.Connected }
        val displaySize = FakeDisplaySizeGateway(aspectSupported = false)
        val (vm, _, _) = createVm(permissions = permissions, displaySize = displaySize)
        advanceUntilIdle()

        val effects = mutableListOf<SessionEffect>()
        backgroundScope.launch { vm.effects.collect { effects += it } }

        vm.onIntent(SessionIntent.ShowOverlay)
        advanceUntilIdle()

        assertTrue(
            effects.any {
                it is SessionEffect.ShowMessage &&
                    it.message.isResource(R.string.foreground_resolution_required)
            },
        )
        assertTrue(effects.none { it is SessionEffect.ShowOverlay })
    }

    @Test
    fun `overlay shows up when every check passes`() = runTest(mainDispatcher) {
        val permissions = FakePermissionGateway()
            .apply { serviceState.value = PrivilegedServiceState.Connected }
        val (vm, _, _) = createVm(permissions = permissions)
        advanceUntilIdle()

        val effects = mutableListOf<SessionEffect>()
        backgroundScope.launch { vm.effects.collect { effects += it } }

        vm.onIntent(SessionIntent.ShowOverlay)
        advanceUntilIdle()

        assertTrue(effects.any { it is SessionEffect.ShowOverlay })
    }

    @Test
    fun `resolution intents reach the display size gateway`() = runTest(mainDispatcher) {
        val displaySize = FakeDisplaySizeGateway()
        val (vm, _, _) = createVm(displaySize = displaySize)
        advanceUntilIdle()

        val effects = mutableListOf<SessionEffect>()
        backgroundScope.launch { vm.effects.collect { effects += it } }

        vm.onIntent(SessionIntent.ApplyForegroundResolution)
        vm.onIntent(SessionIntent.ResetForegroundResolution)
        advanceUntilIdle()

        assertEquals(1, displaySize.applyCount)
        assertEquals(1, displaySize.resetCount)
        assertTrue(
            effects.any {
                it is SessionEffect.ShowMessage &&
                    it.message.isResource(R.string.foreground_resolution_applied)
            },
        )
        assertTrue(
            effects.any {
                it is SessionEffect.ShowMessage &&
                    it.message.isResource(R.string.foreground_resolution_cleared)
            },
        )
    }

    /** 应用内前台 Start 拦在 VM；长延时 stub 保证漏拦会离开 Idle */
    @Test
    fun `start in foreground mode is blocked before reaching the launcher`() = runTest(mainDispatcher) {
        val settings = FakeAppSettingsGateway().apply { runMode.value = RunMode.FOREGROUND }
        val runner = StubRunnerPort(
            scope = backgroundScope,
            scenario = StubRunnerScenario(prepareDelayMillis = 60_000, taskDelayMillis = 60_000),
        )
        val (vm, _, _) = createVm(settings = settings, runner = runner)
        advanceUntilIdle()

        val effects = mutableListOf<SessionEffect>()
        backgroundScope.launch { vm.effects.collect { effects += it } }

        vm.onIntent(SessionIntent.Start())
        advanceUntilIdle()

        assertTrue(
            effects.any {
                it is SessionEffect.ShowMessage &&
                    it.message.isResource(R.string.runner_foreground_blocked)
            },
        )
        assertEquals(RunnerPhase.Idle, runner.state.value.phase)
    }

    @Test
    fun `overlay start in foreground is accepted`() = runTest(mainDispatcher) {
        val settings = FakeAppSettingsGateway().apply { runMode.value = RunMode.FOREGROUND }
        val runner = StubRunnerPort(
            scope = backgroundScope,
            scenario = StubRunnerScenario(prepareDelayMillis = 60_000, taskDelayMillis = 60_000),
        )
        val (vm, _, _) = createVm(settings = settings, runner = runner)
        advanceUntilIdle()

        val effects = mutableListOf<SessionEffect>()
        backgroundScope.launch { vm.effects.collect { effects += it } }

        vm.onIntent(SessionIntent.Start(TaskSurface.Overlay))
        advanceUntilIdle()

        assertTrue(runner.state.value.phase.isBusy)
        assertTrue(
            effects.none {
                it is SessionEffect.ShowMessage &&
                    it.message.isResource(R.string.runner_foreground_blocked)
            },
        )
    }

    /** 虚拟屏尺寸改由用户选之后，这条是它进 UiState 的唯一通路 */
    @Test
    fun `preview resolution follows the resolution preset`() = runTest(mainDispatcher) {
        val settings = FakeAppSettingsGateway()
        val (vm, _, _) = createVm(settings = settings)
        // stateIn(WhileSubscribed) 需要活跃收集器才会投影
        backgroundScope.launch { vm.uiState.collect {} }
        advanceUntilIdle()

        assertEquals(ResolutionPresets.builtIn[0].resolution, vm.uiState.value.previewResolution)

        settings.resolutionPreset.value = ResolutionPresets.builtIn[1]
        advanceUntilIdle()

        assertEquals(ResolutionPresets.builtIn[1].resolution, vm.uiState.value.previewResolution)
    }

    @Test
    fun `theme change is allowed while busy`() = runTest(mainDispatcher) {
        val runner = StubRunnerPort(
            scope = backgroundScope,
            scenario = StubRunnerScenario(prepareDelayMillis = 60_000, taskDelayMillis = 60_000),
        )
        val (vm, store, _) = createVm(runner = runner)
        advanceUntilIdle()
        vm.onIntent(SessionIntent.Start())
        advanceUntilIdle()
        assertTrue(runner.state.value.phase.isBusy)

        vm.onIntent(SessionIntent.SetThemeMode(ThemeMode.Dark))
        advanceUntilIdle()
        assertEquals(ThemeMode.Dark, store.current.themeMode)
    }

    @Test
    fun `set language delegates to locale controller when idle`() = runTest(mainDispatcher) {
        val (vm, _, _) = createVm()
        advanceUntilIdle()
        vm.onIntent(SessionIntent.SetLanguage("en"))
        advanceUntilIdle()
        verify { AppLocales.apply("en") }
    }

    @Test
    fun `reload project is blocked while busy`() = runTest(mainDispatcher) {
        val project = FakeProjectRepository(ProjectState.Ready(definition, emptyList()))
        val runner = StubRunnerPort(
            scope = backgroundScope,
            scenario = StubRunnerScenario(prepareDelayMillis = 60_000, taskDelayMillis = 60_000),
        )
        val (vm, _, _) = createVm(project = project, runner = runner)
        advanceUntilIdle()
        val before = project.reloadCount

        vm.onIntent(SessionIntent.Start())
        advanceUntilIdle()
        vm.onIntent(SessionIntent.ReloadProject)
        advanceUntilIdle()
        assertEquals(before, project.reloadCount)
    }

    /** 手动发起被受理就切到日志，从哪一侧点的就切哪一侧 */
    @Test
    fun `accepted manual start asks to show the run log`() = runTest(mainDispatcher) {
        val (vm, _, _) = createVm()
        advanceUntilIdle()
        val effects = mutableListOf<SessionEffect>()
        backgroundScope.launch { vm.effects.collect { effects += it } }

        vm.onIntent(SessionIntent.Start())
        advanceUntilIdle()

        assertTrue(SessionEffect.ShowRunLog(TaskSurface.InApp) in effects)
    }

    /** 关目标应用：空闲时先关屏再强停；运行中只发确认，点了头才动 */
    @Test
    fun `close target app stops the display before the app and asks first while running`() = runTest(mainDispatcher) {
        val calls = mutableListOf<String>()
        val service = object : FakePrivilegedService() {
            override fun stopTargetApp(): Boolean = true.also { calls += "stopTargetApp" }
            override fun stopVirtualDisplay() {
                calls += "stopVirtualDisplay"
            }
        }
        val runner = StubRunnerPort(
            scope = backgroundScope,
            scenario = StubRunnerScenario(prepareDelayMillis = 60_000, taskDelayMillis = 60_000),
        )
        val (vm, _, _) = createVm(servicePort = FakePrivilegedServicePort(service), runner = runner)
        advanceUntilIdle()
        val effects = mutableListOf<SessionEffect>()
        backgroundScope.launch { vm.effects.collect { effects += it } }

        vm.onIntent(SessionIntent.CloseTargetApp)
        advanceUntilIdle()
        assertEquals(listOf("stopVirtualDisplay", "stopTargetApp"), calls)

        calls.clear()
        vm.onIntent(SessionIntent.Start())
        advanceUntilIdle()
        vm.onIntent(SessionIntent.CloseTargetApp)
        advanceUntilIdle()
        assertTrue(calls.isEmpty())
        assertTrue(SessionEffect.ConfirmCloseTargetApp in effects)

        vm.onIntent(SessionIntent.CloseTargetAppConfirmed)
        advanceUntilIdle()
        assertEquals(listOf("stopVirtualDisplay", "stopTargetApp"), calls)
    }

    /** 运行中系统语言被改：不弹锁定提示、当场不重载，这一轮结束再按新语言重载 */
    @Test
    fun `locale change while busy reloads once the run ends`() = runTest(mainDispatcher) {
        val project = FakeProjectRepository(ProjectState.Ready(definition, emptyList()))
        val runner = StubRunnerPort(
            scope = backgroundScope,
            scenario = StubRunnerScenario(prepareDelayMillis = 60_000, taskDelayMillis = 60_000),
        )
        val (vm, _, _) = createVm(project = project, runner = runner)
        advanceUntilIdle()
        val effects = mutableListOf<SessionEffect>()
        backgroundScope.launch { vm.effects.collect { effects += it } }
        val before = project.reloadCount

        vm.onIntent(SessionIntent.Start())
        advanceUntilIdle()
        vm.onIntent(SessionIntent.LocaleChanged)
        advanceUntilIdle()
        assertEquals(before, project.reloadCount)
        assertTrue(effects.none { it is SessionEffect.ShowMessage && it.message.isResource(R.string.msg_locked_while_running) })

        // 桩跑在 backgroundScope 里，advanceUntilIdle 不等它，推虚拟时间让它走完准备段、看到停止
        vm.onIntent(SessionIntent.Stop)
        advanceTimeBy(130_000)
        advanceUntilIdle()
        assertFalse(runner.state.value.phase.isBusy)
        assertEquals(before + 1, project.reloadCount)
    }

    @Test
    fun `canStart false without active configuration`() = runTest(mainDispatcher) {
        val store = InMemoryUserConfigurationStore(
            UserConfiguration(initialized = true, activeResourceName = "官服"),
        )
        val (vm, _, _) = createVm(store = store)
        // stateIn(WhileSubscribed) 需要活跃收集器才会投影
        backgroundScope.launch { vm.uiState.collect {} }
        advanceUntilIdle()
        assertFalse(vm.uiState.value.canStart)
        assertTrue(vm.uiState.value.activeConfiguration == null)
    }

    @Test
    fun `CreateFromTemplate rejects preset incompatible with current controller and allows after switching`() =
        runTest(mainDispatcher) {
            val multiControllerDef = definition.copy(
                controllers = listOf(
                    ControllerDefinition(name = "ADB", type = "Adb", label = "本地"),
                    ControllerDefinition(name = "CloudADB", type = "Adb", label = "云游戏"),
                ),
                templates = listOf(
                    com.aliothmoon.maafw.domain.ConfigurationTemplate(
                        name = "CloudPreset",
                        label = "云端预设",
                        description = null,
                        tasks = listOf(com.aliothmoon.maafw.domain.TemplateTask("启动游戏", true, emptyMap())),
                        controllers = listOf("CloudADB"),
                    ),
                    com.aliothmoon.maafw.domain.ConfigurationTemplate(
                        name = "PcPreset",
                        label = "桌面预设",
                        description = null,
                        tasks = emptyList(),
                        controllers = listOf("Win32"),
                    ),
                ),
            )
            val store = InMemoryUserConfigurationStore(
                UserConfiguration(initialized = true, activeResourceName = "官服"),
            )
            val project = FakeProjectRepository(ProjectState.Ready(multiControllerDef, emptyList()))
            val (vm, _, _) = createVm(store = store, project = project)
            backgroundScope.launch { vm.uiState.collect {} }
            advanceUntilIdle()

            // Win32 预设被隐藏；CloudADB 预设当前不可用且阻止创建
            assertEquals(listOf("CloudPreset"), vm.uiState.value.templates.map { it.template.name })
            assertFalse(vm.uiState.value.templates.single().applicable)
            vm.onIntent(SessionIntent.CreateFromTemplate("CloudPreset"))
            advanceUntilIdle()
            assertTrue(store.current.configurations.isEmpty())

            // 切到 CloudADB 后可用并可创建
            vm.onIntent(SessionIntent.SelectController("CloudADB"))
            advanceUntilIdle()
            assertTrue(vm.uiState.value.templates.single().applicable)
            vm.onIntent(SessionIntent.CreateFromTemplate("CloudPreset"))
            advanceUntilIdle()
            assertEquals(listOf("云端预设"), store.current.configurations.map { it.name })
        }

    companion object {
        @JvmStatic
        @BeforeClass
        fun mockObjects() = mockkObject(MaaDispatchers, AppPaths, AppLocales)

        @JvmStatic
        @AfterClass
        fun unmockObjects() = unmockkObject(MaaDispatchers, AppPaths, AppLocales)
    }
}
