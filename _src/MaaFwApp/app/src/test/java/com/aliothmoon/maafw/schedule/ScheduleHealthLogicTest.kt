package com.aliothmoon.maafw.schedule

import com.aliothmoon.maafw.domain.UnlockCredential
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class ScheduleHealthLogicTest {

    private val healthy = ScheduleHealthSnapshot(
        backendGranted = true,
        backendAvailable = true,
        batteryWhitelist = true,
        exactAlarmAllowed = true,
        notification = true,
        overlayGranted = true,
        overlayNeeded = false,
        wakeCredentialMissing = false,
    )

    private val allFailing = ScheduleHealthSnapshot(
        backendGranted = false,
        backendAvailable = false,
        batteryWhitelist = false,
        exactAlarmAllowed = false,
        notification = false,
        overlayGranted = false,
        overlayNeeded = true,
        wakeCredentialMissing = true,
        wakeDaemonRecommended = true,
    )

    @Test
    fun `healthy snapshot has no issues`() {
        assertEquals(emptyList<ScheduleHealthIssue>(), ScheduleHealthLogic.failingIssues(healthy))
    }

    /** 没在运行与未授权互斥：前者成立时后者无从谈起，只报前者 */
    @Test
    fun `issues follow enum order`() {
        assertEquals(
            ScheduleHealthIssue.entries - ScheduleHealthIssue.BACKEND,
            ScheduleHealthLogic.failingIssues(allFailing),
        )
    }

    @Test
    fun `a running backend without access is reported as not granted`() {
        assertEquals(
            listOf(ScheduleHealthIssue.BACKEND),
            ScheduleHealthLogic.failingIssues(healthy.copy(backendGranted = false)),
        )
        assertEquals(
            listOf(ScheduleHealthIssue.BACKEND_DOWN),
            ScheduleHealthLogic.failingIssues(healthy.copy(backendGranted = false, backendAvailable = false)),
        )
    }

    @Test
    fun `missing overlay only matters when the screen saver will be used`() {
        val snapshot = healthy.copy(overlayGranted = false, overlayNeeded = false)

        assertEquals(emptyList<ScheduleHealthIssue>(), ScheduleHealthLogic.failingIssues(snapshot))
        assertEquals(
            listOf(ScheduleHealthIssue.OVERLAY),
            ScheduleHealthLogic.failingIssues(snapshot.copy(overlayNeeded = true)),
        )
    }

    @Test
    fun `wizard leaves backend and pin to the health card`() {
        assertEquals(
            listOf(
                ScheduleHealthIssue.BATTERY,
                ScheduleHealthIssue.EXACT_ALARM,
                ScheduleHealthIssue.NOTIFICATION,
                ScheduleHealthIssue.OVERLAY,
            ),
            ScheduleHealthLogic.wizardItems(allFailing),
        )
    }

    @Test
    fun `overlay is needed only for the background screen saver`() {
        assertTrue(ScheduleHealthLogic.overlayNeeded(backgroundMode = true, screenSaverEnabled = true))
        assertFalse(ScheduleHealthLogic.overlayNeeded(backgroundMode = false, screenSaverEnabled = true))
        assertFalse(ScheduleHealthLogic.overlayNeeded(backgroundMode = true, screenSaverEnabled = false))
        // 启用的规则都改用关屏幕电源，屏保用不上
        assertFalse(
            ScheduleHealthLogic.overlayNeeded(backgroundMode = true, screenSaverEnabled = true, anyRuleUsesScreenSaver = false),
        )
    }

    @Test
    fun `a secure lock screen needs a credential that can open it`() {
        fun missing(type: String, secure: Boolean = true, pin: String = "", gesture: Boolean = false) =
            ScheduleHealthLogic.wakeCredentialMissing(type, secure, pin, gesture)

        // 滑动只能开无密码锁屏
        assertTrue(missing(UnlockCredential.TYPE_SWIPE))
        assertFalse(missing(UnlockCredential.TYPE_SWIPE, secure = false))
        // PIN 要填，手势要录
        assertTrue(missing(UnlockCredential.TYPE_PIN, pin = " "))
        assertFalse(missing(UnlockCredential.TYPE_PIN, pin = "1234"))
        assertTrue(missing(UnlockCredential.TYPE_GESTURE))
        assertFalse(missing(UnlockCredential.TYPE_GESTURE, gesture = true))
    }

    @Test
    fun `wake daemon recommendation only fires on aggressive ROMs with enabled strategies`() {
        val enabled = listOf(ScheduleStrategy(id = "s1", name = "S1", enabled = true))
        val disabled = listOf(ScheduleStrategy(id = "s1", name = "S1", enabled = false))

        assertTrue(ScheduleHealthLogic.wakeDaemonRecommended(OemPowerHint.VIVO, false, enabled))
        assertTrue(ScheduleHealthLogic.wakeDaemonRecommended(OemPowerHint.OPPO, false, enabled))
        assertTrue(ScheduleHealthLogic.wakeDaemonRecommended(OemPowerHint.HONOR, false, enabled))

        assertFalse(ScheduleHealthLogic.wakeDaemonRecommended(OemPowerHint.MIUI, false, enabled))
        assertFalse(ScheduleHealthLogic.wakeDaemonRecommended(OemPowerHint.HUAWEI, false, enabled))
        assertFalse(ScheduleHealthLogic.wakeDaemonRecommended(OemPowerHint.SAMSUNG, false, enabled))
        assertFalse(ScheduleHealthLogic.wakeDaemonRecommended(null, false, enabled))

        assertFalse(ScheduleHealthLogic.wakeDaemonRecommended(OemPowerHint.VIVO, true, enabled))
        assertFalse(ScheduleHealthLogic.wakeDaemonRecommended(OemPowerHint.VIVO, false, disabled))
        assertFalse(ScheduleHealthLogic.wakeDaemonRecommended(OemPowerHint.VIVO, false, emptyList()))
    }
}
