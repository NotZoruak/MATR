package com.aliothmoon.maafw.session

import android.view.Surface
import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.domain.Diagnostic
import com.aliothmoon.maafw.domain.OptionEditorState
import com.aliothmoon.maafw.domain.OptionSectionState
import com.aliothmoon.maafw.domain.OptionValue
import com.aliothmoon.maafw.domain.ResolvedConfigurationTemplate
import com.aliothmoon.maafw.domain.ResolvedEnvironment
import com.aliothmoon.maafw.domain.ResolvedRunConfiguration
import com.aliothmoon.maafw.domain.RemoteBackend
import com.aliothmoon.maafw.domain.OverlayControlMode
import com.aliothmoon.maafw.domain.ProjectMetadata
import com.aliothmoon.maafw.domain.RunConfigurationId
import com.aliothmoon.maafw.domain.RunMode
import com.aliothmoon.maafw.domain.ShutdownOnTaskEnd
import com.aliothmoon.maafw.privileged.WatchdogState
import com.aliothmoon.maafw.domain.TaskCatalogGroup
import com.aliothmoon.maafw.domain.ThemeMode
import com.aliothmoon.maafw.theme.ThemeStyle
import com.aliothmoon.maafw.i18n.UiText
import com.aliothmoon.maafw.i18n.uiTextOf
import com.aliothmoon.maafw.privileged.PrivilegedServiceState
import com.aliothmoon.maafw.privileged.RemoteAccessState
import com.aliothmoon.maafw.privileged.ShizukuReadiness
import com.aliothmoon.maafw.privileged.SystemPermission
import com.aliothmoon.maafw.privileged.SystemPermissionState
import com.aliothmoon.maafw.project.PiInstallState
import com.aliothmoon.maafw.project.ProjectState
import com.aliothmoon.maafw.runner.ConfirmToken
import com.aliothmoon.maafw.runner.DisplayResolution
import com.aliothmoon.maafw.runner.ResolutionPreset
import com.aliothmoon.maafw.runner.ResolutionPresets
import com.aliothmoon.maafw.runner.RunDurationLimit
import com.aliothmoon.maafw.runner.RunnerPhase
import com.aliothmoon.maafw.runner.RunnerState
import com.aliothmoon.maafw.runner.TaskRange
import com.aliothmoon.maafw.runner.isBusy

