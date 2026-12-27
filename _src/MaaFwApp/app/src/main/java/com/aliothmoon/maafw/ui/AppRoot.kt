package com.aliothmoon.maafw.ui

import android.content.Intent
import android.net.Uri
import androidx.lifecycle.compose.LifecycleStartEffect
import com.aliothmoon.maafw.ui.tasks.FloatingDock
import timber.log.Timber
import com.aliothmoon.maafw.settings.search.SettingLocation
import com.aliothmoon.maafw.settings.search.SettingSearchNavigator
import android.app.Activity
import android.content.Context
import android.content.ContextWrapper
import android.widget.Toast
import androidx.annotation.StringRes
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.slideInHorizontally
import androidx.compose.animation.slideOutHorizontally
import androidx.compose.foundation.LocalIndication
import androidx.compose.foundation.background
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.consumeWindowInsets
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.pager.HorizontalPager
import androidx.compose.foundation.pager.rememberPagerState
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Checklist
import androidx.compose.material.icons.filled.Home
import androidx.compose.material.icons.filled.Inventory2
import androidx.compose.material.icons.filled.Schedule
import androidx.compose.material.icons.filled.Settings
import androidx.compose.material.icons.outlined.Checklist
import androidx.compose.material.icons.outlined.ErrorOutline
import androidx.compose.material.icons.outlined.Home
import androidx.compose.material.icons.outlined.Inventory2
import androidx.compose.material.icons.outlined.Schedule
import androidx.compose.material.icons.outlined.Settings
import androidx.compose.material.icons.outlined.WarningAmber
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.layout
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.unit.Constraints
import androidx.compose.ui.unit.dp
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleEventObserver
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.navigation.NamedNavArgument
import androidx.navigation.NavBackStackEntry
import androidx.navigation.NavGraphBuilder
import androidx.navigation.NavType
import androidx.navigation.compose.NavHost
import androidx.navigation.compose.composable
import androidx.navigation.compose.currentBackStackEntryAsState
import androidx.navigation.compose.rememberNavController
import androidx.navigation.navArgument
import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.domain.Diagnostic
import com.aliothmoon.maafw.domain.RemoteBackend
import com.aliothmoon.maafw.domain.ThemeMode
import com.aliothmoon.maafw.i18n.asString
import com.aliothmoon.maafw.i18n.resolve
import com.aliothmoon.maafw.overlay.OverlayController
import com.aliothmoon.maafw.overlay.screensaver.ScreenSaverOverlayManager
import com.aliothmoon.maafw.privileged.ShizukuInstallHelper
import com.aliothmoon.maafw.MaaDispatchers
import com.aliothmoon.maafw.privileged.SystemPermission
import com.aliothmoon.maafw.schedule.AutoStartHelper
import com.aliothmoon.maafw.privileged.SystemPermissionRequester
import com.aliothmoon.maafw.schedule.ExactAlarmSettings
import com.aliothmoon.maafw.schedule.ScheduleEffect
import com.aliothmoon.maafw.schedule.ScheduleFixAction
import com.aliothmoon.maafw.schedule.ScheduleHealthIssue
import com.aliothmoon.maafw.schedule.ScheduleIntent
import com.aliothmoon.maafw.schedule.ScheduleViewModel
import com.aliothmoon.maafw.session.SessionEffect
import com.aliothmoon.maafw.session.SessionIntent
import com.aliothmoon.maafw.session.SessionViewModel
import com.aliothmoon.maafw.session.TaskSurface
import com.aliothmoon.maafw.settings.SettingsIntent
import com.aliothmoon.maafw.settings.SettingsEffect
import com.aliothmoon.maafw.settings.SettingsViewModel
import com.aliothmoon.maafw.theme.MaaDesignTokens
import com.aliothmoon.maafw.theme.MaaFwTheme
import com.aliothmoon.maafw.theme.WallpaperBackdrop
import com.aliothmoon.maafw.theme.WallpaperHost
import com.aliothmoon.maafw.wallpaper.WallpaperStore
import com.aliothmoon.maafw.ui.wallpaper.WallpaperScreen
import com.aliothmoon.maafw.ui.components.MaaDiagnosticList
import com.aliothmoon.maafw.ui.components.MaaMarkdownSheet
import com.aliothmoon.maafw.ui.components.MaaPromptDialog
import com.aliothmoon.maafw.ui.components.PiInstallDialog
import com.aliothmoon.maafw.ui.components.ShizukuReadinessDialog
import com.aliothmoon.maafw.ui.components.UpdatePromptDialog
import com.aliothmoon.maafw.ui.components.WebViewActionDialog
import com.aliothmoon.maafw.ui.components.clearFocusOnBlankTap
import com.aliothmoon.maafw.ui.home.HomeScreen
import com.aliothmoon.maafw.ui.honmaru.HonmaruScreen
import com.aliothmoon.maafw.ui.logs.AppLogDetailScreen
import com.aliothmoon.maafw.ui.logs.AppLogScreen
import com.aliothmoon.maafw.ui.logs.LogExportController
import com.aliothmoon.maafw.ui.logs.RunLogArchiveScreen
import com.aliothmoon.maafw.ui.logs.RunLogDetailScreen
import com.aliothmoon.maafw.ui.navigation.Routes
import com.aliothmoon.maafw.ui.pip.LocalIsInPip
import com.aliothmoon.maafw.ui.notification.LiveStyleScreen
import com.aliothmoon.maafw.ui.notification.NotificationSettingsScreen
import com.aliothmoon.maafw.ui.schedule.ScheduleEditScreen
import com.aliothmoon.maafw.ui.schedule.ScheduleScreen
import com.aliothmoon.maafw.ui.schedule.ScheduleTriggerLogScreen
import com.aliothmoon.maafw.ui.schedule.ScheduleWakeUnlockScreen
import com.aliothmoon.maafw.ui.schedule.ScheduleAppBlacklistScreen
import com.aliothmoon.maafw.ui.settings.ConfigBackupAction
import com.aliothmoon.maafw.ui.settings.ConfigBackupController
import com.aliothmoon.maafw.ui.settings.LabSettingsScreen
import com.aliothmoon.maafw.ui.settings.SettingsScreen
import com.aliothmoon.maafw.ui.tasks.FullscreenPreview
import com.aliothmoon.maafw.ui.tasks.TasksScreen
import com.aliothmoon.maafw.ui.tasks.rememberMovablePreview
import com.aliothmoon.maafw.util.Misc
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.koin.androidx.compose.koinViewModel
import org.koin.compose.koinInject

