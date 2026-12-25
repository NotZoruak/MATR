package com.aliothmoon.maafw.remote.internal

import android.os.Binder
import android.os.PowerManager as OsPowerManager
import android.os.SystemClock
import android.view.Display
import android.view.KeyEvent
import com.aliothmoon.maafw.bridge.InputControlUtils
import com.aliothmoon.maafw.bridge.InputVerifierDump
import com.aliothmoon.maafw.constant.WakeUnlockResult
import com.aliothmoon.maafw.domain.UnlockGesture
import com.aliothmoon.maafw.remote.internal.ScreenPowerAttempts.SleepAction
import com.aliothmoon.maafw.remote.internal.ScreenPowerAttempts.WakeAction
import com.aliothmoon.maafw.remote.internal.WakeUnlockController.LOCK_SETTLE_MS
import com.aliothmoon.maafw.remote.internal.WakeUnlockController.lockAndSleep
import com.aliothmoon.maafw.remote.internal.WakeUnlockController.unlock
import com.aliothmoon.maafw.third.FakeContext
import com.aliothmoon.maafw.third.Ln
import com.aliothmoon.maafw.third.wrappers.DisplayManager
import com.aliothmoon.maafw.third.wrappers.PowerManager
import com.aliothmoon.maafw.third.wrappers.ServiceManager
import com.aliothmoon.maafw.third.wrappers.WindowManager
import com.aliothmoon.maafw.util.RomInfo

/** 唤醒/解锁/锁屏；提权进程内完成，凭证支持纯数字 PIN 与录制手势 */
object WakeUnlockController {

    private const val TAG = "WakeUnlock"

    private const val SCREEN_ON_TIMEOUT_MS = 5_000L
    private const val DISPLAY_ON_TIMEOUT_MS = 2_000L
    private const val DISPLAY_ON_POLL_MS = 50L
    private const val KEY_WAKE_TIMEOUT_MS = 2_000L
    private const val KEYGUARD_GONE_TIMEOUT_MS = 5_000L

    /** 息屏/AOD 刚切到 Display.STATE_ON 时再让 Keyguard 稳一下，避免 dismissKeyguard 在过渡期被吞 */
    private const val POST_WAKE_DISMISS_DELAY_MS = 300L

    /** bouncer 就绪基线：亮屏热机 1.2s，息屏/Doze 冷唤醒 2.0s */
    private const val BOUNCER_SETTLE_MS = 1_200L
    private const val COLD_BOUNCER_SETTLE_MS = 2_000L

    /** 限制稳定等待，避免拉长定时任务启动耗时 */
    private const val BOUNCER_SETTLE_MAX_MS = 5_000L
    private const val DIGIT_GAP_MS = 50L

    /** PIN 注入补足到固定时长，trace 与运行日志的耗时推不出位数；常见位数都在预算内 */
    private const val PIN_INJECT_BUDGET_MS = 1_000L

    /** 手势回放前等锁屏首屏稳定；冷唤醒需留足动画与触摸就绪窗口，ColorOS 17 长时间息屏后 1.8s 内回放常解不开 */
    private const val GESTURE_SETTLE_MS = 800L
    private const val COLD_GESTURE_SETTLE_MS = 2_400L
    private const val GESTURE_SETTLE_MAX_MS = 3_000L

    /** 测试：上锁/息屏后等待系统稳定再解锁 */
    private const val LOCK_SETTLE_MS = 500L
    private const val SCREEN_OFF_TIMEOUT_MS = 3_000L

    private const val DEFAULT_WAKE_DETAILS = "maafw:wake"

    /** MIUI/HyperOS 的 BaseMiuiPhoneWindowManager 跳过 MiuiScreenOnProximityLock 的白名单标识 */
    private const val XIAOMI_SKIP_PROXIMITY_WAKE_DETAILS = "android.policy:FINGERPRINT"

    /** 时钟误差余量 */
    private const val CREDENTIAL_CHECK_MARGIN_MS = 200L
    private const val SUCCESS_CREDENTIAL_CHECK_TIMEOUT_MS = 500L

    /** 手势成功的 99% 以上在此之前就解开，dump 占用 SystemUI 也影响不到它们 */
    private const val STILL_LOCKED_SAMPLE_MS = 2_000L

    /** 叠上长手势也不逼近 IPC 超时 */
    private const val FAILURE_FORENSICS_TIMEOUT_MS = 1_800L

    /** 自测整段的 CPU 锁上限：上锁、息屏、亮屏、settle、输入、确认各步超时加起来也到不了 */
    private const val TEST_CPU_LOCK_MS = 60_000L
    private const val CPU_LOCK_TAG = "MaaFw:wake-unlock"

    /** 主屏的手指可能正按着，等它抬起；回放前后仍会整体 CANCEL 一次 */
    private const val CONTACTS_IDLE_TIMEOUT_MS = 1_000L

