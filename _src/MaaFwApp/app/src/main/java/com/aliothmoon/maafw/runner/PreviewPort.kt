package com.aliothmoon.maafw.runner

import android.os.SystemClock
import android.view.MotionEvent
import android.view.Surface
import com.aliothmoon.maafw.ITextInputSink
import com.aliothmoon.maafw.ITouchEventCallback
import com.aliothmoon.maafw.MaaDispatchers
import com.aliothmoon.maafw.RemoteService
import com.aliothmoon.maafw.constant.DefaultDisplayConfig
import com.aliothmoon.maafw.constant.TextInputResult
import com.aliothmoon.maafw.constant.VirtualDisplayStatus
import com.aliothmoon.maafw.i18n.UiText
import com.aliothmoon.maafw.privileged.PrivilegedServicePort
import com.aliothmoon.maafw.privileged.PrivilegedServiceState
import com.aliothmoon.maafw.service.textInputFailureMessage
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import timber.log.Timber
import java.util.concurrent.atomic.AtomicLong
import java.util.concurrent.atomic.AtomicReference

/** 与特权侧 `TouchPointerSequence.MAX_CONTACTS` 同值；校验在那边做，这里只是不把依赖伸进 bridge */
const val MAX_PREVIEW_CONTACTS = 16

/**
 * 预览上的一次触点，坐标在虚拟屏坐标系
 *
 * [action] 只取 DOWN / MOVE / UP：POINTER_DOWN / POINTER_UP 折进前两者，第几根手指看 [contact]
 */
data class PreviewTouchMarker(
    val id: Long,
    val x: Int,
    val y: Int,
    val action: Int,
    val contact: Int,
    val createdAtMs: Long,
) {
    companion object {
        /** 双指时每根手指的轨迹长度与单指持平 */
        const val MAX_ACTIVE_MARKERS = 16
        const val TTL_MS = 600L
        const val CLEANUP_INTERVAL_MS = 100L
    }
}

/**
 * 虚拟屏预览的接线口：UI 交出 SurfaceView 的 Surface，由实现方递给特权进程
 * UI 不直接持有 RemoteService（docs/android-ui-contract.md）
 */
interface PreviewPort {
    /** 注入到虚拟屏的触点，供预览叠加显示；纯视觉信号，不进 SessionUiState */
    val markers: StateFlow<List<PreviewTouchMarker>>

    /** 变了就得换一块 Surface 再 [attachSurface]：手上这块交给过别的特权进程，不能再用 */
    val surfaceEpoch: StateFlow<Int>

    /** 当前后台虚拟屏是否具备独立焦点，决定全屏预览是否展示文本输入入口 */
    val canInjectInput: StateFlow<Boolean>

    fun attachSurface(surface: Surface)
    fun detachSurface()
    fun setMinIntervalMs(intervalMs: Int)

    /** 界面在前台时置 true：停投期间空闲的虚拟屏照样续命 */
    fun setHeld(held: Boolean)

    /** 进入全屏或预览状态变化时刷新独立焦点能力 */
    suspend fun refreshInputCapability(): Boolean

    /** 打开全屏输入栏时补注册无障碍文本输入回调，覆盖无执行中任务的空闲预览 */
    suspend fun prepareTextInput()

    /** 手动发送文本到后台虚拟屏：成功返回 null，失败返回可直接提示用户的 UiText */
    suspend fun injectText(text: String): UiText?

    /** 手动发送功能键（退格 / 回车 / 返回等），返回是否送达 */
    suspend fun sendKey(keyCode: Int): Boolean

    /**
     * 用户在预览上的手动操作，坐标已换算到虚拟屏坐标系
     * 与 MaaFramework 注入的是同一条 InputControlUtils 通路，会走同一份触点回调
     *
     * [contact] 是 0..15 的手指槽位，由 UI 侧按 Compose PointerId 分配
     */
    fun touchDown(x: Int, y: Int, contact: Int)
    fun touchMove(x: Int, y: Int, contact: Int)
    fun touchUp(x: Int, y: Int, contact: Int)

    companion object {
        const val DEFAULT_MIN_INTERVAL_MS = 16
        const val PIP_MIN_INTERVAL_MS = 50
    }
}

/**
 * Surface 通常在 Start 之前就绪，那时特权进程还没绑定，因此这里缓存最后一个 Surface，连上时补发；
 * 不补发的话预览会一直是黑的
 *
 * 补发只发给第一个拿到它的特权进程。换了一个进程（重载服务、binder 死后重连）就不能再发同一块：
 * SurfaceView 的缓冲队列认不出 producer 进程死了，上一个进程的 EGL 连接会一直占着它，
 * 新进程 `eglCreateWindowSurface` 报 already connected，预览从此不动。这时改为推进 [surfaceEpoch] 让 UI 换一块
 *
 * 触点回调与 Surface 同生共死：没有预览面时特权进程不必跨进程发这些事件。
 * [touchPreviewEnabled] 关着时同样不注册——一次滑动能连发几十条 oneway 调用，
 * 用户不看触点就不该让它们跨进程
 */
