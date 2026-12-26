package com.aliothmoon.maafw.remote.internal

import android.graphics.Rect
import android.hardware.display.VirtualDisplay
import android.os.IBinder
import android.view.Display
import android.view.Surface
import com.aliothmoon.maafw.bridge.NativeBridgeLib
import com.aliothmoon.maafw.constant.DefaultDisplayConfig
import com.aliothmoon.maafw.constant.DefaultDisplayConfig.VD_NAME
import com.aliothmoon.maafw.third.DisplayInfo
import com.aliothmoon.maafw.third.Ln
import com.aliothmoon.maafw.third.wrappers.ServiceManager
import com.aliothmoon.maafw.third.wrappers.SurfaceControl
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicInteger
import java.util.concurrent.atomic.AtomicReference

object PrimaryDisplayManager {

    private const val STATE_IDLE = 0
    private const val STATE_CAPTURING = 1

    private val state = AtomicInteger(STATE_IDLE)
    private val display = AtomicReference<IBinder?>()
    private val virtualDisplay = AtomicReference<VirtualDisplay?>()
    private val captureSurface = AtomicReference<Surface?>()
    private val setup = AtomicBoolean(false)

    const val DISPLAY_ID = Display.DEFAULT_DISPLAY

    private val displayInfo = AtomicReference<DisplayInfo>()


    private fun getDisplayInfo(): DisplayInfo {
        return ServiceManager.getDisplayManager().getDisplayInfo(DISPLAY_ID)
    }

    private val listenerHandler by lazy {
        FrameCaptureHelper.createCaptureHandler("DisplayListener")
    }


    // 在监听线程上来，与 binder 线程的起停抢同一份 capturer
    private fun onDisplayChange(displayId: Int): Unit = synchronized(DisplayLifecycle.lock) {
        if (displayId != DISPLAY_ID) {
            return
        }
        val info = getDisplayInfo()
        val oldInfo = displayInfo.get()
        if (info.size() != oldInfo?.size()) {
            Ln.i("Display changed: ${oldInfo?.size()} -> ${info.size()}, triggering restart")
            displayInfo.set(info)
            restart()
        }
    }

    private fun setup() {
        ServiceManager.getDisplayManager().registerDisplayListener({
            onDisplayChange(it)
        }, listenerHandler)
        onDisplayChange(DISPLAY_ID)
    }

    fun start(): Int = synchronized(DisplayLifecycle.lock) {
        if (!setup.get()) {
            setup()
            setup.set(true)
        }
        if (!state.compareAndSet(STATE_IDLE, STATE_CAPTURING)) {
            Ln.w("start: already capturing")
            return DISPLAY_ID
        }
        startInternal()
    }

    fun stop(): Unit = synchronized(DisplayLifecycle.lock) {
        if (!state.compareAndSet(STATE_CAPTURING, STATE_IDLE)) {
            return
        }
        releaseResources()
    }

    fun restart(): Unit = synchronized(DisplayLifecycle.lock) {
        if (state.get() != STATE_CAPTURING) {
            return
        }
        releaseResources()
        startInternal()
    }

    private fun startInternal(): Int {
        try {
            val info = displayInfo.get()
            val width = info.size().width()
            val height = info.size().height()
            val surface = NativeBridgeLib.setupNativeCapturer(width, height)
            if (surface == null) {
                Ln.e("PrimaryDisplayManager start failed: setupNativeCapturer returned null")
                releaseResources()
                state.set(STATE_IDLE)
                return DefaultDisplayConfig.DISPLAY_NONE
            }
            captureSurface.getAndSet(surface)?.release()
            createVirtualDisplay(surface, info)
            return DISPLAY_ID
        } catch (t: Throwable) {
            Ln.e("PrimaryDisplayManager start failed", t)
            // 同虚拟屏：capturer 先于建屏分配，建屏失败要撤并回 DISPLAY_NONE
            runCatching { releaseResources() }.onFailure { Ln.e("release after failed start failed", it) }
            state.set(STATE_IDLE)
            return DefaultDisplayConfig.DISPLAY_NONE
        }
    }

    /**
     * 采集中的主屏尺寸；未开始采集时为 null
     *
     * screen_resolution 必须与帧缓冲逐像素一致，而帧缓冲是按这里的 [DisplayInfo] 建的：
     * app 侧自己读 `Resources` 算不出同一个数（挖孔、旋转与 overscan 各有偏差），
     * 所以主屏模式下由本对象供数，不接受 payload 里的值
     */
    fun getCaptureSize(): Pair<Int, Int>? {
        if (state.get() != STATE_CAPTURING) return null
        val size = displayInfo.get()?.size() ?: return null
        return size.width() to size.height()
    }

    private fun releaseResources() {
        runCatching { virtualDisplay.getAndSet(null)?.release() }
        runCatching { display.getAndSet(null)?.let { SurfaceControl.destroyDisplay(it) } }
        runCatching { captureSurface.getAndSet(null)?.release() }
        NativeBridgeLib.releaseNativeCapturer()
    }

    private fun createVirtualDisplay(surface: Surface, displayInfo: DisplayInfo) {
        val width = displayInfo.size().width()
        val height = displayInfo.size().height()
        try {
            val vd = ServiceManager.getDisplayManager()
                .createVirtualDisplay(
                    VD_NAME,
                    width,
                    height,
                    DISPLAY_ID,
                    surface
                )
            virtualDisplay.set(vd)
            Ln.d("Display: using DisplayManager API")
        } catch (displayManagerException: Exception) {
            try {
                val vd = createDisplay()
                display.set(vd)

                val deviceSize = displayInfo.size()
                val layerStack = displayInfo.layerStack()
                val rect = deviceSize.toRect()
                setDisplaySurface(vd, surface, rect, rect, layerStack)
                Ln.d("Display: using SurfaceControl API")
            } catch (surfaceControlException: Exception) {
                Ln.e("Could not create display using DisplayManager", displayManagerException)
                Ln.e("Could not create display using SurfaceControl", surfaceControlException)
                throw AssertionError("Could not create display")
            }
        }
    }

    private fun createDisplay(): IBinder {
        // Since Android 12 (preview), secure displays could not be created with shell permissions anymore.
        // On Android 12 preview, SDK_INT is still R (not S), but CODENAME is "S".
//        val secure =
//            Build.VERSION.SDK_INT < AndroidVersions.API_30_ANDROID_11 || (Build.VERSION.SDK_INT == AndroidVersions.API_30_ANDROID_11
//                    && "S" != Build.VERSION.CODENAME)
        return SurfaceControl.createDisplay(VD_NAME, false)
    }

    private fun setDisplaySurface(
        display: IBinder?,
        surface: Surface?,
        deviceRect: Rect?,
        displayRect: Rect?,
        layerStack: Int
    ) {
        SurfaceControl.openTransaction()
        try {
            SurfaceControl.setDisplaySurface(display, surface)
            SurfaceControl.setDisplayProjection(display, 0, deviceRect, displayRect)
            SurfaceControl.setDisplayLayerStack(display, layerStack)
        } finally {
            SurfaceControl.closeTransaction()
        }
    }
}