    /** 当前这次解锁的 trace；嵌套调用（自测里再解锁）沿用外层那份 */
    private val active = ThreadLocal<WakeTrace?>()

    /** 收尾后在 finally 发布，取时才拼文本 */
    @Volatile
    private var last: WakeTrace? = null

    /**
     * 最近一次解锁（含自测）的步骤与耗时，App 解锁失败时取走写进运行日志
     * @param sinceElapsedMs App 发起解锁时的 elapsedRealtime；更早开始的不算，免得把别次的过程记到这次头上
     */
    fun lastTrace(sinceElapsedMs: Long): String =
        last?.takeIf { it.startMs >= sinceElapsedMs }?.render().orEmpty()

    /** 嵌套调用（自测里再解锁）沿用外层那份，外层收尾时再发布给 [last] */
    private inline fun <T> traced(begin: String, block: (WakeTrace) -> T): T {
        val existing = active.get()
        if (existing != null) return block(existing)
        val trace = WakeTrace()
        active.set(trace)
        try {
            trace.note(begin)
            return block(trace).also { trace.note("result=$it") }
        } finally {
            last = trace
            active.remove()
        }
    }

    private fun logI(msg: String) {
        val trace = active.get()
        if (trace != null) trace.i(msg) else Ln.i("$TAG: $msg")
    }

    private fun logW(msg: String) {
        val trace = active.get()
        if (trace != null) trace.w(msg) else Ln.w("$TAG: $msg")
    }

    /**
     * 设置页自测：先 [lockAndSleep]，等待 [LOCK_SETTLE_MS] 后再 [unlock]
     * 整段在提权进程内完成，避免息屏后 App 侧协程被挂起
     */
    fun testUnlock(credential: String): Int = traced("test unlock, ${credentialKind(credential)}") { trace ->
        keepCpuAwake(TEST_CPU_LOCK_MS) {
            val lockCode = lockAndSleep(trace = trace)
            if (lockCode != WakeUnlockResult.OK) return@keepCpuAwake lockCode
            trace.i("locked for test, settle ${LOCK_SETTLE_MS}ms")
            Thread.sleep(LOCK_SETTLE_MS)
            doUnlock(credential, trace)
        }
    }

    /** 设置页自测：手势版 */
    fun testUnlockGesture(gestureJson: String): Int = traced("test unlock, gesture") { trace ->
        keepCpuAwake(TEST_CPU_LOCK_MS) {
            val lockCode = lockAndSleep(trace = trace)
            if (lockCode != WakeUnlockResult.OK) return@keepCpuAwake lockCode
            trace.i("locked for gesture test, settle ${LOCK_SETTLE_MS}ms")
            Thread.sleep(LOCK_SETTLE_MS)
            doUnlockWithGesture(gestureJson, trace)
        }
    }

    /**
     * 息屏后 CPU 一睡 Thread.sleep 就停住；自测从设置页发起，App 侧没有定时那把锁兜着，提权进程自己持一把
     * 拿不到就照旧跑，限时兜底漏放
     */
    internal inline fun <T> keepCpuAwake(timeoutMs: Long, block: () -> T): T {
        val lock = acquireCpuLock(timeoutMs)
        try {
            return block()
        } finally {
            lock?.let { if (it.isHeld) runCatching { it.release() } }
        }
    }

    internal fun acquireCpuLock(timeoutMs: Long): OsPowerManager.WakeLock? = runCatching {
        val pm = FakeContext.get().getSystemService(OsPowerManager::class.java)
            ?: return@runCatching null
        pm.newWakeLock(OsPowerManager.PARTIAL_WAKE_LOCK, CPU_LOCK_TAG).apply {
            setReferenceCounted(false)
            acquire(timeoutMs)
        }
    }.getOrElse {
        logW("cannot hold cpu wakelock: $it")
        null
    }

    /**
     * lockNow 上锁并 goToSleep 息屏
     * @param isCancelled 录制被取消后不再息屏；lockNow 已经发出去，上锁本身收不回
     */
    fun lockAndSleep(isCancelled: () -> Boolean = { false }): Int =
        lockAndSleep(isCancelled = isCancelled, trace = active.get())