/** Compose 的 LocalContext 在对话框等场景下会是 ContextWrapper，逐层剥到 Activity */
private tailrec fun Context.findActivity(): Activity? = when (this) {
    is Activity -> this
    is ContextWrapper -> baseContext.findActivity()
    else -> null
}

private enum class TopDestination(
    @param:StringRes val labelRes: Int,
    val outlinedIcon: ImageVector,
    val filledIcon: ImageVector,
) {
    Home(R.string.nav_home, Icons.Outlined.Home, Icons.Filled.Home),
    Tasks(R.string.nav_tasks, Icons.Outlined.Checklist, Icons.Filled.Checklist),
    Honmaru(R.string.nav_honmaru, Icons.Outlined.Inventory2, Icons.Filled.Inventory2),
    Schedule(R.string.nav_schedule, Icons.Outlined.Schedule, Icons.Filled.Schedule),
    Settings(R.string.nav_settings, Icons.Outlined.Settings, Icons.Filled.Settings),
}

/** 二级页面：有自定义背景时自带一层同样的背景，随转场一起滑，盖住下面的主 tab */
private fun NavGraphBuilder.subPage(
    route: String,
    arguments: List<NamedNavArgument> = emptyList(),
    content: @Composable (NavBackStackEntry) -> Unit,
) = composable(route = route, arguments = arguments) { entry -> WallpaperBackdrop { content(entry) } }

/** M3 NavigationBar 固定 80dp 且 padding 不可调，底栏自建成这个高度 */
private val BottomBarHeight = 56.dp

/**
 * 二级页面盖在主 tab 之上时这层的输入处理
 *
 * 主 tab 那层还活着只是被盖住，不截断命中测试就能隔着二级页横滑切页、点到底栏；
 * 截断之后根部那层空白失焦也够不着了，两者必须成对出现
 *
 * 截断靠的是这里有个指针节点、占住命中测试（重叠的兄弟节点里只有最上面命中的那个收事件），
 * 不能靠消费：拖动在越过 touch slop 之前每个事件都会在 Final pass 回看父节点消费了没有，
 * 消费了就当父节点接手、整次放弃。之前这里在 Main pass 全量消费，起手慢、首个事件没过 slop
 * 的拖动一律被掐掉，二级页的列表看着像偶发拖不动
 */
@Composable
private fun Modifier.subPageOverlayInput(): Modifier = this
    .pointerInput(Unit) {
        awaitPointerEventScope {
            while (true) awaitPointerEvent()
        }
    }
    // 排在截断内侧，先于它拿到 Press
    .clearFocusOnBlankTap()