/** 跨页工作会话聚合态；Activity 作用域单实例，UI 只读 */
data class SessionUiState(
    val projectState: ProjectState = ProjectState.Loading,
    /** PI 解包，排在 projectState 之前：解包不完成就没有 PI 可加载 */
    val piInstallState: PiInstallState = PiInstallState.NotChecked,
    val configurationList: List<ResolvedRunConfiguration> = emptyList(),
    val activeConfiguration: ResolvedRunConfiguration? = null,
    val taskCatalog: List<TaskCatalogGroup> = emptyList(),
    /** 空 = PI 没声明 global_option，设置页据此决定要不要出这张卡 */
    val globalOptions: List<OptionEditorState> = emptyList(),
    /** PI `setting[]` 分区；与 [globalOptions] 是同一批选项，没被任何分区收录的留给「任务设置」卡 */
    val settingSections: List<OptionSectionState> = emptyList(),
    /** 空 = 当前 resource 没有 option[]，设置页不出「资源设置」 */
    val resourceOptions: List<OptionEditorState> = emptyList(),
    /** 空 = 当前 controller 没有 option[]，设置页不出「控制器设置」 */
    val controllerOptions: List<OptionEditorState> = emptyList(),
    /** Android 上支持的 PI preset 投影（含当前 controller 适用性）；非 Adb 专属预设已过滤 */
    val templates: List<ResolvedConfigurationTemplate> = emptyList(),
    val projectMetadata: ProjectMetadata = ProjectMetadata(),
    /** PI 声明了 telemetry；没声明时设置页不出这一行 */
    val telemetryDeclared: Boolean = false,
    val telemetryEnabled: Boolean = true,
    /** 非空 = 这份 welcome 还没给用户看过 */
    val welcomePrompt: List<String> = emptyList(),
    val environment: ResolvedEnvironment? = null,
    val sessionDiagnostics: List<Diagnostic> = emptyList(),
    val runner: RunnerState = RunnerState(),
    val themeMode: ThemeMode = ThemeMode.System,
    val themeStyle: ThemeStyle = ThemeStyle.DEFAULT,
    val debugMode: Boolean = false,
    /** 节点出错时存现场图；默认开，对应 MaaGlobalOption_SaveOnError */
    val saveOnError: Boolean = true,
    val runMode: RunMode = RunMode.BACKGROUND,
    val overlayControlMode: OverlayControlMode = OverlayControlMode.FLOAT_BALL,
    val screenSaverEnabled: Boolean = false,
    /** 全局的跑完关目标应用；与 ScheduleStrategy 上的同名选项并存，本项优先 */
    val closeAppAfterTask: Boolean = false,
    /** 实验室开关启用时在后台快捷面板展示「任务结束后关机」档位 */
    val shutdownLabEnabled: Boolean = false,
    val shutdownOnTaskEnd: ShutdownOnTaskEnd = ShutdownOnTaskEnd.OFF,
    val touchPreviewEnabled: Boolean = true,
    /** 全局单轮运行时长上限默认值，供编辑配置页首次开启单独限时时起步 */
    val globalRunDurationLimitMinutes: Int = RunDurationLimit.DEFAULT_MINUTES,
    val resolutionPreset: ResolutionPreset = ResolutionPresets.default,
    /**
     * 预览画面的尺寸：后台模式是虚拟屏尺寸（PI controller 的 display_* 推导），
     * 前台模式即设备屏幕尺寸。项目未就绪时为 null
     */
    val previewResolution: DisplayResolution? = null,
    /** 目标 app 在虚拟屏上的看门狗状态；预览小窗右上角徽标用它（AppWatchdog） */
    val watchdogState: WatchdogState = WatchdogState.IDLE,
    val remoteAccess: RemoteAccessState = RemoteAccessState(),
    /** 授权请求进行中；只压按钮，不进 configurationLocked */
    val remoteAccessGranting: Boolean = false,
    val shizukuReadiness: ShizukuReadiness = ShizukuReadiness(),
    val privilegedService: PrivilegedServiceState = PrivilegedServiceState.Disconnected,
    val systemPermissions: SystemPermissionState = SystemPermissionState(),
) {
    val remoteAccessGranted: Boolean
        get() = remoteAccess.isGranted(remoteAccess.configuredBackend)

    val privilegedServiceConnected: Boolean
        get() = privilegedService == PrivilegedServiceState.Connected

    /**
     * 首页那一行服务状态：连接态、项目加载、运行态三路归约成一句
     *
     * 判定顺序即优先级，不可换：连不上特权进程时，项目加载与运行态的信息都没有意义
     */
    val serviceStatus: ServiceStatus
        get() = when {
            privilegedService == PrivilegedServiceState.Connecting ->
                ServiceStatus(uiTextOf(R.string.home_status_connecting), StatusTone.Warning, busy = true)

            // 崩过一次和从没连过要分开报：前者用户得知道「刚才断了」，后者只是还没开始
            privilegedService == PrivilegedServiceState.Died ->
                ServiceStatus(uiTextOf(R.string.home_status_died), StatusTone.Error)

            privilegedService == PrivilegedServiceState.Error ->
                ServiceStatus(uiTextOf(R.string.home_status_error), StatusTone.Error)

            privilegedService == PrivilegedServiceState.Disconnected ->
                ServiceStatus(uiTextOf(R.string.home_status_disconnected), StatusTone.Neutral)

            projectState is ProjectState.Loading ->
                ServiceStatus(uiTextOf(R.string.home_status_project_loading), StatusTone.Warning, busy = true)

            projectState is ProjectState.Error ->
                ServiceStatus(uiTextOf(R.string.home_status_project_failed), StatusTone.Error)

            runner.phase is RunnerPhase.Unavailable ->
                ServiceStatus(uiTextOf(R.string.home_status_runner_unavailable), StatusTone.Error)

            runner.phase == RunnerPhase.Preparing ->
                ServiceStatus(uiTextOf(R.string.home_status_preparing), StatusTone.Warning, busy = true)

            runner.phase == RunnerPhase.Running ->
                ServiceStatus(uiTextOf(R.string.home_status_running), StatusTone.Primary, busy = true)

            runner.phase == RunnerPhase.Stopping ->
                ServiceStatus(uiTextOf(R.string.home_status_stopping), StatusTone.Warning, busy = true)

            else -> ServiceStatus(uiTextOf(R.string.home_status_ready), StatusTone.Primary)
        }

    /** 唯一锁定规则：RunnerPhase.isBusy */
    val configurationLocked: Boolean
        get() = runner.phase.isBusy

    /** 项目加载诊断 + 会话解析诊断合流 */
    val visibleDiagnostics: List<Diagnostic>
        get() = (projectState as? ProjectState.Ready)?.diagnostics.orEmpty() + sessionDiagnostics

    val canStart: Boolean
        get() = runner.phase == RunnerPhase.Idle && activeConfiguration != null
}