    private fun lockAndSleep(isCancelled: () -> Boolean = { false }, trace: WakeTrace?): Int {
        fun info(msg: String) = if (trace != null) trace.i(msg) else Ln.i("$TAG: $msg")
        fun warn(msg: String) = if (trace != null) trace.w(msg) else Ln.w("$TAG: $msg")

        val pm = ServiceManager.getPowerManager()
        val wm = ServiceManager.getWindowManager()

        if (!wm.lockNow()) {
            warn("lockNow unavailable")
            return WakeUnlockResult.UNSUPPORTED
        }
        val keyguardUp = pollUntil(KEYGUARD_GONE_TIMEOUT_MS) {
            isCancelled() || wm.isKeyguardLocked == true
        }
        if (isCancelled()) {
            info("cancelled after lockNow, leave screen on")
            return WakeUnlockResult.RECORD_CANCELLED
        }
        if (!keyguardUp) {
            // 锁屏方式为「无」时 lockNow 后 keyguard 永不出现；滑动/密码锁屏均会出现，
            // 超时且非 secure 即视为未设置锁屏，此时也无需息屏验证
            if (wm.isKeyguardSecure(0) != true) {
                info("keyguard never appeared and not secure — no lock screen configured")
                return WakeUnlockResult.NO_KEYGUARD
            }
            warn("keyguard did not lock after lockNow")
            return WakeUnlockResult.LOCK_FAILED
        }

        val off = ensureScreenOff(pm, isCancelled, ::warn)
        if (isCancelled()) {
            info("cancelled while turning screen off")
            return WakeUnlockResult.RECORD_CANCELLED
        }
        if (!off) {
            warn("screen still on after sleep attempts (keyguard already locked)")
        } else {
            info("screen locked and off")
        }
        return WakeUnlockResult.OK
    }

    internal fun wakeDetailsFor(isXiaomi: Boolean = RomInfo.isXiaomi): String =
        if (isXiaomi) XIAOMI_SKIP_PROXIMITY_WAKE_DETAILS else DEFAULT_WAKE_DETAILS

    internal fun bouncerSettleMs(wakeCostMs: Long, coldWake: Boolean = false): Long {
        val base = if (coldWake) COLD_BOUNCER_SETTLE_MS else BOUNCER_SETTLE_MS
        return (base + wakeCostMs * 2).coerceAtMost(BOUNCER_SETTLE_MAX_MS)
    }

    internal fun gestureSettleMs(wakeCostMs: Long, coldWake: Boolean = false): Long {
        val base = if (coldWake) COLD_GESTURE_SETTLE_MS else GESTURE_SETTLE_MS
        return (base + if (coldWake) wakeCostMs * 2 else 0L).coerceAtMost(GESTURE_SETTLE_MAX_MS)
    }

    /** 被别的来源抢先点亮时 isScreenOn 已为 true，面板却还在 OFF/DOZE 过渡，仍按冷唤醒等 */
    internal fun isColdWake(screenWasOn: Boolean, initialDisplay: Int): Boolean = when (initialDisplay) {
        Display.STATE_OFF, Display.STATE_DOZE, Display.STATE_DOZE_SUSPEND -> true
        else -> !screenWasOn
    }

    private sealed interface WakeCheck {
        /** @param wasOn 屏幕不是这次点亮的 */
        data class Ready(val wasOn: Boolean, val coldWake: Boolean, val wakeCostMs: Long) : WakeCheck
        data class Done(val resultCode: Int) : WakeCheck
    }

    /** 亮屏（含等待主屏进入 Display.STATE_ON）并确认 keyguard 还在 */
    private fun wakeAndRequireKeyguard(
        pm: PowerManager,
        dm: DisplayManager,
        wm: WindowManager,
        trace: WakeTrace,
    ): WakeCheck {
        val startMs = SystemClock.elapsedRealtime()
        val screenWasOn = pm.isScreenOn(0)
        val initialDisplay = dm.getDisplayState(0)
        if (!ensureScreenOn(pm, trace::w)) {
            trace.w("screen did not turn on after wakeUp and key fallback")
            return WakeCheck.Done(WakeUnlockResult.WAKE_FAILED)
        }
        val interactiveMs = SystemClock.elapsedRealtime() - startMs

        // isDisplayInteractive 在 system_server 里几十 ms 就翻 true，但面板与 SystemUI 可能还在 OFF/DOZE 过渡
        val displayWaitStartMs = SystemClock.elapsedRealtime()
        val finalDisplay = waitForDisplayOn(dm, initialDisplay)
        val displayWaitMs = SystemClock.elapsedRealtime() - displayWaitStartMs
        val totalWakeMs = SystemClock.elapsedRealtime() - startMs

        val displayNote = if (initialDisplay != Display.STATE_UNKNOWN) {
            ", display=${displayStateName(initialDisplay)}->${displayStateName(finalDisplay)} (+${displayWaitMs}ms)"
        } else {
            ""
        }
        trace.i("screen on in ${interactiveMs}ms, wasOn=$screenWasOn$displayNote")
        val coldWake = isColdWake(screenWasOn, initialDisplay)
        if (coldWake) {
            // 续一下锁屏亮屏计时，避免短超时 ROM 在等 bouncer 期间自己熄回去
            pm.userActivity(0)
        }

        val locked = wm.isKeyguardLocked
        if (locked == null) {
            trace.w("isKeyguardLocked unavailable")
            return WakeCheck.Done(WakeUnlockResult.UNSUPPORTED)
        }
        if (!locked) {
            trace.i("keyguard not showing, nothing to do")
            return WakeCheck.Done(WakeUnlockResult.OK)
        }
        return WakeCheck.Ready(wasOn = screenWasOn, coldWake = coldWake, wakeCostMs = totalWakeMs)
    }