/** Route：收集 state、消费 Effect、承载四个主 tab 与二级页面的 NavHost；Session VM 是进程级单例 */
@Composable
fun AppRoot(
    onDarkThemeChanged: (Boolean) -> Unit,
    viewModel: SessionViewModel = koinInject(),
    scheduleViewModel: ScheduleViewModel = koinViewModel(),
    settingsViewModel: SettingsViewModel = koinViewModel(),
    overlayController: OverlayController = koinInject(),
    screenSaverManager: ScreenSaverOverlayManager = koinInject(),
    searchNavigator: SettingSearchNavigator = koinInject(),
    wallpaperStore: WallpaperStore = koinInject(),
) {
    val state by viewModel.uiState.collectAsStateWithLifecycle()
    val scheduleState by scheduleViewModel.uiState.collectAsStateWithLifecycle()
    val settingsState by settingsViewModel.uiState.collectAsStateWithLifecycle()
    // 触点与运行日志各自单独一条流，不并进 SessionUiState（见 SessionViewModel）
    // 刻意不用 by 解构：在这一层读就等于让整棵树跟着触摸与日志频率重组，
    // 往下传取值函数，读推迟到真正显示它们的叶子
    val previewMarkersState = viewModel.previewMarkers.collectAsStateWithLifecycle()
    val gameFpsState = viewModel.gameFps.collectAsStateWithLifecycle()
    val previewSurfaceEpochState = viewModel.previewSurfaceEpoch.collectAsStateWithLifecycle()
    val runLogState = viewModel.runLog.collectAsStateWithLifecycle()

    // 语言重载唯一触发点：App/系统切语言都经 Activity 重建后到此
    val localeTag = LocalConfiguration.current.locales[0]?.toLanguageTag().orEmpty()
    var lastLocaleTag by rememberSaveable { mutableStateOf(localeTag) }
    LaunchedEffect(localeTag) {
        if (lastLocaleTag != localeTag) {
            lastLocaleTag = localeTag
            viewModel.onIntent(SessionIntent.LocaleChanged)
        }
    }

    val darkTheme = when (state.themeMode) {
        ThemeMode.System -> isSystemInDarkTheme()
        ThemeMode.Light -> false
        ThemeMode.Dark, ThemeMode.PureDark -> true
    }
    LaunchedEffect(darkTheme) { onDarkThemeChanged(darkTheme) }

    MaaFwTheme(
        themeStyle = state.themeStyle,
        darkTheme = darkTheme,
        pureBlack = state.themeMode == ThemeMode.PureDark,
    ) {
        val screenSaverShowingState = screenSaverManager.isShowing.collectAsStateWithLifecycle()
        // 小窗与全屏同一套路数：主树原样留着，只把 movableContent 借给下面的小窗宿主
        val isInPip = LocalIsInPip.current

        // NavHost 只承载二级页面；主 tab 仍由下面的 HorizontalPager 渲染
        val navController = rememberNavController()
        val navBackStackEntry by navController.currentBackStackEntryAsState()
        // 首帧 backStackEntry 还没就绪，那时必然停在 startDestination
        val currentRoute = navBackStackEntry?.destination?.route
        val onSubPage = currentRoute != null && currentRoute !in Routes.mainTabs
        val pagerState = rememberPagerState(pageCount = { TopDestination.entries.size })

        // 预览面的所有权在这一层：全屏宿主必须在 Scaffold 之外才能盖住底部 tab 栏，
        // 而 movableContent 要求内嵌与全屏两处调用点同属一棵组合树
        var previewFullscreen by rememberSaveable { mutableStateOf(false) }
        var previewSurfaceReady by remember { mutableStateOf(false) }
        // pipEligible 已排除全屏态，但 setPictureInPictureParams 要跨进程生效，
        // 点开全屏后立刻按 Home 仍可能带着全屏态进小窗，进去就退掉；同时切换 20 FPS 限频
        LaunchedEffect(isInPip) {
            viewModel.onIntent(SessionIntent.SetPreviewPipMode(isInPip))
            if (isInPip) previewFullscreen = false
        }
        LifecycleStartEffect(Unit) {
            viewModel.onIntent(SessionIntent.SetPreviewHeld(true))
            onStopOrDispose { viewModel.onIntent(SessionIntent.SetPreviewHeld(false)) }
        }
        // 放在全屏宿主外面：进出全屏不丢拉手的位置
        var previewDock by remember { mutableStateOf(FloatingDock()) }
        val previewContent = state.previewResolution?.let { resolution ->
            rememberMovablePreview(
                resolution = resolution,
                markers = { previewMarkersState.value },
                fps = { gameFpsState.value },
                surfaceEpoch = { previewSurfaceEpochState.value },
                // 离页、进二级页或软件屏保盖着时隐藏 SurfaceView 让远端停投；全屏与画中画保持显示
                hidePreview = {
                    !previewFullscreen && !isInPip && (
                        pagerState.settledPage != TopDestination.Tasks.ordinal ||
                            onSubPage ||
                            screenSaverShowingState.value
                    )
                },
                // 画中画武装不等 setFixedSize 那一轮，搬家时少 50ms 空窗
                onSurfaceCreated = { previewSurfaceReady = true },
                onSurfaceAvailable = {
                    viewModel.onIntent(SessionIntent.AttachPreviewSurface(it))
                },
                onSurfaceDestroyed = {
                    previewSurfaceReady = false
                    viewModel.onIntent(SessionIntent.DetachPreviewSurface)
                },
            )
        }
        // 项目重载后分辨率可能变；此时全屏没有内容可显示，先退回来
        LaunchedEffect(previewContent) {
            if (previewContent == null) previewFullscreen = false
        }
        val scope = rememberCoroutineScope()
        var diagnosticsDialog by remember { mutableStateOf<List<Diagnostic>?>(null) }
        var confirmStartDialog by remember { mutableStateOf<SessionEffect.ConfirmStart?>(null) }
        var confirmCloseTargetApp by remember { mutableStateOf(false) }
        // 递增即「打开任务页日志」；Saveable 免得转屏后 TaskWorkspace 把同一次当成新的
        var runLogRequest by rememberSaveable { mutableIntStateOf(0) }
        var exportSheetVisible by remember { mutableStateOf(false) }
        var configBackupAction by remember { mutableStateOf<ConfigBackupAction?>(null) }

        // 从触发日志过来时栈上已有日志页，再推一层；单顶避免连点叠两页
        val openWakeUnlock: () -> Unit = {
            navController.navigate(Routes.SCHEDULE_WAKE_UNLOCK) { launchSingleTop = true }
        }
        // 健康卡与保存后引导的修复入口：授权动作仍走 Session 那条路（先代授、不成再跳系统页）
        val fixScheduleIssue: (ScheduleHealthIssue) -> Unit = { issue ->
            when (issue) {
                // Shizuku 没在跑只能去它自己的界面启动；Root 不可用多半是 su 还没给，代授一次
                ScheduleHealthIssue.BACKEND_DOWN -> viewModel.onIntent(
                    if (scheduleState.backend == RemoteBackend.SHIZUKU) {
                        SessionIntent.OpenShizuku
                    } else {
                        SessionIntent.RequestRemoteAccess
                    },
                )
                ScheduleHealthIssue.BACKEND -> viewModel.onIntent(SessionIntent.RequestRemoteAccess)
                ScheduleHealthIssue.BATTERY -> viewModel.onIntent(
                    SessionIntent.RequestSystemPermission(SystemPermission.BatteryWhitelist),
                )
                ScheduleHealthIssue.NOTIFICATION -> viewModel.onIntent(
                    SessionIntent.RequestSystemPermission(SystemPermission.Notification),
                )
                ScheduleHealthIssue.OVERLAY -> viewModel.onIntent(
                    SessionIntent.RequestSystemPermission(SystemPermission.Overlay),
                )
                ScheduleHealthIssue.EXACT_ALARM ->
                    scheduleViewModel.onIntent(ScheduleIntent.RequestExactAlarmPermission)
                ScheduleHealthIssue.WAKE_CREDENTIAL -> openWakeUnlock()
                ScheduleHealthIssue.WAKE_DAEMON -> Unit
            }
        }

        val context = LocalContext.current
        // 悬浮窗面板的「导出」：先把应用拉到前面，再由这条流打开 Activity 里的导出 sheet
        LaunchedEffect(overlayController) {
            overlayController.exportLogRequests.collect { exportSheetVisible = true }
        }
        LaunchedEffect(Unit) {
            viewModel.effects.collect { effect ->
                when (effect) {
                    // ShowMessage 由进程级 SessionMessagePresenter 打 Toast
                    is SessionEffect.ShowMessage -> Unit

                    is SessionEffect.ShowDiagnostics -> diagnosticsDialog = effect.diagnostics

                    is SessionEffect.ConfirmStart -> confirmStartDialog = effect
                    SessionEffect.ConfirmCloseTargetApp -> confirmCloseTargetApp = true
                    // 悬浮窗那份由 OverlayController 自己收
                    is SessionEffect.ShowRunLog -> if (effect.surface == TaskSurface.InApp) runLogRequest++

                    // 拉起外部 Activity 要 Context，只能落在 Route 层
                    SessionEffect.InstallShizuku -> ShizukuInstallHelper.installShizuku(context)
                    SessionEffect.OpenShizuku -> ShizukuInstallHelper.openShizuku(context)


                    // 控制层挂在 WindowManager 上、跨 Activity 存活，由 Application 级单例持有
                    SessionEffect.ShowOverlay -> overlayController.show()
                    SessionEffect.ShowScreenSaver -> screenSaverManager.show()

                    SessionEffect.RestartApp -> Misc.restartApp(context)

                    is SessionEffect.RequestSystemPermission -> {
                        // 系统权限页以调用方 Activity 为宿主；拿不到就只能放弃这次请求
                        val activity = context.findActivity()
                        if (activity != null) {
                            SystemPermissionRequester.request(activity, effect.permission)
                            viewModel.onIntent(SessionIntent.RefreshPermissions)
                        }
                    }
                }
            }
        }

        LaunchedEffect(Unit) {
            settingsViewModel.effects.collect { effect ->
                when (effect) {
                    is SettingsEffect.ShowMessage ->
                        Toast.makeText(context, effect.message.resolve(context), Toast.LENGTH_SHORT).show()
                }
            }
        }

        LaunchedEffect(Unit) {
            scheduleViewModel.effects.collect { effect ->
                when (effect) {
                    // 系统页还在启动，此刻重读仍是改动前的值
                    ScheduleEffect.RequestExactAlarmPermission -> ExactAlarmSettings.open(context)
                }
            }
        }

        // Activity 进出都会走这里；系统精确闹钟页没有结果回调
        val scheduleLifecycleOwner = LocalLifecycleOwner.current
        DisposableEffect(scheduleLifecycleOwner) {
            val observer = LifecycleEventObserver { _, event ->
                if (event == Lifecycle.Event.ON_RESUME) {
                    scheduleViewModel.onIntent(ScheduleIntent.RefreshEnvironment)
                }
            }
            scheduleLifecycleOwner.lifecycle.addObserver(observer)
            onDispose { scheduleLifecycleOwner.lifecycle.removeObserver(observer) }
        }

        WebViewActionDialog(isInPip)

        // 未装/未启动/未授权时的引导；needsGuidance 为 false 时自身不渲染
        ShizukuReadinessDialog(
            readiness = state.shizukuReadiness,
            onInstall = { viewModel.onIntent(SessionIntent.InstallShizuku) },
            onOpenApp = { viewModel.onIntent(SessionIntent.OpenShizuku) },
            onRequestAuth = { viewModel.onIntent(SessionIntent.RequestRemoteAccess) },
            onDismiss = { viewModel.onIntent(SessionIntent.SkipShizukuCheck) },
            onSwitchToRoot = { settingsViewModel.onIntent(SettingsIntent.SetBackend(RemoteBackend.ROOT)) },
            isRequesting = state.remoteAccessGranting,
        )

        // 排在 Shizuku 引导之后才盖得住它：PI 没铺好之前，授不授权都无事可做
        PiInstallDialog(
            state = state.piInstallState,
            onRetry = { viewModel.onIntent(SessionIntent.ReinstallPi) },
        )

        // 标题取 app 标签（profile 的 app.label），同首页标题
        val appLabel = remember(context) {
            context.applicationInfo.loadLabel(context.packageManager).toString()
        }
        MaaMarkdownSheet(
            title = appLabel,
            bodies = state.welcomePrompt,
            onDismiss = { viewModel.onIntent(SessionIntent.DismissWelcome) },
        )

        UpdatePromptDialog(
            update = settingsState.update,
            onDownload = { settingsViewModel.onIntent(SettingsIntent.DownloadUpdate) },
            onDismiss = { settingsViewModel.onIntent(SettingsIntent.DismissUpdatePrompt) },
        )

        // 检查/更新失败与「发现新版本」同级同形态，都走弹窗
        settingsState.update.errorPrompt?.let { error ->
            MaaPromptDialog(
                title = error.title.asString(),
                message = error.message.asString(),
                icon = Icons.Outlined.ErrorOutline,
                iconTint = MaterialTheme.colorScheme.error,
                titleColor = MaterialTheme.colorScheme.error,
                confirmText = stringResource(R.string.dialog_confirm),
                onConfirm = { settingsViewModel.onIntent(SettingsIntent.DismissUpdateError) },
                onDismissRequest = { settingsViewModel.onIntent(SettingsIntent.DismissUpdateError) },
            )
        }

        // 刻意不进快照：只在测量里读写，做成 State 就是测量期写入引发的重组
        val fullWindow = remember { intArrayOf(0, 0) }

        val wallpaperImage by wallpaperStore.image.collectAsStateWithLifecycle()
        val wallpaperSettings by wallpaperStore.settings.collectAsStateWithLifecycle()
        // 背景跟着主 tab 横移；读在 graphicsLayer 里，滑动只重铺图层不重组
        val wallpaperParallax = remember(pagerState) {
            {
                val last = pagerState.pageCount - 1
                if (last <= 0) 0f
                else (pagerState.currentPage + pagerState.currentPageOffsetFraction) / last * 2f - 1f
            }
        }

        // 整窗的空白失焦铺在这一层；另开窗口的（sheet、Dialog）不在这棵命中树里，各自挂
        Box(
            modifier = Modifier
                .fillMaxSize()
                .clearFocusOnBlankTap()
                // 小窗期间钉在进小窗前的窗口尺寸下测量：按巴掌大重排会让任务列表丢掉视口外的行
                .layout { measurable, constraints ->
                    val pinned = isInPip && fullWindow[0] > 0
                    if (!pinned) {
                        fullWindow[0] = constraints.maxWidth
                        fullWindow[1] = constraints.maxHeight
                    }
                    val placeable = measurable.measure(
                        if (pinned) Constraints.fixed(fullWindow[0], fullWindow[1]) else constraints,
                    )
                    layout(constraints.maxWidth, constraints.maxHeight) { placeable.place(0, 0) }
                },
        ) {
        // 主 tab 与二级页面共用一张背景；弹窗另开窗口，在这层之外，配色仍是不透明的
        WallpaperHost(image = wallpaperImage, settings = wallpaperSettings, parallax = wallpaperParallax) {
        Scaffold(
            modifier = Modifier.fillMaxSize(),
            containerColor = MaterialTheme.colorScheme.background,
            bottomBar = {
                Column {
                    HorizontalDivider(
                        thickness = MaaDesignTokens.Separator.thickness,
                        color = MaterialTheme.colorScheme.outline,
                    )
                    Surface(color = MaterialTheme.colorScheme.surface) {
                        Row(
                            modifier = Modifier
                                .fillMaxWidth()
                                .navigationBarsPadding()
                                .height(BottomBarHeight)
                                .selectableGroup(),
                        ) {
                            TopDestination.entries.forEachIndexed { index, destination ->
                                val selected = pagerState.currentPage == index
                                val tint = if (selected) {
                                    MaterialTheme.colorScheme.primary
                                } else {
                                    MaterialTheme.colorScheme.onSurfaceVariant
                                }
                                Column(
                                    modifier = Modifier
                                        .weight(1f)
                                        .fillMaxHeight()
                                        .selectable(
                                            selected = selected,
                                            interactionSource = remember { MutableInteractionSource() },
                                            indication = LocalIndication.current,
                                            role = Role.Tab,
                                            onClick = {
                                                scope.launch { pagerState.animateScrollToPage(index) }
                                            },
                                        ),
                                    horizontalAlignment = Alignment.CenterHorizontally,
                                    verticalArrangement = Arrangement.Center,
                                ) {
                                    Icon(
                                        imageVector = if (selected) destination.filledIcon else destination.outlinedIcon,
                                        contentDescription = stringResource(destination.labelRes),
                                        tint = tint,
                                    )
                                    Spacer(Modifier.height(MaaDesignTokens.Spacing.xxs))
                                    Text(
                                        text = stringResource(destination.labelRes),
                                        style = MaterialTheme.typography.labelSmall,
                                        color = tint,
                                    )
                                }
                            }
                        }
                    }
                }
            },
        ) { padding ->
            HorizontalPager(
                state = pagerState,
                // 不预组合的话，整页的首次组合与测量全落在切页动画的第一帧里：
                // 实测任务页那一帧 193ms（7 个 TaskRow 逐个组合 45ms + measureAndLayout 31ms）
                beyondViewportPageCount = 1,
                modifier = Modifier
                    .fillMaxSize()
                    .padding(padding)
                    // 页内 imePadding 量的是到窗口底边的距离，而这里的底边已经被底栏顶高了一截；
                    // 不声明这份已让位的 inset，页内就会多减一个底栏，正文与键盘之间空出一条
                    // 键盘让位交给具体页去挂：挂在这里等于每帧重测四个 tab
                    .consumeWindowInsets(padding),
            ) { page ->
                when (TopDestination.entries[page]) {
                    TopDestination.Home -> HomeScreen(
                        state = state,
                        onIntent = viewModel::onIntent,
                        update = settingsState.update,
                        onSettingsIntent = settingsViewModel::onIntent,
                        modifier = Modifier.fillMaxSize(),
                    )
                    TopDestination.Tasks -> TasksScreen(
                        state = state,
                        previewSurfaceReady = previewSurfaceReady,
                        // 全屏时这里让位，同一份 previewContent 搬到下面的全屏宿主
                        previewContent = previewContent.takeUnless { previewFullscreen },
                        // settledPage 只在滑动落定后翻页，手势中途弹回去仍是旧页——组合≠可见
                        isActivePage = pagerState.settledPage == page,
                        screenSaverShowing = screenSaverShowingState.value,
                        backEnabled = pagerState.settledPage == page && !onSubPage,
                        pipOnHome = settingsState.pipOnHome,
                        runLog = { runLogState.value },
                        runLogRequest = runLogRequest,
                        onEnterFullscreen = { previewFullscreen = true },
                        onExportLogs = { exportSheetVisible = true },
                        onIntent = viewModel::onIntent,
                        modifier = Modifier.fillMaxSize(),
                    )
                    TopDestination.Honmaru -> HonmaruScreen(modifier = Modifier.fillMaxSize())
                    TopDestination.Schedule -> ScheduleScreen(
                        state = scheduleState,
                        onIntent = scheduleViewModel::onIntent,
                        onEdit = { id ->
                            navController.navigate(
                                if (id == null) Routes.SCHEDULE_EDIT_NEW else Routes.scheduleEdit(id),
                            )
                        },
                        onOpenLog = { navController.navigate(Routes.SCHEDULE_TRIGGER_LOG) },
                        onFixIssue = fixScheduleIssue,
                        onOpenWakeUnlock = openWakeUnlock,
                        onOpenAppBlacklist = { navController.navigate(Routes.SCHEDULE_APP_BLACKLIST) },
                        modifier = Modifier.fillMaxSize(),
                    )

                    TopDestination.Settings -> SettingsScreen(
                        state = state,
                        onIntent = viewModel::onIntent,
                        settingsState = settingsState,
                        onSettingsIntent = settingsViewModel::onIntent,
                        onOpenRunLogArchive = { navController.navigate(Routes.RUN_LOG_ARCHIVE) },
                        onOpenAppLog = { navController.navigate(Routes.APP_LOG) },
                        onOpenNotificationSettings = { navController.navigate(Routes.NOTIFICATION_SETTINGS) },
                        onOpenWallpaper = { navController.navigate(Routes.WALLPAPER) },
                        onOpenLab = { navController.navigate(Routes.LAB) },
                        onExportLogs = { exportSheetVisible = true },
                        onConfigBackup = { configBackupAction = it },
                        onOpenSearchResult = { entry ->
                            // 先发请求再切页：目标页一进组合就能读到它
                            searchNavigator.request(entry)
                            when (val location = entry.location) {
                                // 就在本页：锚点自己滚过去，可折叠卡自己展开
                                is SettingLocation.Section -> Unit
                                is SettingLocation.Page ->
                                    navController.navigate(location.route) { launchSingleTop = true }
                                is SettingLocation.Home ->
                                    scope.launch { pagerState.animateScrollToPage(TopDestination.Home.ordinal) }
                                SettingLocation.TasksQuickOptions ->
                                    scope.launch { pagerState.animateScrollToPage(TopDestination.Tasks.ordinal) }
                            }
                        },
                        modifier = Modifier.fillMaxSize(),
                    )
                }
            }
        }

        // 二级页面自成一层：留在 Scaffold 体内会被底栏从高度里扣掉一截，盖不住它；
        // inset 也随之归各页自己吃
        // imePadding 排在指针修饰符之后，命中区仍是整屏，只有内容被压
        Box(
            modifier = Modifier
                .fillMaxSize()
                .then(if (onSubPage) Modifier.subPageOverlayInput() else Modifier)
                .imePadding(),
        ) {
            NavHost(
                navController = navController,
                startDestination = Routes.HOME,
                modifier = Modifier.fillMaxSize(),
                // 共享轴 X 前进转场，对齐 MaaMeow：推进右进左出、返回左进右出
                enterTransition = { slideInHorizontally { it } + fadeIn() },
                exitTransition = { slideOutHorizontally { -it } + fadeOut() },
                popEnterTransition = { slideInHorizontally { -it } + fadeIn() },
                popExitTransition = { slideOutHorizontally { it } + fadeOut() },
            ) {
                // 主 tab 路由空占位：真实内容由上面的 HorizontalPager 渲染
                composable(Routes.HOME) {}
                composable(Routes.TASKS) {}
                composable(Routes.HONMARU) {}
                composable(Routes.SCHEDULE) {}
                composable(Routes.SETTINGS) {}
                subPage(
                    route = Routes.SCHEDULE_EDIT,
                    arguments = listOf(
                        navArgument(Routes.SCHEDULE_EDIT_ARG) {
                            type = NavType.StringType
                            defaultValue = "new"
                        },
                    ),
                ) { entry ->
                    ScheduleEditScreen(
                        strategyId = entry.arguments?.getString(Routes.SCHEDULE_EDIT_ARG),
                        onBack = { navController.popBackStack() },
                        onSaved = { saved ->
                            if (saved.enabled) {
                                scheduleViewModel.onIntent(ScheduleIntent.RequestSetupWizard)
                            }
                        },
                    )
                }
                subPage(Routes.SCHEDULE_TRIGGER_LOG) {
                    ScheduleTriggerLogScreen(
                        onBack = { navController.popBackStack() },
                        onFix = { action, entry ->
                            when (action) {
                                ScheduleFixAction.WAKE_UNLOCK_SETTINGS -> openWakeUnlock()
                                ScheduleFixAction.BATTERY ->
                                    if (SystemPermissionRequester.isGranted(context, SystemPermission.BatteryWhitelist)) {
                                        // 白名单已经在了还被拦，多半是厂商自己的后台管控，开关在应用详情页里
                                        openAppDetails(context)
                                    } else {
                                        viewModel.onIntent(
                                            SessionIntent.RequestSystemPermission(SystemPermission.BatteryWhitelist),
                                        )
                                    }
                                ScheduleFixAction.EDIT_RULE ->
                                    navController.navigate(Routes.scheduleEdit(entry.strategyId))
                                ScheduleFixAction.BACKEND -> viewModel.onIntent(SessionIntent.RequestRemoteAccess)
                                // 查不到厂商页（原生系统一类）就只剩电池白名单可给
                                ScheduleFixAction.AUTO_START -> scope.launch {
                                    val target = withContext(MaaDispatchers.IO) { AutoStartHelper.resolveTarget(context) }
                                    if (target != null) {
                                        AutoStartHelper.open(context, target)
                                    } else {
                                        viewModel.onIntent(
                                            SessionIntent.RequestSystemPermission(SystemPermission.BatteryWhitelist),
                                        )
                                    }
                                }
                            }
                        },
                    )
                }
                subPage(Routes.RUN_LOG_ARCHIVE) {
                    RunLogArchiveScreen(
                        onBack = { navController.popBackStack() },
                        onOpen = { navController.navigate(Routes.runLogDetail(it)) },
                    )
                }
                subPage(Routes.APP_LOG) {
                    AppLogScreen(
                        onBack = { navController.popBackStack() },
                        onOpen = { navController.navigate(Routes.appLogDetail(it)) },
                    )
                }
                subPage(Routes.SCHEDULE_WAKE_UNLOCK) {
                    ScheduleWakeUnlockScreen(onBack = { navController.popBackStack() })
                }
                subPage(Routes.SCHEDULE_APP_BLACKLIST) {
                    ScheduleAppBlacklistScreen(onBack = { navController.popBackStack() })
                }
                subPage(Routes.NOTIFICATION_SETTINGS) {
                    NotificationSettingsScreen(
                        onBack = { navController.popBackStack() },
                        onOpenLiveStyle = { navController.navigate(Routes.LIVE_STYLE) },
                    )
                }
                subPage(Routes.LIVE_STYLE) {
                    LiveStyleScreen(onBack = { navController.popBackStack() })
                }
                subPage(Routes.WALLPAPER) {
                    WallpaperScreen(onBack = { navController.popBackStack() })
                }
                subPage(Routes.LAB) {
                    LabSettingsScreen(onBack = { navController.popBackStack() })
                }
                subPage(
                    route = Routes.APP_LOG_DETAIL,
                    arguments = listOf(
                        navArgument(Routes.APP_LOG_DETAIL_ARG) { type = NavType.StringType },
                    ),
                ) { entry ->
                    AppLogDetailScreen(
                        fileName = entry.arguments?.getString(Routes.APP_LOG_DETAIL_ARG).orEmpty(),
                        onBack = { navController.popBackStack() },
                    )
                }
                subPage(
                    route = Routes.RUN_LOG_DETAIL,
                    arguments = listOf(
                        navArgument(Routes.RUN_LOG_DETAIL_ARG) { type = NavType.StringType },
                    ),
                ) { entry ->
                    RunLogDetailScreen(
                        fileName = entry.arguments?.getString(Routes.RUN_LOG_DETAIL_ARG).orEmpty(),
                        onBack = { navController.popBackStack() },
                    )
                }
            }
        }

        }
        }

        // 无条件挂在这一层：它注册的 SAF launcher 要活得比 sheet 的显隐久
        LogExportController(
            visible = exportSheetVisible,
            onDismiss = { exportSheetVisible = false },
            onMessage = { message -> Toast.makeText(context, message, Toast.LENGTH_SHORT).show() },
        )
        ConfigBackupController(
            action = configBackupAction,
            onActionConsumed = { configBackupAction = null },
            onMessage = { message -> Toast.makeText(context, message, Toast.LENGTH_SHORT).show() },
        )

        // 挂在 Scaffold 之外，才盖得住底部 tab 栏与系统栏
        val fullscreenResolution = state.previewResolution
        if (previewFullscreen && previewContent != null && fullscreenResolution != null) {
            val canInjectInput by viewModel.previewCanInjectInput.collectAsStateWithLifecycle()
            FullscreenPreview(
                resolution = fullscreenResolution,
                canInjectInput = canInjectInput,
                // 虚拟屏可能在全屏期间才建好（启动过程中点进来、定时到点建屏）
                inputCapabilityKey = listOf(state.runner.phase, state.watchdogState),
                dock = previewDock,
                onDockChange = { previewDock = it },
                onRefreshInputCapability = {
                    viewModel.onIntent(SessionIntent.RefreshPreviewInputCapability)
                },
                onPrepareTextInput = {
                    viewModel.onIntent(SessionIntent.PreparePreviewTextInput)
                },
                onSendText = { text, onResult ->
                    viewModel.onIntent(SessionIntent.PreviewInjectText(text, onResult))
                },
                onSendKey = { keyCode ->
                    viewModel.onIntent(SessionIntent.PreviewSendKey(keyCode))
                },
                onExit = { previewFullscreen = false },
                onTouch = { x, y, action, contact ->
                    viewModel.onIntent(SessionIntent.PreviewTouch(x, y, action, contact))
                },
                content = previewContent,
            )
        }

        // 与全屏宿主同一层才盖得住底栏与系统栏
        if (isInPip && !previewFullscreen && previewContent != null) {
            Box(
                modifier = Modifier
                    .fillMaxSize()
                    .background(Color.Black),
                contentAlignment = Alignment.Center,
            ) {
                previewContent()
            }
        }

        // 与其它提示弹窗同形态：带标题与图标，正文 bodyLarge
        confirmStartDialog?.let { confirm ->
            val startAnywayText = stringResource(R.string.precheck_start_anyway)
            val startAnyway = {
                confirmStartDialog = null
                viewModel.onIntent(
                    SessionIntent.Start(
                        acknowledged = confirm.acknowledged,
                        range = confirm.range,
                    ),
                )
            }
            MaaPromptDialog(
                title = stringResource(R.string.precheck_confirm_title),
                message = confirm.prompt.asString(),
                icon = Icons.Outlined.WarningAmber,
                // 能当场修的把修复放主按钮，「仍然启动」退到中间
                confirmText = if (confirm.canEnableAdbInput) {
                    stringResource(R.string.precheck_enable_adb_input_with_root)
                } else {
                    startAnywayText
                },
                onConfirm = if (confirm.canEnableAdbInput) {
                    {
                        confirmStartDialog = null
                        viewModel.onIntent(
                            SessionIntent.EnableAdbInputAndStart(confirm.acknowledged, confirm.range),
                        )
                    }
                } else {
                    startAnyway
                },
                neutralText = startAnywayText.takeIf { confirm.canEnableAdbInput },
                onNeutralClick = startAnyway,
                dismissText = stringResource(R.string.dialog_cancel),
                onDismissRequest = { confirmStartDialog = null },
                dismissOnOutsideClick = true,
            )
        }

        if (confirmCloseTargetApp) {
            MaaPromptDialog(
                title = stringResource(R.string.close_target_confirm_title),
                message = stringResource(R.string.close_target_confirm_message),
                icon = Icons.Outlined.WarningAmber,
                confirmText = stringResource(R.string.quick_action_close_app),
                onConfirm = {
                    confirmCloseTargetApp = false
                    viewModel.onIntent(SessionIntent.CloseTargetAppConfirmed)
                },
                dismissText = stringResource(R.string.dialog_cancel),
                onDismissRequest = { confirmCloseTargetApp = false },
                dismissOnOutsideClick = true,
                iconTint = MaterialTheme.colorScheme.error,
            )
        }

        diagnosticsDialog?.let { diagnostics ->
            AlertDialog(
                onDismissRequest = { diagnosticsDialog = null },
                title = { Text(stringResource(R.string.dialog_cannot_start)) },
                // 诊断条数不设上限，靠滚动兜住：AlertDialog 的 text 槽自己不滚，超高会被直接裁掉
                text = {
                    Column(modifier = Modifier.verticalScroll(rememberScrollState())) {
                        MaaDiagnosticList(diagnostics)
                    }
                },
                confirmButton = {
                    TextButton(onClick = { diagnosticsDialog = null }) { Text(stringResource(R.string.dialog_ok)) }
                },
            )
        }
    }
}

private fun openAppDetails(context: Context) {
    val intent = Intent(android.provider.Settings.ACTION_APPLICATION_DETAILS_SETTINGS)
        .setData(Uri.fromParts("package", context.packageName, null))
        .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
    runCatching { context.startActivity(intent) }.onFailure { Timber.w(it, "open app details failed") }
}
