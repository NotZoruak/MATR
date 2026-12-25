package com.aliothmoon.maafw.runner

import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.domain.UnlockCredential
import com.aliothmoon.maafw.i18n.uiTextOf
import com.aliothmoon.maafw.schedule.WakeResult
import java.time.ZoneOffset
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class WakeDiagnosisTest {

    private val yes = uiTextOf(R.string.run_log_wake_yes)
    private val no = uiTextOf(R.string.run_log_wake_no)
    private val unknown = uiTextOf(R.string.run_log_wake_config_unknown)

    /** PIN 只报填没填，不带位数 */
    @Test
    fun `pin setup reports only whether it is filled in`() {
        val text = wakeConfigText(
            unlockType = UnlockCredential.TYPE_PIN,
            credential = UnlockCredential.Pin("1234"),
            gestureRecordedAtMs = null,
            passwordRequired = true,
            before = DeviceAtStart(screenOn = false, keyguardLocked = true),
        )

        assertEquals(
            uiTextOf(
                R.string.run_log_wake_config,
                uiTextOf(R.string.run_log_wake_config_pin_set, uiTextOf(R.string.settings_wake_unlock_type_pin)),
                yes,
                uiTextOf(R.string.run_log_wake_screen_off),
                uiTextOf(R.string.run_log_wake_keyguard_locked),
            ),
            text,
        )
    }

    @Test
    fun `gesture setup carries the recording time`() {
        val text = wakeConfigText(
            unlockType = UnlockCredential.TYPE_GESTURE,
            credential = UnlockCredential.Gesture("{}"),
            gestureRecordedAtMs = 1_700_000_000_000L,
            passwordRequired = true,
            before = null,
            zone = ZoneOffset.UTC,
        )

        assertEquals(
            uiTextOf(
                R.string.run_log_wake_config,
                uiTextOf(
                    R.string.run_log_wake_config_gesture,
                    uiTextOf(R.string.settings_wake_unlock_type_gesture),
                    "2023-11-14 22:13",
                ),
                yes,
                unknown,
                unknown,
            ),
            text,
        )
    }

    /** 选了手势但没录：已退回无密码，摘要要说清 */
    @Test
    fun `a missing gesture is called out`() {
        val text = wakeConfigText(
            unlockType = UnlockCredential.TYPE_GESTURE,
            credential = UnlockCredential.Swipe,
            gestureRecordedAtMs = null,
            passwordRequired = false,
            before = DeviceAtStart(screenOn = true, keyguardLocked = false),
        )

        assertEquals(
            uiTextOf(
                R.string.run_log_wake_config,
                uiTextOf(R.string.run_log_wake_config_gesture_missing, uiTextOf(R.string.settings_wake_unlock_type_gesture)),
                no,
                uiTextOf(R.string.run_log_wake_screen_on),
                uiTextOf(R.string.run_log_wake_keyguard_unlocked),
            ),
            text,
        )
    }

    @Test
    fun `parseWakeTrace extracts proximity, keyguard, other_window and timing`() {
        val trace = "+5ms screen on in 90ms, wasOn=false, display=OFF->ON (+20ms)\n" +
            "+2640ms replaying gesture after 2652ms settle (wake 126ms, cold=true), startScreen=on\n" +
            "+5818ms replay done, endScreen=on, injected downs all, events all\n" +
            "+6424ms unlocked (gesture accepted) after 606ms\n" +
            "+6470ms credential checks: verify=1, bio=false\n" +
            "+8800ms snapshot: screenOn=true, display=ON, dismiss=cancelled, bouncer=false, focus=ScreenOnProximitySensorGuide, mKeyguardOccluded=false\n" +
            "+8840ms input: dispatchEnabled=true, frozen=false, filter=false, focusedDisplay=0, verifier=dev(-1):[0]"
        val summary = parseWakeTraceSummary(trace)
        assertEquals(true, summary.coldWake)
        assertEquals("off_to_on", summary.initDisplay)
        assertEquals("on", summary.startScreen)
        assertEquals("on", summary.endScreen)
        assertEquals("all", summary.delivery)
        assertEquals(2_640L, summary.injectAtMs)
        assertEquals(606L, summary.acceptMs)
        assertEquals(1, summary.verify)
        assertEquals(false, summary.biometrics)
        assertEquals("proximity_guide", summary.focusKind)
        assertEquals("on", summary.postScreen)
        assertEquals("cancelled", summary.dismissCb)
        assertEquals(false, summary.bouncer)
        assertEquals(false, summary.occluded)
        assertEquals(WakeTraceSummary(), parseWakeTraceSummary(null))
        assertEquals(WakeTraceSummary(), parseWakeTraceSummary("   "))
    }

    @Test
    fun `wakeFailureMessage distinguishes proximity, occluded, screen_slept, gesture and pin`() {
        assertEquals(
            uiTextOf(R.string.wake_result_proximity_blocked),
            wakeFailureMessage(
                WakeResult.CREDENTIAL_REJECTED,
                UnlockCredential.TYPE_PIN,
                WakeTraceSummary(focusKind = "proximity_guide", endScreen = "off", occluded = true),
            ),
        )
        assertEquals(
            uiTextOf(R.string.wake_result_occluded),
            wakeFailureMessage(
                WakeResult.CREDENTIAL_REJECTED,
                UnlockCredential.TYPE_PIN,
                WakeTraceSummary(focusKind = "other_window", endScreen = "off", occluded = true, verify = 0, bouncer = false),
            ),
        )
        // 凭证已校验或 bouncer 已弹时不归咎遮挡
        assertEquals(
            WakeResult.CREDENTIAL_REJECTED.message,
            wakeFailureMessage(
                WakeResult.CREDENTIAL_REJECTED,
                UnlockCredential.TYPE_PIN,
                WakeTraceSummary(focusKind = "other_window", endScreen = "on", occluded = true, verify = 1),
            ),
        )
        assertEquals(
            WakeResult.CREDENTIAL_REJECTED.message,
            wakeFailureMessage(
                WakeResult.CREDENTIAL_REJECTED,
                UnlockCredential.TYPE_PIN,
                WakeTraceSummary(focusKind = "other_window", endScreen = "on", occluded = true, bouncer = true),
            ),
        )
        assertEquals(
            uiTextOf(R.string.wake_result_screen_slept),
            wakeFailureMessage(
                WakeResult.CREDENTIAL_REJECTED,
                UnlockCredential.TYPE_GESTURE,
                WakeTraceSummary(focusKind = "keyguard", endScreen = "doze", postScreen = "off"),
            ),
        )
        // 注入结束时仍亮屏、5s 后快照已 DOZE：不归咎熄屏
        assertEquals(
            uiTextOf(R.string.wake_result_gesture_rejected),
            wakeFailureMessage(
                WakeResult.CREDENTIAL_REJECTED,
                UnlockCredential.TYPE_GESTURE,
                WakeTraceSummary(focusKind = "keyguard", endScreen = "on", postScreen = "doze"),
            ),
        )
        assertEquals(
            WakeResult.WAKE_FAILED.message,
            wakeFailureMessage(
                WakeResult.WAKE_FAILED,
                UnlockCredential.TYPE_GESTURE,
                WakeTraceSummary(focusKind = "proximity_guide", endScreen = "off"),
            ),
        )
    }

    @Test
    fun `parseWakeTrace handles wasOn true with panel off and unknown verify`() {
        val summary = parseWakeTraceSummary(
            "+148ms screen on in 7ms, wasOn=true, display=OFF->OFF (+2044ms)\n" +
                "+7056ms injecting PIN after 5003ms settle (wake 2046ms, cold=true), startScreen=off\n" +
                "+8057ms PIN injected, endScreen=off, delivery=partial\n" +
                "+8500ms credential checks: verify=unknown\n" +
                "+8700ms snapshot: screenOn=true, display=UNKNOWN, dismiss=unexpected, focus=com.example.app/Activity",
        )
        assertEquals(false, summary.coldWake)
        assertEquals("not_on", summary.initDisplay)
        assertEquals("off", summary.startScreen)
        assertEquals("off", summary.endScreen)
        assertEquals("partial", summary.delivery)
        assertNull(summary.verify)
        assertEquals("other_window", summary.focusKind)
        assertEquals("on", summary.postScreen)
        assertNull(summary.dismissCb)
        assertTrue(parseWakeTraceSummary("display=DOZE_SUSPEND->ON (+120ms)").initDisplay == "doze_to_on")
    }
}