    private fun waitForDisplayOn(dm: DisplayManager, initialState: Int): Int {
        if (initialState == Display.STATE_UNKNOWN) return Display.STATE_UNKNOWN
        var state = dm.getDisplayState(0)
        if (state == Display.STATE_ON || state == Display.STATE_UNKNOWN) return state
        pollUntil(DISPLAY_ON_TIMEOUT_MS, intervalMs = DISPLAY_ON_POLL_MS) {
            state = dm.getDisplayState(0)
            state == Display.STATE_ON || state == Display.STATE_UNKNOWN
        }
        return state
    }

    /** 亮屏并解除锁屏；@param credential 纯数字 PIN，无凭证锁屏传空串 */
    fun unlock(credential: String): Int = traced("unlock, ${credentialKind(credential)}") { trace ->
        doUnlock(credential, trace)
    }

    /** trace 会写进运行日志、可能随推送外发：只说有没有凭证，不带 PIN 与位数 */
    private fun credentialKind(credential: String): String = if (credential.isEmpty()) "no credential" else "pin"

    private fun doUnlock(credential: String, trace: WakeTrace): Int {
        val pm = ServiceManager.getPowerManager()
        val dm = ServiceManager.getDisplayManager()
        val wm = ServiceManager.getWindowManager()

        return withColdWakeProximityGuard(pm, trace) {
            doUnlockGuarded(credential, pm, dm, wm, trace)
        }
    }