class RemotePreviewPort(
    private val scope: CoroutineScope,
    private val servicePort: PrivilegedServicePort,
    private val touchPreviewEnabled: StateFlow<Boolean>,
    private val textInputSink: () -> ITextInputSink? = { null },
) : PreviewPort {

    private val current = AtomicReference<Surface?>(null)

    /** [current] 交给过的特权进程；按代理对象认，每次连上都是新的 */
    private var handedTo: RemoteService? = null
    @Volatile
    private var held = false
    private var minIntervalMs: Int = PreviewPort.DEFAULT_MIN_INTERVAL_MS
    private var intervalSyncedTo: RemoteService? = null
    private var intervalSyncedValue: Int = -1
    private val inputMutex = Mutex()

    private val _surfaceEpoch = MutableStateFlow(0)
    override val surfaceEpoch: StateFlow<Int> = _surfaceEpoch.asStateFlow()

    private val _canInjectInput = MutableStateFlow(false)
    override val canInjectInput: StateFlow<Boolean> = _canInjectInput.asStateFlow()

    private val markerId = AtomicLong(0L)
    private var cleanupJob: Job? = null

    private val _markers = MutableStateFlow<List<PreviewTouchMarker>>(emptyList())
    override val markers: StateFlow<List<PreviewTouchMarker>> = _markers.asStateFlow()

    private val touchCallback = object : ITouchEventCallback.Stub() {
        override fun onCallback(x: Int, y: Int, type: Int, contact: Int) {
            val action = when (type) {
                MotionEvent.ACTION_DOWN, MotionEvent.ACTION_MOVE, MotionEvent.ACTION_UP -> type
                MotionEvent.ACTION_POINTER_DOWN -> MotionEvent.ACTION_DOWN
                MotionEvent.ACTION_POINTER_UP -> MotionEvent.ACTION_UP
                else -> return
            }
            appendMarker(
                PreviewTouchMarker(
                    id = markerId.incrementAndGet(),
                    x = x,
                    y = y,
                    action = action,
                    contact = contact,
                    createdAtMs = SystemClock.elapsedRealtime(),
                ),
            )
        }
    }

    init {
        scope.launch {
            servicePort.serviceState.collect { state ->
                if (state == PrivilegedServiceState.Connected) {
                    pushMinInterval()
                    pushHeld()
                    push(current.get())
                } else {
                    _canInjectInput.value = false
                }
            }
        }
        // 开关是运行期改的，改完当场生效；关掉时顺手清空已画上去的触点，
        // 否则最后几个会在预览上停到 TTL 到期
        scope.launch {
            touchPreviewEnabled.collect { enabled ->
                pushTouchCallback()
                if (!enabled) clearMarkers()
            }
        }
    }

    override fun attachSurface(surface: Surface) {
        synchronized(this) {
            if (current.getAndSet(surface) !== surface) handedTo = null
        }
        push(surface)
    }

    override fun detachSurface() {
        synchronized(this) {
            current.set(null)
            handedTo = null
        }
        push(null)
        clearMarkers()
    }

    override fun setMinIntervalMs(intervalMs: Int) {
        val clamped = intervalMs.coerceAtLeast(PreviewPort.DEFAULT_MIN_INTERVAL_MS)
        synchronized(this) {
            minIntervalMs = clamped
        }
        pushMinInterval()
    }

    override fun setHeld(held: Boolean) {
        this.held = held
        pushHeld()
    }

    private fun pushHeld() {
        val service = servicePort.serviceOrNull() ?: return
        runCatching { service.setPreviewHeld(held) }.onFailure { Timber.w(it, "setPreviewHeld failed") }
    }

    private fun pushMinInterval() {
        val service = servicePort.serviceOrNull() ?: return
        val interval = synchronized(this) {
            if (intervalSyncedTo === service && intervalSyncedValue == minIntervalMs) return
            intervalSyncedTo = service
            intervalSyncedValue = minIntervalMs
            minIntervalMs
        }
        runCatching { service.setPreviewMinIntervalMs(interval) }
            .onFailure {
                synchronized(this) {
                    if (intervalSyncedTo === service) intervalSyncedValue = -1
                }
                Timber.w(it, "setPreviewMinIntervalMs failed")
            }
    }

    override fun touchDown(x: Int, y: Int, contact: Int) = withService { it.touchDown(x, y, contact) }

    override fun touchMove(x: Int, y: Int, contact: Int) = withService { it.touchMove(x, y, contact) }

    override fun touchUp(x: Int, y: Int, contact: Int) = withService { it.touchUp(x, y, contact) }

    override suspend fun refreshInputCapability(): Boolean = withContext(MaaDispatchers.IO) {
        val service = servicePort.serviceOrNull()
        val capable = if (service == null) {
            false
        } else {
            runCatching { VirtualDisplayStatus.fromWireJson(service.virtualDisplayStatusJson) }
                .onFailure { Timber.w(it, "query virtualDisplayStatusJson failed") }
                .getOrNull()
                ?.let { it.displayId != DefaultDisplayConfig.DISPLAY_NONE && it.hasOwnFocus }
                ?: false
        }
        _canInjectInput.value = capable
        capable
    }

    override suspend fun prepareTextInput() {
        withContext(MaaDispatchers.IO) {
            val service = servicePort.serviceOrNull() ?: return@withContext
            val sink = textInputSink() ?: return@withContext
            runCatching { service.setTextInputSink(sink) }
                .onFailure { Timber.w(it, "setTextInputSink for preview failed") }
        }
    }

    override suspend fun injectText(text: String): UiText? = inputMutex.withLock {
        if (text.isEmpty()) return@withLock null
        val result = withContext(MaaDispatchers.IO) {
            val service = servicePort.serviceOrNull() ?: return@withContext TextInputResult.IPC_FAILED
            textInputSink()?.let { sink ->
                runCatching { service.setTextInputSink(sink) }
                    .onFailure { Timber.w(it, "register text input sink before injectText failed") }
            }
            runCatching { service.injectText(text) }
                .onFailure { Timber.w(it, "injectText failed") }
                .getOrDefault(TextInputResult.IPC_FAILED)
        }
        if (result == TextInputResult.NO_DISPLAY || result == TextInputResult.IPC_FAILED) {
            refreshInputCapability()
        }
        textInputFailureMessage(result, targetPackage = "")
    }

    override suspend fun sendKey(keyCode: Int): Boolean = inputMutex.withLock {
        val ok = withContext(MaaDispatchers.IO) {
            val service = servicePort.serviceOrNull() ?: return@withContext false
            runCatching { service.sendKey(keyCode) }
                .onFailure { Timber.w(it, "sendKey(%d) failed", keyCode) }
                .getOrDefault(false)
        }
        if (!ok) refreshInputCapability()
        ok
    }

    /** 手动触摸是 oneway，发不出去就算了；预览本来就是尽力而为 */
    private inline fun withService(action: (RemoteService) -> Unit) {
        val service = servicePort.serviceOrNull() ?: return
        runCatching { action(service) }.onFailure { Timber.w(it, "Preview touch failed") }
    }

    /** 未绑定时静默跳过：连上时 init 里的 collect 会补发 */
    private fun push(surface: Surface?) {
        val service = servicePort.serviceOrNull() ?: return
        synchronized(this) {
            if (surface != null) {
                val previous = handedTo
                if (previous != null && previous !== service) {
                    _surfaceEpoch.update { it + 1 }
                    return
                }
                // 调用失败也记：对面可能已经连上了这块 Surface，宁可多换一块
                handedTo = service
            }
        }
        runCatching {
            service.setMonitorSurface(surface)
            service.setTouchCallback(callbackFor(surface))
        }.onFailure { Timber.w(it, "setMonitorSurface failed") }
    }

    /** 只动触点回调，不碰 Surface：开关切换时画面不该跟着重置 */
    private fun pushTouchCallback() {
        val service = servicePort.serviceOrNull() ?: return
        runCatching { service.setTouchCallback(callbackFor(current.get())) }
            .onFailure { Timber.w(it, "setTouchCallback failed") }
    }

    private fun callbackFor(surface: Surface?): ITouchEventCallback? =
        if (surface != null && touchPreviewEnabled.value) touchCallback else null

    private fun clearMarkers() {
        cleanupJob?.cancel()
        cleanupJob = null
        _markers.value = emptyList()
    }

    /** 只留最近 [PreviewTouchMarker.MAX_ACTIVE_MARKERS] 个：滑动会连发几十个触点 */
    private fun appendMarker(marker: PreviewTouchMarker) {
        _markers.update { current ->
            val start = (current.size - PreviewTouchMarker.MAX_ACTIVE_MARKERS + 1).coerceAtLeast(0)
            current.subList(start, current.size) + marker
        }
        ensureCleanupJob()
    }

    /** 过期标记靠这个循环清；清空即退出，不常驻 */
    private fun ensureCleanupJob() {
        if (cleanupJob?.isActive == true) return
        cleanupJob = scope.launch {
            while (true) {
                delay(PreviewTouchMarker.CLEANUP_INTERVAL_MS)
                val cutoff = SystemClock.elapsedRealtime() - PreviewTouchMarker.TTL_MS
                _markers.update { list -> list.filter { it.createdAtMs > cutoff } }
                if (_markers.value.isEmpty()) break
            }
        }
    }
}