/**
 * 状态的语气，不是颜色
 *
 * UiState 里放具体 Color 会把 colorScheme 绑死在 ViewModel 上，深色主题下就换不掉了；
 * 映射到实际颜色是 UI 层的事
 */
enum class StatusTone { Neutral, Primary, Warning, Error }

/** [SessionUiState.serviceStatus] 的三件套：说什么、什么语气、要不要转圈 */
data class ServiceStatus(
    val text: UiText,
    val tone: StatusTone,
    val busy: Boolean = false,
)

enum class PreviewTouchAction { Down, Move, Up }

/** 手动开始的入口；定时触发不经 Intent，不在这里 */
enum class TaskSurface { InApp, Overlay }

sealed interface SessionIntent {
    data class CreateConfiguration(val name: String) : SessionIntent

    /**
     * configurationName 空白/null 沿用模板名
     * taskNames null = 模板全部任务，非 null 按模板声明序过滤
     */
    data class CreateFromTemplate(
        val templateName: String,
        val configurationName: String? = null,
        val taskNames: List<String>? = null,
    ) : SessionIntent
    data class SelectConfiguration(val id: RunConfigurationId) : SessionIntent
    data class DuplicateConfiguration(val id: RunConfigurationId, val name: String) : SessionIntent
    data class RenameConfiguration(val id: RunConfigurationId, val name: String) : SessionIntent
    /** 编辑配置名称与单配置运行时长上限（null 表示跟随全局） */
    data class UpdateConfiguration(
        val id: RunConfigurationId,
        val name: String,
        val runDurationLimitMinutes: Int?,
    ) : SessionIntent
    data class DeleteConfiguration(val id: RunConfigurationId) : SessionIntent

    /** 每个名称追加独立 ConfiguredTask 实例（可重复 taskName） */
    data class ConfirmAddTasks(
        val configurationId: RunConfigurationId,
        val orderedTaskNames: List<String>,
    ) : SessionIntent

    data class RemoveTask(
        val configurationId: RunConfigurationId,
        val taskInstanceId: String,
    ) : SessionIntent

    /** 克隆任务（新 instanceId，继承 taskName/启用/选项）；customLabel 由调用方算好「展示名 (副本)」传入 */
    data class DuplicateTask(
        val configurationId: RunConfigurationId,
        val taskInstanceId: String,
        val customLabel: String,
    ) : SessionIntent

    /** 改显示别名；null/空白 = 清除别名回退定义 label（规范 taskName 不动，pipeline 不受影响） */
    data class RenameTask(
        val configurationId: RunConfigurationId,
        val taskInstanceId: String,
        val customLabel: String?,
    ) : SessionIntent

    data class ToggleTask(
        val configurationId: RunConfigurationId,
        val taskInstanceId: String,
        val enabled: Boolean,
    ) : SessionIntent

    /** targetIndex：移除原位置后的插入下标 */
    data class MoveTask(
        val configurationId: RunConfigurationId,
        val taskInstanceId: String,
        val targetIndex: Int,
    ) : SessionIntent

    data class SetTaskOption(
        val configurationId: RunConfigurationId,
        val taskInstanceId: String,
        val optionName: String,
        val value: OptionValue,
    ) : SessionIntent

    /** 不属于任何运行配置：改一次对所有配置的所有任务生效 */
    data class SetGlobalOption(val optionName: String, val value: OptionValue) : SessionIntent

    /** 按 resource name 分桶；UI 只改当前选中那份 */
    data class SetResourceOption(
        val resourceName: String,
        val optionName: String,
        val value: OptionValue,
    ) : SessionIntent

    /** 同上，按 controller name 分桶 */
    data class SetControllerOption(
        val controllerName: String,
        val optionName: String,
        val value: OptionValue,
    ) : SessionIntent

    data class SelectResource(val resourceName: String) : SessionIntent
    data class SelectController(val controllerName: String) : SessionIntent
    data class SetThemeMode(val mode: ThemeMode) : SessionIntent
    data class SetThemeStyle(val style: ThemeStyle) : SessionIntent