    private fun doUnlockGuarded(
        credential: String,
        pm: PowerManager,
        dm: DisplayManager,
        wm: WindowManager,
        trace: WakeTrace,
    ): Int {
        val wake = when (val check = wakeAndRequireKeyguard(pm, dm, wm, trace)) {
            is WakeCheck.Done -> return check.resultCode
            is WakeCheck.Ready -> check
        }

        val secure = wm.isKeyguardSecure(0) ?: false
        trace.i("keyguard locked, secure=$secure")

        if (wake.coldWake) {
            Thread.sleep(POST_WAKE_DISMISS_DELAY_MS)
            keyguardGoneBeforeInject(wm, "dismiss", trace)?.let { return it }
        }

        val dismissWatcher = KeyguardDismissWatcher { event ->
            trace.i("dismissKeyguard callback: ${event.label}")
        }
        if (!wm.dismissKeyguard(dismissWatcher.proxy)) {
            trace.w("dismissKeyguard unavailable on this ROM")
            return WakeUnlockResult.UNSUPPORTED
        }
        trace.i("dismissKeyguard requested")

        if (!secure) {
            return if (pollKeyguardGone(wm, pm)) {
                trace.i("unlocked (insecure keyguard)")
                WakeUnlockResult.OK
            } else {
                trace.w("insecure keyguard did not dismiss")
                logFailureSnapshot(pm, dm, wake, dismissWatcher, trace)
                WakeUnlockResult.CREDENTIAL_REJECTED
            }
        }

        if (credential.isEmpty()) {
            trace.w("secure keyguard but no credential configured")
            return WakeUnlockResult.CREDENTIAL_REQUIRED
        }
        if (credential.any { !it.isDigit() }) {
            trace.w("only numeric PIN is supported")
            return WakeUnlockResult.CREDENTIAL_REQUIRED
        }

        // bouncer 弹出期间 isKeyguardLocked 仍为 true；轮询等待，中途若被系统取消则补请求一次 dismissKeyguard
        val settleMs = bouncerSettleMs(wake.wakeCostMs, coldWake = wake.coldWake)
        val settleStartMs = SystemClock.elapsedRealtime()
        when (
            awaitBouncerReady(
                initialSettleMs = settleMs,
                maxTotalMs = BOUNCER_SETTLE_MAX_MS,
                redismissDelayMs = POST_WAKE_DISMISS_DELAY_MS,
                retrySettleMs = BOUNCER_SETTLE_MS,
                isKeyguardLocked = { wm.isKeyguardLocked },
                consumeRetryableDismiss = dismissWatcher::consumeRetryable,
                retryDismiss = { wm.dismissKeyguard(dismissWatcher.proxy) },
                onRetry = { event, ok ->
                    trace.w("dismissKeyguard ${event.label} during settle, retrying once (ok=$ok)")
                },
            )
        ) {
            SettleOutcome.ALREADY_UNLOCKED -> {
                trace.i("keyguard gone before PIN injection, skipped")
                return WakeUnlockResult.OK
            }

            SettleOutcome.UNSUPPORTED -> {
                trace.w("isKeyguardLocked unavailable before PIN injection")
                return WakeUnlockResult.UNSUPPORTED
            }

            SettleOutcome.READY_TO_INJECT -> Unit
        }
        val actualSettleMs = SystemClock.elapsedRealtime() - settleStartMs
        val startScreen = currentScreenLabel(dm, pm)
        // 位数不进任何日志：运行日志可能随推送外发
        trace.i(
            "injecting PIN after ${actualSettleMs}ms settle (wake ${wake.wakeCostMs}ms, cold=${wake.coldWake}), startScreen=$startScreen",
        )

        val injectStartMs = SystemClock.elapsedRealtime()
        val injectWallMs = System.currentTimeMillis()
        var events = 0
        var eventsOk = 0
        var firstFailureReason: String? = null
        var abortedEarly = false
        fun injectKeyStep(ok: Boolean) {
            events++
            if (ok) {
                eventsOk++
            } else if (firstFailureReason == null) {
                firstFailureReason = InputControlUtils.getLastInjectFailure()
            }
        }
        withSensitiveInput {
            for (c in credential) {
                if (keyguardGone(wm)) {
                    abortedEarly = true
                    break
                }
                val keyCode = KeyEvent.KEYCODE_0 + (c - '0')
                injectKeyStep(InputControlUtils.keyDown(keyCode, 0))
                injectKeyStep(InputControlUtils.keyUp(keyCode, 0))
                Thread.sleep(DIGIT_GAP_MS)
            }
            // 部分 ROM 输完自动解锁，仍锁着才补 ENTER
            if (!abortedEarly && wm.isKeyguardLocked != false) {
                injectKeyStep(InputControlUtils.keyDown(KeyEvent.KEYCODE_ENTER, 0))
                injectKeyStep(InputControlUtils.keyUp(KeyEvent.KEYCODE_ENTER, 0))
            }
        }
        val delivery = Delivery.of(eventsOk, events)
        // 自动提交早退时同样补足预算，避免耗时暴露 PIN 位数
        val padMs = PIN_INJECT_BUDGET_MS - (SystemClock.elapsedRealtime() - injectStartMs)
        if (padMs > 0) Thread.sleep(padMs)
        if (abortedEarly) {
            trace.i("keyguard gone mid-injection, stopped")
            logCredentialChecks(injectWallMs, trace, timeoutMs = SUCCESS_CREDENTIAL_CHECK_TIMEOUT_MS)
            return WakeUnlockResult.OK
        }
        val reasonNote = if (delivery != Delivery.ALL && !firstFailureReason.isNullOrBlank()) {
            ", reason=$firstFailureReason"
        } else {
            ""
        }
        trace.i("PIN injected, endScreen=${currentScreenLabel(dm, pm)}, delivery=${delivery.label}$reasonNote")

        val pollStartMs = SystemClock.elapsedRealtime()
        return if (pollKeyguardGone(wm, pm)) {
            trace.i("unlocked (PIN accepted) after ${SystemClock.elapsedRealtime() - pollStartMs}ms")
            logCredentialChecks(injectWallMs, trace, timeoutMs = SUCCESS_CREDENTIAL_CHECK_TIMEOUT_MS)
            WakeUnlockResult.OK
        } else {
            // 不重试，避免连续输错触发系统锁定
            val cause = if (delivery == Delivery.ALL) {
                "wrong PIN, or bouncer was not ready and swallowed the keys"
            } else {
                "key delivery=${delivery.label}: events likely blocked by the system"
            }
            trace.w("still locked ${SystemClock.elapsedRealtime() - pollStartMs}ms after PIN injection — $cause")
            logFailureSnapshot(pm, dm, wake, dismissWatcher, trace, injectWallMs = injectWallMs)
            WakeUnlockResult.CREDENTIAL_REJECTED
        }
    }

    /** 查不到按还在处理：只有确认消失才放弃注入 */
    private fun keyguardGone(wm: WindowManager): Boolean = wm.isKeyguardLocked == false

    /**
     * 亮屏并回放录制的解锁手势
     * @param gestureJson 空串表示未录制
     */
    fun unlockWithGesture(gestureJson: String): Int = traced("unlock, gesture") { trace ->
        doUnlockWithGesture(gestureJson, trace)
    }

    private fun doUnlockWithGesture(gestureJson: String, trace: WakeTrace): Int {
        val gesture = UnlockGesture.parseOrNull(gestureJson) { trace.w("$it") }
        if (gesture == null || gesture.steps.isEmpty()) {
            trace.w("no usable gesture recorded")
            return WakeUnlockResult.GESTURE_EMPTY
        }

        val pm = ServiceManager.getPowerManager()
        val dm = ServiceManager.getDisplayManager()
        val wm = ServiceManager.getWindowManager()

        return withColdWakeProximityGuard(pm, trace) {
            doUnlockWithGestureGuarded(gesture, pm, dm, wm, trace)
        }
    }

