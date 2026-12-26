package com.aliothmoon.maafw.overlay.screensaver

import android.content.Context
import android.graphics.PixelFormat
import android.graphics.Rect
import android.os.Build
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.view.Gravity
import android.view.View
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
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import timber.log.Timber

/**
 * 后台模式的运行期屏保
 */
class ScreenSaverOverlayManager(
    private val context: Context,
    private val focusDispatcher: FocusDispatcher,
    private val appSettings: AppSettingsGateway,
) {

    private val windowManager by lazy {
        context.getSystemService(Context.WINDOW_SERVICE) as WindowManager
    }

    // 同步 Handler，确保 post 排在 ViewRootImpl 的 MSG_DIE 之后
    private val mainHandler by lazy { Handler(Looper.getMainLooper()) }

    private val scope = CoroutineScope(Dispatchers.Main + SupervisorJob())

    /**
     * 不复用 Koin 里那个 single：那份归控制层，生命周期跟着面板显隐推
     * 两处共用会互相把对方推回 CREATED，`collectAsStateWithLifecycle` 就此停摆
     */
    private val viewModelOwner = OverlayViewModelOwner()

    private var logJob: Job? = null

    private val coordinator = ScreenSaverOverlayCoordinator(AndroidWindowHost())

    val isShowing: StateFlow<Boolean> get() = coordinator.showing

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
        if (coordinator.isShowing()) return@withContext ScreenSaverShow.ALREADY_SHOWN
        if (appSettings.runMode.value != RunMode.BACKGROUND) {
            Timber.w("Not in background mode; ignoring screen-saver show request")
            return@withContext ScreenSaverShow.FAILED
        }
        if (coordinator.showInternal()) ScreenSaverShow.SHOWN else ScreenSaverShow.FAILED
    }

    suspend fun hide() = coordinator.hide()

    suspend fun lift() = coordinator.lift()

    suspend fun restore() = coordinator.restore()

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

    private inner class AndroidWindowHost : ScreenSaverWindowHost<ComposeView> {

        override fun createView(
            onUnlock: () -> Unit,
            onBrightnessChange: (Float) -> Unit,
        ): ComposeView = ComposeView(context).apply {
            setViewTreeLifecycleOwner(viewModelOwner)
            setViewTreeViewModelStoreOwner(viewModelOwner)
            setViewTreeSavedStateRegistryOwner(viewModelOwner)
            setContent {
                // 屏保恒为暗色：整块屏幕本来就该压到最黑；风格仍跟设置里的 ThemeStyle
                val themeStyle by appSettings.themeStyle.collectAsState()
                MaaFwTheme(themeStyle = themeStyle, darkTheme = true) {
                    ScreenSaverView(
                        latestLog = latestLog,
                        onUnlock = onUnlock,
                        onBrightnessChange = onBrightnessChange,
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

        override fun addView(view: ComposeView) {
            windowManager.addView(view, createLayoutParams())
        }

        override fun setBrightness(view: ComposeView, value: Float) {
            val params = view.layoutParams as? WindowManager.LayoutParams ?: return
            if (params.screenBrightness == value) return
            params.screenBrightness = value
            windowManager.updateViewLayout(view, params)
        }

        override fun resetWindowParams(view: ComposeView) {
            val params = view.layoutParams as? WindowManager.LayoutParams ?: return
            resetScreenSaverWindowParams(params)
            windowManager.updateViewLayout(view, params)
        }

        override fun removeView(view: ComposeView) {
            windowManager.removeView(view)
        }

        override fun isAttachedToWindow(view: ComposeView): Boolean = view.isAttachedToWindow

        override fun doOnWindowDetached(view: ComposeView, action: () -> Unit): () -> Unit {
            val listener = object : View.OnAttachStateChangeListener {
                override fun onViewAttachedToWindow(v: View) = Unit
                override fun onViewDetachedFromWindow(v: View) {
                    v.removeOnAttachStateChangeListener(this)
                    action()
                }
            }
            view.addOnAttachStateChangeListener(listener)
            return { view.removeOnAttachStateChangeListener(listener) }
        }

        override fun postOnMainQueue(action: () -> Unit): Boolean = mainHandler.post(action)

        override fun onShown() {
            viewModelOwner.start()
            startLogRelay()
        }

        override fun onHidden() {
            logJob?.cancel()
            logJob = null
            // 清掉，否则下一轮盖上的瞬间显示的是上一轮的尾句
            latestLog.value = null
            viewModelOwner.stop()
        }

        override fun elapsedRealtime(): Long = SystemClock.elapsedRealtime()
    }

    /**
     * 不可聚焦：返回键与音量键要原样落给系统，屏保不该改变它们的行为
     * KEEP_SCREEN_ON + screenBrightness 压到最低是这层的核心——真息屏会让保活与采集不可预期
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

internal fun resetScreenSaverWindowParams(params: WindowManager.LayoutParams) {
    params.screenBrightness = WindowManager.LayoutParams.BRIGHTNESS_OVERRIDE_NONE
    params.flags = params.flags and WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON.inv()
}

internal interface ScreenSaverWindowHost<V : Any> {
    fun createView(onUnlock: () -> Unit, onBrightnessChange: (Float) -> Unit): V
    fun addView(view: V)
    fun setBrightness(view: V, value: Float)
    fun resetWindowParams(view: V)
    fun removeView(view: V)
    fun isAttachedToWindow(view: V): Boolean
    fun doOnWindowDetached(view: V, action: () -> Unit): () -> Unit
    fun postOnMainQueue(action: () -> Unit): Boolean
    fun onShown()
    fun onHidden()
    fun elapsedRealtime(): Long
}

internal class ScreenSaverOverlayCoordinator<V : Any>(
    private val host: ScreenSaverWindowHost<V>,
    private val mainDispatcher: CoroutineDispatcher = Dispatchers.Main.immediate,
    private val detachTimeoutMs: Long = DETACH_TIMEOUT_MS,
) {
    private var activeView: V? = null
    private var pendingDetach: CompletableDeferred<Unit>? = null

    /** 被 [lift] 撤下、等着 [restore]；期间调过 [hide] 就作废，否则收尾之后又盖回来 */
    private var lifted = false

    private val _showing = MutableStateFlow(false)
    val showing: StateFlow<Boolean> = _showing.asStateFlow()

    fun isShowing(): Boolean = _showing.value

    suspend fun show(): Boolean = withContext(mainDispatcher) { showInternal() }

    suspend fun hide() {
        val detach = withContext(mainDispatcher) {
            lifted = false
            hideInternal() ?: pendingDetach
        } ?: return

        val completed = withTimeoutOrNull(detachTimeoutMs) {
            detach.await()
            true
        } ?: false
        if (!completed) {
            Timber.w("ScreenSaver: timed out waiting for window detach after %dms", detachTimeoutMs)
            withContext(mainDispatcher) {
                if (pendingDetach === detach) pendingDetach = null
            }
        }
    }

    suspend fun lift() = withContext(mainDispatcher) {
        if (hideInternal() != null) lifted = true
    }

    suspend fun restore() = withContext(mainDispatcher) {
        if (!lifted) return@withContext
        lifted = false
        showInternal()
    }

    internal fun showInternal(): Boolean {
        if (_showing.value) return true

        var view: V? = null
        var added = false
        try {
            val created = host.createView(
                onUnlock = { hideInternal() },
                onBrightnessChange = ::setBrightness,
            )
            view = created
            host.addView(created)
            added = true
            activeView = created
            host.onShown()
            _showing.value = true
            Timber.i("ScreenSaver: shown")
        } catch (e: Exception) {
            Timber.e(e, "Failed to show screen saver overlay")
            if (added) {
                activeView = view
                hideInternal()
            } else {
                activeView = null
                _showing.value = false
            }
        }
        return _showing.value
    }

    internal fun setBrightness(value: Float) {
        val view = activeView ?: return
        runCatching { host.setBrightness(view, value) }
            .onFailure { Timber.w(it, "ScreenSaver: update brightness failed") }
    }

    internal fun hideInternal(): CompletableDeferred<Unit>? {
        val view = activeView ?: return null
        activeView = null

        val startedAt = host.elapsedRealtime()
        val attached = host.isAttachedToWindow(view)
        Timber.i("ScreenSaver: hide requested (attached=%s)", attached)

        val detach = CompletableDeferred<Unit>()
        pendingDetach = detach

        fun completeDetach(reason: String) {
            if (detach.complete(Unit)) {
                if (pendingDetach === detach) pendingDetach = null
                val elapsed = (host.elapsedRealtime() - startedAt).coerceAtLeast(0L)
                Timber.i("ScreenSaver: detached (%s, %dms)", reason, elapsed)
            }
        }

        var unregisterDetach: (() -> Unit)? = null
        if (attached) {
            unregisterDetach = host.doOnWindowDetached(view) {
                // 早于 mWindowSession.remove()，再 post 一次等 remove RPC 返回
                if (!host.postOnMainQueue { completeDetach("window_detached") }) {
                    completeDetach("window_detached_no_post")
                }
            }
        }

        try {
            runCatching { host.onHidden() }
                .onFailure { Timber.w(it, "ScreenSaver: lifecycle teardown failed") }
            runCatching { host.resetWindowParams(view) }
                .onFailure { Timber.w(it, "ScreenSaver: reset layout params before remove failed") }
            host.removeView(view)
            if (!attached) {
                // 首帧前未 attach 不会触发 detach 回调，同步 post 排在 MSG_DIE 后
                if (!host.postOnMainQueue { completeDetach("not_attached_post") }) {
                    completeDetach("not_attached_immediate")
                }
            }
        } catch (e: Exception) {
            unregisterDetach?.invoke()
            Timber.e(e, "Failed to hide screen saver overlay")
            completeDetach("remove_failed")
        } finally {
            _showing.value = false
        }

        return detach
    }

    companion object {
        internal const val DETACH_TIMEOUT_MS = 500L
    }
}