    /**
     * null = 跟随系统；事实来源 AppLocales
     * 落地：Activity 重建 → AppRoot 检测 locale → [LocaleChanged]
     */
    data class SetLanguage(val localeTag: String?) : SessionIntent
    data class SetDebugMode(val enabled: Boolean) : SessionIntent

    data class SetSaveOnError(val enabled: Boolean) : SessionIntent

    /** 主屏 / 后台虚拟屏；运行中不允许改，下一轮才生效 */
    data class SetRunMode(val mode: RunMode) : SessionIntent

    data class SetOverlayControlMode(val mode: OverlayControlMode) : SessionIntent

    /** 仅后台模式：运行期是否自动盖屏保 */
    data class SetScreenSaverEnabled(val enabled: Boolean) : SessionIntent

    /** 全局的跑完关目标应用；开着时压过每条定时规则自己的同名选项 */
    data class SetCloseAppAfterTask(val enabled: Boolean) : SessionIntent

    /** 后台快捷选项「任务结束后关机」：从不 / 仅本次 / 每次 */
    data class SetShutdownOnTaskEnd(val mode: ShutdownOnTaskEnd) : SessionIntent

    /** 预览上是否画注入的触点 */
    data class SetTouchPreviewEnabled(val enabled: Boolean) : SessionIntent

    data class SetTelemetryEnabled(val enabled: Boolean) : SessionIntent

    /** 关掉目标应用：先停虚拟屏再强停它；运行中先要用户点头（[SessionEffect.ConfirmCloseTargetApp]） */
    data object CloseTargetApp : SessionIntent

    /** 运行中点过头的那次，不再问 */
    data object CloseTargetAppConfirmed : SessionIntent



    /** 虚拟屏分辨率偏好：720P / 1080P */
    data class SetResolutionPreset(val preset: ResolutionPreset) : SessionIntent

    /**
     * 开启前台模式的控制层
     *
     * 先过一道校验（特权后端 + 主屏比例），过了发 [SessionEffect.ShowOverlay]
     */
    data object ShowOverlay : SessionIntent

    /** 把主屏改成能放下的最大 16:9；前台模式的前置条件 */
    data object ApplyForegroundResolution : SessionIntent

    /** 撤回出厂分辨率 */
    data object ResetForegroundResolution : SessionIntent

    /** 不等运行开始，立刻盖上屏保；同样要 Application 上下文 */
    data object ShowScreenSaver : SessionIntent

    /** 存一张虚拟屏当前画面到 log/manual/，随日志导出带走 */
    data object CaptureVirtualDisplay : SessionIntent

    data object ReloadProject : SessionIntent

    /**
     * Activity 重建后发现语言变了，要按新语言重载 PI；与手点的 [ReloadProject] 分开
     *
     * 运行中系统语言被改、或 13+ 在系统设置改应用语言也会到这：那时只记一笔、不弹锁定提示，一轮结束再重载
     */
    data object LocaleChanged : SessionIntent

    data object DismissWelcome : SessionIntent

    /** 无条件重解 PI 再重载；失败弹窗的重试与设置页的手动重来是同一个动作 */
    data object ReinstallPi : SessionIntent

    /**
     * 发起一轮执行
     *
     * [surface] 区分入口：应用内前台仍拦，悬浮窗放行。定时不走这条 Intent。
     * [acknowledged] 是用户在 [SessionEffect.ConfirmStart] 上点过头的项，原样带回来重发。
     * [range] 是「从此处运行」「仅运行此任务」要跑的那一段，只影响这一轮
     */
    data class Start(
        val surface: TaskSurface = TaskSurface.InApp,
        val acknowledged: Set<ConfirmToken> = emptySet(),
        val range: TaskRange? = null,
    ) : SessionIntent

    /** 用户在 [SessionEffect.ConfirmStart] 上点了「用 Root 开启」：开成功就接着启动，两个参数同 [Start] */
    data class EnableAdbInputAndStart(
        val acknowledged: Set<ConfirmToken>,
        val range: TaskRange? = null,
    ) : SessionIntent
    data object Stop : SessionIntent

    /**
     * 预览 Surface 的生死；Surface 归 UI 所有，VM 只转发句柄
     * 尺寸对不上虚拟屏时不要发：特权进程按 Surface 尺寸贴图，对不上就是拉伸的画面
     */
    data class AttachPreviewSurface(val surface: Surface) : SessionIntent
    data object DetachPreviewSurface : SessionIntent