    private fun doUnlockWithGestureGuarded(
        gesture: UnlockGesture,
        pm: PowerManager,
        dm: DisplayManager,
        wm: WindowManager,
        trace: WakeTrace,
    ): Int {
        val wake = when (val check = wakeAndRequireKeyguard(pm, dm, wm, trace)) {
            is WakeCheck.Done -> return check.resultCode
            is WakeCheck.Ready -> check
        }

        // 与录制一致，在 keyguard 还在时采样
        val screen = ScreenGeometry.current()
        if (screen == null) {
            trace.w("display info unavailable")
            return WakeUnlockResult.UNSUPPORTED
        }
        if (screen.rotation != gesture.rotation) {
            trace.w("rotation ${screen.rotation} != recorded ${gesture.rotation}")
            return WakeUnlockResult.GESTURE_SCREEN_MISMATCH
        }
        if (screen.width != gesture.screenWidth || screen.height != gesture.screenHeight) {
            trace.w(
                "screen ${screen.width}x${screen.height} != recorded" +
                    " ${gesture.screenWidth}x${gesture.screenHeight}, scaling",
            )
        }

        // 录制起点就是亮屏后的锁屏首屏，这里不能再 dismissKeyguard 打乱状态
        val settleMs = gestureSettleMs(wake.wakeCostMs, coldWake = wake.coldWake)
        Thread.sleep(settleMs)
        keyguardGoneBeforeInject(wm, "gesture", trace)?.let { return it }
        // 等主屏在途触点抬起；等不到也照样回放并前后 CANCEL 清掉残留
        if (!pollUntil(CONTACTS_IDLE_TIMEOUT_MS) { !InputControlUtils.hasActiveContacts(Display.DEFAULT_DISPLAY) }) {
            trace.w("other contacts still down on default display, replay will cancel them")
        }
        val actions = UnlockGestureReplay.timeline(gesture, screen.width, screen.height)
        // 步骤全是没点的空滑动：回放什么都不按，结局会被说成轨迹失效
        if (actions.none { it is InjectAction.Down }) {
            trace.w("gesture has no presses to replay")
            return WakeUnlockResult.GESTURE_EMPTY
        }
        val startScreen = currentScreenLabel(dm, pm)
        pm.userActivity(0)
        // 不报步数：点按录的手势步数就是 PIN 位数
        trace.i(
            "replaying gesture after ${settleMs}ms settle (wake ${wake.wakeCostMs}ms, cold=${wake.coldWake}), startScreen=$startScreen",
        )
        val injectWallMs = System.currentTimeMillis()
        val stats = UnlockGestureReplay.execute(
            actions,
            proceed = { !keyguardGone(wm) },
            onKeepAwake = { pm.userActivity(0) },
        )
        if (stats == null) {
            trace.i("keyguard gone mid-replay, stopped")
            logCredentialChecks(injectWallMs, trace, timeoutMs = SUCCESS_CREDENTIAL_CHECK_TIMEOUT_MS)
            return WakeUnlockResult.OK
        }
        val endScreen = currentScreenLabel(dm, pm)
        pm.userActivity(0)
        trace.i("replay done, endScreen=$endScreen, injected $stats")

        val pollStartMs = SystemClock.elapsedRealtime()
        return if (pollKeyguardGone(wm, pm, onStillLocked = { sampleBouncerAsync(trace) })) {
            trace.i("unlocked (gesture accepted) after ${SystemClock.elapsedRealtime() - pollStartMs}ms")
            logCredentialChecks(injectWallMs, trace, timeoutMs = SUCCESS_CREDENTIAL_CHECK_TIMEOUT_MS)
            WakeUnlockResult.OK
        } else {
            // 与 PIN 一致：不重试，避免连错触发系统锁定
            val cause = if (stats.allAccepted) {
                "all injected: stale trajectory, or keyguard ignores injected events"
            } else {
                "some injections not delivered: events likely blocked by the system"
            }
            trace.w("still locked ${SystemClock.elapsedRealtime() - pollStartMs}ms after gesture replay — $cause")
            logFailureSnapshot(pm, dm, wake, dismissWatcher = null, trace = trace, injectWallMs = injectWallMs)
            WakeUnlockResult.CREDENTIAL_REJECTED
        }
    }

