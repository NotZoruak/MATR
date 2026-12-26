package com.aliothmoon.maafw.overlay.screensaver

import android.content.Context
import android.graphics.PixelFormat
import android.graphics.Rect
import android.os.Build
import android.view.Gravity
import android.view.WindowManager
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.platform.ComposeView
import androidx.lifecycle.setViewTreeLifecycleOwner
import androidx.lifecycle.setViewTreeViewModelStoreOwner
import androidx.savedstate.setViewTreeSavedStateRegistryOwner
import com.aliothmoon.maafw.domain.RunMode
import com.aliothmoon.maafw.overlay.OverlayViewModelOwner
import com.aliothmoon.maafw.runner.FocusDispatcher
import com.aliothmoon.maafw.runner.ScreenSaverShow
import com.aliothmoon.maafw.runner.toLogText
import com.aliothmoon.maafw.settings.AppSettingsGateway
import com.aliothmoon.maafw.theme.MaaFwTheme
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import timber.log.Timber

/**
 * 后台模式的运行期屏保
 *
 */
class ScreenSaverOverlayManager(
    private val context: Context,
    private val focusDispatcher: FocusDispatcher,
    private val appSettings: AppSettingsGateway,
) {

    private val windowManager = context.getSystemService(Context.WINDOW_SERVICE) as WindowManager
    private val scope = CoroutineScope(Dispatchers.Main + SupervisorJob())

    /**
     * 不复用 Koin 里那个 single：那份归控制层，生命周期跟着面板显隐推
     * 两处共用会互相把对方推回 CREATED，`collectAsStateWithLifecycle` 就此停摆
     */
    private val viewModelOwner = OverlayViewModelOwner()

    private var composeView: ComposeView? = null
    private var logJob: Job? = null

    private val _isShowing = MutableStateFlow(false)
    val isShowing: StateFlow<Boolean> = _isShowing.asStateFlow()

    /** 屏保上滚动那一行；只保最新一条，历史留在运行日志里 */
    private val latestLog = MutableStateFlow<String?>(null)

    /**
     * 运行期的自动盖与撤归 `ScreenSaverHook`，这里只管切到前台模式时撤掉。
     * 原先在这里跟着 phase 盖撤，与挂载物两头各管：关屏那轮照样盖上，收尾还没走到就先撤了
     */
    fun setup() {
        scope.launch {
            appSettings.runMode.collect { mode ->
                if (mode == RunMode.FOREGROUND) hide()
            }
        }
    }

    // ── 显隐 ──

    /** 没有悬浮窗权限时 addView 会抛，这里吞掉并如实回 [ScreenSaverShow.FAILED] */
    suspend fun show(): ScreenSaverShow = withContext(Dispatchers.Main.immediate) {
        if (_isShowing.value) return@withContext ScreenSaverShow.ALREADY_SHOWN
        if (appSettings.runMode.value != RunMode.BACKGROUND) {
            Timber.w("Not in background mode; ignoring screen-saver show request")
            return@withContext ScreenSaverShow.FAILED
        }

        val view = createView()
        runCatching { windowManager.addView(view, createLayoutParams()) }
            .onSuccess {
                composeView = view
                viewModelOwner.start()
                startLogRelay()
                _isShowing.value = true
                Timber.d("Screen saver shown")
            }
            .onFailure { Timber.e(it, "Failed to show screen saver") }
        if (_isShowing.value) ScreenSaverShow.SHOWN else ScreenSaverShow.FAILED
    }

    suspend fun hide() = withContext(Dispatchers.Main.immediate) {
        val view = composeView ?: return@withContext
        composeView = null
        _isShowing.value = false
        logJob?.cancel()
        logJob = null
        // 清掉，否则下一轮盖上的瞬间显示的是上一轮的尾句
        latestLog.value = null
        viewModelOwner.stop()
        runCatching { windowManager.removeView(view) }
            .onSuccess { Timber.d("Screen saver dismissed") }
            .onFailure { Timber.e(it, "Failed to remove screen saver") }
    }

    /**
     * 读 [FocusDispatcher.recording] 而不是 `runnerPort.events`：后者的 focus 还是没补完的模板，
     * `$key`、文件路径、`{name}` 都原样挂着
     */
    private fun startLogRelay() {
        logJob?.cancel()
        logJob = scope.launch {
            focusDispatcher.recording.collect { envelope ->
                // 空串不盖掉上一句：Marker 没有正文，只有一张图的 focus 剥完记号也是空
                envelope.event.toLogText(envelope.taskLabel)
                    .takeIf(String::isNotBlank)
                    ?.let { latestLog.value = it }
            }
        }
    }

    private fun setBrightness(value: Float) {
        val view = composeView ?: return
        val params = view.layoutParams as? WindowManager.LayoutParams ?: return
        if (params.screenBrightness == value) return
        params.screenBrightness = value
        runCatching { windowManager.updateViewLayout(view, params) }
            .onFailure { Timber.w(it, "Failed to update screen saver brightness") }
    }

    private fun createView(): ComposeView = ComposeView(context).apply {
        setViewTreeLifecycleOwner(viewModelOwner)
        setViewTreeViewModelStoreOwner(viewModelOwner)
        setViewTreeSavedStateRegistryOwner(viewModelOwner)
        setContent {
            // 屏保恒为暗色：整块屏幕本来就该压到最黑；风格仍跟设置里的 ThemeStyle
            val themeStyle by appSettings.themeStyle.collectAsState()
            MaaFwTheme(themeStyle = themeStyle, darkTheme = true) {
                ScreenSaverView(
                    latestLog = latestLog,
                    onUnlock = { scope.launch { hide() } },
                    onBrightnessChange = ::setBrightness,
                )
            }
        }
        // 排掉底部手势区，不然系统的返回手势会把解锁条的横向拖拽抢走
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            addOnLayoutChangeListener { v, _, _, _, _, _, _, _, _ ->
                val excluded = (v.resources.displayMetrics.density * GESTURE_EXCLUSION_DP).toInt()
                v.systemGestureExclusionRects =
                    listOf(Rect(0, v.height - excluded, v.width, v.height))
            }
        }
    }

    /**
     * 不可聚焦：返回键与音量键要原样落给系统，屏保不该改变它们的行为
     * KEEP_SCREEN_ON + screenBrightness 压到最低是这层的核心——真息屏会让
     */
    private fun createLayoutParams(): WindowManager.LayoutParams {
        @Suppress("DEPRECATION")
        val flags = WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or
                WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN or
                WindowManager.LayoutParams.FLAG_LAYOUT_NO_LIMITS or
                WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON or
                WindowManager.LayoutParams.FLAG_SHOW_WHEN_LOCKED
        return WindowManager.LayoutParams(
            WindowManager.LayoutParams.MATCH_PARENT,
            WindowManager.LayoutParams.MATCH_PARENT,
            WindowManager.LayoutParams.TYPE_APPLICATION_OVERLAY,
            flags,
            // 整屏纯黑，不透明省掉与下层的混合
            PixelFormat.OPAQUE,
        ).apply {
            gravity = Gravity.CENTER
            screenBrightness = DIM_BRIGHTNESS
            layoutInDisplayCutoutMode =
                WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_SHORT_EDGES
        }
    }

    private companion object {
        /** 覆盖三大厂的手势条高度还有余量；解锁条本身离底 56dp，不会被这块挡住 */
        const val GESTURE_EXCLUSION_DP = 120
    }
}
