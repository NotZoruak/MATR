package com.aliothmoon.maafw.service

import android.accessibilityservice.AccessibilityService
import android.accessibilityservice.AccessibilityServiceInfo
import android.os.Handler
import android.os.Looper
import android.view.KeyEvent
import android.view.accessibility.AccessibilityEvent
import com.aliothmoon.maafw.BuildConfig
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import timber.log.Timber
import java.util.concurrent.atomic.AtomicReference
import kotlin.math.abs

/**
 * 两件事：
 * - 前台模式下同时按音量 ± 唤起控制面板。前台模式把屏幕让给了目标应用，没有这条快捷键
 *   就只剩悬浮球一条路，而悬浮球会挡住画面
 * - InputText 里按键打不出来的文本经 [AccessibilityTextWriter] 写进输入框
 *
 * 服务本身不认识执行状态，收到组合键就调 [onVolumeUpDownPressed]，由
 * [com.aliothmoon.maafw.overlay.OverlayController] 决定做什么
 */
class AccessibilityHelperService : AccessibilityService() {

    private var volumeUpPressTime = 0L
    private var volumeDownPressTime = 0L

    /** 一次组合按下只触发一次；两个键都抬起才复位 */
    private var triggered = false

    override fun onServiceConnected() {
        super.onServiceConnected()
        instance = this
        // 连上之前就可能已经装了监听，按当前状态补一次
        applyKeyFiltering()
        _isConnected.value = true
        Timber.d("Accessibility service connected")
    }

    override fun onAccessibilityEvent(event: AccessibilityEvent?) = Unit

    override fun onInterrupt() = Unit

    override fun onKeyEvent(event: KeyEvent): Boolean {
        // 没人监听就原样放行，别把音量键吞了
        if (onVolumeUpDownPressed.get() == null) return super.onKeyEvent(event)

        when (event.keyCode) {
            KeyEvent.KEYCODE_VOLUME_UP -> when (event.action) {
                KeyEvent.ACTION_DOWN -> if (recordAndCheck { volumeUpPressTime = it }) return true
                KeyEvent.ACTION_UP -> reset { volumeUpPressTime = 0L }
            }

            KeyEvent.KEYCODE_VOLUME_DOWN -> when (event.action) {
                KeyEvent.ACTION_DOWN -> if (recordAndCheck { volumeDownPressTime = it }) return true
                KeyEvent.ACTION_UP -> reset { volumeDownPressTime = 0L }
            }
        }
        return super.onKeyEvent(event)
    }

    /**
     * 只在有人监听组合键时才让系统把按键先交给本服务；没人监听时按键根本不经过这里
     *
     * 常开的话，服务一启用所有物理按键都要先绕本服务一圈，哪怕最后原样放行
     */
    private fun applyKeyFiltering() {
        val wanted = onVolumeUpDownPressed.get() != null
        if (!wanted) resetCombo()
        val info = serviceInfo ?: return
        val filtering = info.flags and AccessibilityServiceInfo.FLAG_REQUEST_FILTER_KEY_EVENTS != 0
        if (filtering == wanted) return
        info.flags = if (wanted) {
            info.flags or AccessibilityServiceInfo.FLAG_REQUEST_FILTER_KEY_EVENTS
        } else {
            info.flags and AccessibilityServiceInfo.FLAG_REQUEST_FILTER_KEY_EVENTS.inv()
        }
        serviceInfo = info
        Timber.d("Key event filtering %s", if (wanted) "on" else "off")
    }

    /** 过滤关掉时半截的组合状态不能留到下次打开 */
    private fun resetCombo() {
        volumeUpPressTime = 0L
        volumeDownPressTime = 0L
        triggered = false
    }

    private inline fun recordAndCheck(record: (Long) -> Unit): Boolean {
        record(System.currentTimeMillis())
        return checkSimultaneousPress()
    }

    private inline fun reset(clear: () -> Unit) {
        clear()
        triggered = false
    }

    /**
     * 两键按下时间差在容差内即算组合键
     *
     * 触发后一直返回 true 直到抬起：不然长按期间的重复事件会漏给系统，音量条会弹出来
     */
    private fun checkSimultaneousPress(): Boolean {
        if (triggered) return true
        if (volumeUpPressTime <= 0L || volumeDownPressTime <= 0L) return false
        if (abs(volumeUpPressTime - volumeDownPressTime) >= SIMULTANEOUS_PRESS_THRESHOLD_MS) return false

        Timber.d("Volume up/down combo triggered")
        triggered = true
        onVolumeUpDownPressed.get()?.invoke()
        return true
    }

    override fun onDestroy() {
        super.onDestroy()
        instance = null
        _isConnected.value = false
        Timber.d("Accessibility service disconnected")
    }

    companion object {
        private const val SIMULTANEOUS_PRESS_THRESHOLD_MS = 300L

        /**
         * 写进 `Settings.Secure.ENABLED_ACCESSIBILITY_SERVICES` 的组件名，代授时要用
         * 按 `ComponentName.flattenToShortString` 规则生成：包名与类包名相同时用前导点简写，
         * 带 `.dev` 或 profile 包名后缀时必须保留完整类名，否则系统会去展开一个不存在的类
         */
        fun serviceId(packageName: String): String {
            val cls = AccessibilityHelperService::class.java.name
            val shortCls = if (cls.startsWith("$packageName.")) cls.substring(packageName.length) else cls
            return "$packageName/$shortCls"
        }

        val SERVICE_ID: String = serviceId(BuildConfig.APPLICATION_ID)

        @Volatile
        var instance: AccessibilityHelperService? = null
            private set

        private val onVolumeUpDownPressed = AtomicReference<(() -> Unit)?>()

        private val mainHandler by lazy { Handler(Looper.getMainLooper()) }

        /**
         * 由 OverlayController 装卸；null 表示当前不需要拦截，按键过滤随之关掉
         *
         * 切到主线程改 serviceInfo：组合键状态只在主线程的 onKeyEvent 里读写
         */
        fun setVolumeComboListener(listener: (() -> Unit)?) {
            onVolumeUpDownPressed.set(listener)
            mainHandler.post { instance?.applyKeyFiltering() }
        }

        private val _isConnected = MutableStateFlow(false)

        /** 代授之后要等它变 true 才算真连上，系统绑定是异步的 */
        val isConnected: StateFlow<Boolean> = _isConnected.asStateFlow()
    }
}