    /**
     * 等待期间续亮屏，免得失败快照前已超时熄屏、收起 bouncer
     * @param onStillLocked 过了 [STILL_LOCKED_SAMPLE_MS] 仍锁着时调一次，不能阻塞
     */
    private fun pollKeyguardGone(
        wm: WindowManager,
        pm: PowerManager,
        onStillLocked: (() -> Unit)? = null,
    ): Boolean {
        val startMs = SystemClock.elapsedRealtime()
        var lastKeepAwakeMs = startMs
        var stillLocked = onStillLocked
        return pollUntil(KEYGUARD_GONE_TIMEOUT_MS) {
            if (wm.isKeyguardLocked == false) return@pollUntil true
            val now = SystemClock.elapsedRealtime()
            if (now - lastKeepAwakeMs >= UnlockGestureReplay.KEEP_AWAKE_INTERVAL_MS) {
                pm.userActivity(0)
                lastKeepAwakeMs = now
            }
            if (now - startMs >= STILL_LOCKED_SAMPLE_MS) {
                stillLocked?.invoke()
                stillLocked = null
            }
            false
        }
    }

    /** 与失败快照里的 bouncer 对照，区分没弹出和弹出后又收起 */
    private fun sampleBouncerAsync(trace: WakeTrace) {
        Thread({
            val bouncer = captureKeyguardDump().bouncer ?: "unknown"
            trace.i("bouncer ${STILL_LOCKED_SAMPLE_MS}ms after replay: $bouncer")
        }, "wake-bouncer-mid").apply {
            isDaemon = true
            start()
        }
    }

    private fun currentScreenLabel(dm: DisplayManager, pm: PowerManager): String =
        screenStateLabel(dm.getDisplayState(0), pm.isScreenOnOrNull(0))

    /** 仍锁着时 0 次即没提交、有次数即被拒；成功也记，看该 ROM 打不打这行日志 */
    private fun logCredentialChecks(sinceWallMs: Long, trace: WakeTrace, timeoutMs: Long = 1_000L) {
        val checks = captureCredentialChecks(sinceWallMs - CREDENTIAL_CHECK_MARGIN_MS, timeoutMs = timeoutMs)
        trace.i(formatCredentialChecks(checks))
    }

    private fun formatCredentialChecks(checks: CredentialChecks?): String =
        if (checks == null) {
            "credential checks: verify=unknown"
        } else {
            "credential checks: verify=${checks.count}, bio=${checks.biometrics ?: "unknown"}"
        }

    /** 解锁失败时补记当前屏幕状态、回调结果与焦点窗口类名，辅助区分防误触/未弹 bouncer/已息屏 */
    private fun logFailureSnapshot(
        pm: PowerManager,
        dm: DisplayManager,
        wake: WakeCheck.Ready,
        dismissWatcher: KeyguardDismissWatcher?,
        trace: WakeTrace,
        injectWallMs: Long? = null,
    ) {
        val screenOn = pm.isScreenOnOrNull(0)
        val displayState = displayStateName(dm.getDisplayState(0))
        val dismiss = dismissWatcher?.lastEvent?.label ?: "none"
        val appUid = Binder.getCallingUid()
        val forensics = runParallelForensics(
            timeoutMs = FAILURE_FORENSICS_TIMEOUT_MS,
            captureChecks = injectWallMs?.let { wallMs ->
                { budget -> captureCredentialChecks(wallMs - CREDENTIAL_CHECK_MARGIN_MS, timeoutMs = budget) }
            },
            // 自己点亮的不用查
            captureWakeSource = if (wake.wasOn) {
                { budget -> captureWakeSource(trace.startMs, appUid, timeoutMs = budget) }
            } else {
                null
            },
            captureKeyguard = { budget -> captureKeyguardDump(timeoutMs = budget) },
            captureFocus = { budget -> captureWindowFocusSummary(timeoutMs = budget) },
            captureInput = { budget -> InputVerifierDump.captureSnapshot(Display.DEFAULT_DISPLAY, budget)?.toCompactLog() },
        )
        if (injectWallMs != null) {
            trace.i(formatCredentialChecks(forensics.credentialChecks))
        }
        val bouncer = forensics.keyguard?.bouncer?.toString() ?: "unknown"
        val strongAuth = forensics.keyguard?.strongAuth ?: "unknown"
        val extra = if (forensics.windowFocus != null) ", ${forensics.windowFocus}" else ""
        trace.w("snapshot: screenOn=$screenOn, display=$displayState, dismiss=$dismiss, bouncer=$bouncer, strongAuth=$strongAuth$extra")
        forensics.wakeSource?.let { trace.w("wake source: $it") }
        forensics.inputSummary?.let { trace.w("input: $it") }
    }

    /**
     * 等待期间可能已被用户或其他途径解开，此时再注入 PIN 会打进前台应用、手势会点到桌面
     * @return 非 null 即不该注入，调用方直接返回
     */
    private fun keyguardGoneBeforeInject(wm: WindowManager, what: String, trace: WakeTrace): Int? =
        when (wm.isKeyguardLocked) {
            true -> null
            false -> {
                trace.i("keyguard gone before $what injection, skipped")
                WakeUnlockResult.OK
            }

            null -> {
                trace.w("isKeyguardLocked unavailable before $what injection")
                WakeUnlockResult.UNSUPPORTED
            }
        }