    data class SetPreviewHeld(val held: Boolean) : SessionIntent
    data class SetPreviewPipMode(val inPip: Boolean) : SessionIntent

    /**
     * 用户在全屏预览上的手动操作；坐标由 UI 换算到虚拟屏坐标系后传入
     * 高频（一次滑动几十条），走 oneway，不产生 Effect 也不改 UiState
     */
    data class PreviewTouch(
        val x: Int,
        val y: Int,
        val action: PreviewTouchAction,
        val contact: Int,
    ) : SessionIntent

    /** 进入全屏或预览态变化时刷新虚拟屏独立焦点能力 */
    data object RefreshPreviewInputCapability : SessionIntent

    /** 打开全屏输入栏时补注册无障碍文本输入槽，覆盖无执行中任务的空闲预览 */
    data object PreparePreviewTextInput : SessionIntent

    /** 全屏预览手动发送文本；失败文案经 ShowMessage 吐司呈现，[onResult] 通知输入框决定是否保留草稿 */
    data class PreviewInjectText(
        val text: String,
        val onResult: (Boolean) -> Unit = {},
    ) : SessionIntent

    /** 全屏预览手动发送功能键（退格 / 回车 / 返回等） */
    data class PreviewSendKey(val keyCode: Int) : SessionIntent

    /** 向当前后端发起授权；不走 guarded，运行中也允许（授权不改配置） */
    data object RequestRemoteAccess : SessionIntent

    /**
     * 手动开关特权进程；连着就断，没连就连（缺授权时顺带发起授权）
     * 同样不走 guarded——特权进程崩在运行途中时，这恰恰是唯一的自救入口
     */
    data object TogglePrivilegedService : SessionIntent

    /** 引导弹窗上的「跳过检查」；只压引导，不影响授权判定 */
    data object SkipShizukuCheck : SessionIntent

    /** 两者都要 Context 拉起外部 Activity，VM 转成 Effect 交给 UI */
    data object InstallShizuku : SessionIntent
    data object OpenShizuku : SessionIntent

    /** 系统权限页要 Activity 做宿主，同样转成 Effect */
    data class RequestSystemPermission(val permission: SystemPermission) : SessionIntent

    /** 从系统权限页回来后重读；这两项没有变更回调 */
    data object RefreshPermissions : SessionIntent

    data object ClearRunLog : SessionIntent
}

/** 一次性 Effect，不进 UiState */
sealed interface SessionEffect {
    data class ShowMessage(val message: UiText) : SessionEffect
    data class ShowDiagnostics(val diagnostics: List<Diagnostic>) : SessionEffect

    /**
     * 开跑前要用户点头；同意就带着 [acknowledged] 重发 [SessionIntent.Start]
     *
     * [acknowledged] 已含本次这项：几项都要问时逐个弹，前面点过的跟着累积，VM 不必记
     */
    data class ConfirmStart(
        val prompt: UiText,
        val acknowledged: Set<ConfirmToken>,
        /** 点头后原样带回 [SessionIntent.Start]，否则只跑一段的那一轮重发成整份 */
        val range: TaskRange? = null,
        /** 这一项能当场用 Root 打开，弹窗多给一个 [SessionIntent.EnableAdbInputAndStart] 按钮 */
        val canEnableAdbInput: Boolean = false,
    ) : SessionEffect

    /** 手动发起被受理：从 [surface] 那一侧切到日志，人就在跟前；定时触发不切 */
    data class ShowRunLog(val surface: TaskSurface) : SessionEffect

    /** 运行中点了「关闭目标应用」：拆屏会让正在跑的这一轮中断，同意就发 [SessionIntent.CloseTargetAppConfirmed] */
    data object ConfirmCloseTargetApp : SessionEffect

    /** 拉起外部 Activity 需要 Context，由 Route 层执行 */
    data object InstallShizuku : SessionEffect
    data object OpenShizuku : SessionEffect
    data class RequestSystemPermission(val permission: SystemPermission) : SessionEffect

    /**
     * 控制层的落点：挂前台操作面板（悬浮球/音量键由 overlayControlMode 决定），
     * 由 Route 层调 `OverlayController.show`
     */
    data object ShowOverlay : SessionEffect
    data object ShowScreenSaver : SessionEffect

    /** 调试模式已启用并落盘，重启 App 让日志管线以新状态起来（对齐 MaaMeow） */
    data object RestartApp : SessionEffect
}