    /**
     * 冷唤醒（息屏/AOD）期间临时压制荣耀/华为系 touch_disable_mode，覆盖整个解锁流程后在 finally 恢复；
     * 已亮屏时不动系统设置，避免干扰正常使用
     */
    private inline fun <T> withColdWakeProximityGuard(
        pm: PowerManager,
        trace: WakeTrace,
        block: () -> T,
    ): T {
        val token = if (pm.isScreenOnOrNull(0) == false) {
            TouchDisableModeGuard.suppress(onInfo = trace::i, onWarn = trace::w)
        } else {
            TouchDisableModeGuard.SuppressToken.NOOP
        }
        return try {
            block()
        } finally {
            TouchDisableModeGuard.release(token, onInfo = trace::i, onWarn = trace::w)
        }
    }

    /** 只亮屏，不碰 keyguard；录制手势时用，和回放走同一条唤醒路径 */
    fun wakeScreen(): Boolean {
        val pm = ServiceManager.getPowerManager()
        val dm = ServiceManager.getDisplayManager()
        val trace = WakeTrace()
        return withColdWakeProximityGuard(pm, trace) {
            val initialDisplay = dm.getDisplayState(0)
            if (!ensureScreenOn(pm, trace::w)) return@withColdWakeProximityGuard false
            waitForDisplayOn(dm, initialDisplay)
            true
        }
    }

    private fun ensureScreenOn(pm: PowerManager, warn: (String) -> Unit): Boolean =
        ScreenPowerAttempts.run(
            actions = ScreenPowerAttempts.wakeActions,
            alreadyDone = { pm.isScreenOn(0) },
            perform = { action ->
                when (action) {
                    WakeAction.BINDER -> {
                        if (!pm.wakeUp(wakeDetailsFor())) {
                            warn("wakeUp() invoke failed, polling then falling back to keys")
                        }
                    }

                    WakeAction.KEY_WAKEUP -> {
                        warn("injecting KEYCODE_WAKEUP")
                        injectKey(KeyEvent.KEYCODE_WAKEUP)
                    }

                    WakeAction.KEY_POWER -> if (!pm.isScreenOn(0)) {
                        warn("injecting KEYCODE_POWER")
                        injectKey(KeyEvent.KEYCODE_POWER)
                    }
                }
            },
            pollAfter = { action ->
                val timeout = if (action == WakeAction.BINDER) {
                    SCREEN_ON_TIMEOUT_MS
                } else {
                    KEY_WAKE_TIMEOUT_MS
                }
                val on = pollUntil(timeout) { pm.isScreenOn(0) }
                if (!on) warn("screen still off after $action")
                on
            },
        )

    /** 取消后不再发下一步息屏动作，返回值此时无意义，调用方自己查 [isCancelled] */
    private fun ensureScreenOff(
        pm: PowerManager,
        isCancelled: () -> Boolean,
        warn: (String) -> Unit,
    ): Boolean = ScreenPowerAttempts.run(
        actions = ScreenPowerAttempts.sleepActions,
        alreadyDone = { !pm.isScreenOn(0) },
        perform = { action ->
            if (isCancelled()) return false
            when (action) {
                SleepAction.BINDER -> {
                    if (!pm.goToSleep()) {
                        warn("goToSleep() invoke failed, polling then falling back to keys")
                    }
                }

                SleepAction.KEY_SLEEP -> {
                    warn("injecting KEYCODE_SLEEP")
                    injectKey(KeyEvent.KEYCODE_SLEEP)
                }

                SleepAction.KEY_POWER -> if (pm.isScreenOn(0)) {
                    warn("injecting KEYCODE_POWER")
                    injectKey(KeyEvent.KEYCODE_POWER)
                }
            }
        },
        pollAfter = { action ->
            val timeout = if (action == SleepAction.BINDER) {
                SCREEN_OFF_TIMEOUT_MS
            } else {
                KEY_WAKE_TIMEOUT_MS
            }
            val off = pollUntil(timeout) { isCancelled() || !pm.isScreenOn(0) }
            if (!off) warn("screen still on after $action")
            off
        },
    )

    private fun injectKey(keyCode: Int) {
        InputControlUtils.keyDown(keyCode, 0)
        InputControlUtils.keyUp(keyCode, 0)
    }
}

/** PIN 与手势回放期间注入层不记键码/坐标、不回调触控预览 */
internal inline fun <T> withSensitiveInput(block: () -> T): T {
    InputControlUtils.beginSensitiveInput()
    try {
        return block()
    } finally {
        InputControlUtils.endSensitiveInput()
    }
}
