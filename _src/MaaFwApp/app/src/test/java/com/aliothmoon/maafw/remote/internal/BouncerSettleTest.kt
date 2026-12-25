package com.aliothmoon.maafw.remote.internal

import android.view.Display
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class BouncerSettleTest {

    @Test
    fun activeDeviceKeepsBaseline() {
        // 屏幕本就亮着，唤醒接近 0，不额外拖慢亮屏解锁
        assertEquals(1_200L, WakeUnlockController.bouncerSettleMs(0L))
        assertEquals(1_200L, WakeUnlockController.bouncerSettleMs(0L, coldWake = false))
    }

    @Test
    fun coldWakeUsesLongerBaselineEvenWhenInteractiveFlipsFast() {
        // 息屏/Doze 下 isDisplayInteractive 往往几十 ms 就变 true，冷唤醒需留足 bouncer 弹出时间
        assertEquals(2_000L, WakeUnlockController.bouncerSettleMs(0L, coldWake = true))
        assertEquals(2_172L, WakeUnlockController.bouncerSettleMs(86L, coldWake = true))
    }

    @Test
    fun screenLitByOthersStillCountsAsColdWhilePanelIsOff() {
        // 抢先点亮但面板未亮时仍按冷唤醒等待
        assertTrue(WakeUnlockController.isColdWake(screenWasOn = true, initialDisplay = Display.STATE_OFF))
        assertTrue(WakeUnlockController.isColdWake(screenWasOn = true, initialDisplay = Display.STATE_DOZE))
        assertTrue(WakeUnlockController.isColdWake(screenWasOn = true, initialDisplay = Display.STATE_DOZE_SUSPEND))
    }

    @Test
    fun coldWakeFollowsInteractiveFlagWhenPanelIsOnOrUnknown() {
        for (display in listOf(Display.STATE_ON, Display.STATE_UNKNOWN)) {
            assertFalse(WakeUnlockController.isColdWake(screenWasOn = true, initialDisplay = display))
            assertTrue(WakeUnlockController.isColdWake(screenWasOn = false, initialDisplay = display))
        }
    }

    @Test
    fun deepSleepWakeGetsProportionallyLongerSettle() {
        assertEquals(3_600L, WakeUnlockController.bouncerSettleMs(1_200L))
        assertEquals(4_400L, WakeUnlockController.bouncerSettleMs(1_200L, coldWake = true))
    }

    @Test
    fun settleIsCappedSoCountdownBudgetSurvives() {
        assertEquals(5_000L, WakeUnlockController.bouncerSettleMs(5_000L))
        assertEquals(5_000L, WakeUnlockController.bouncerSettleMs(60_000L))
        assertEquals(5_000L, WakeUnlockController.bouncerSettleMs(5_000L, coldWake = true))
    }

    @Test
    fun xiaomiUsesFingerprintWakeDetailsToSkipProximityLock() {
        assertEquals("android.policy:FINGERPRINT", WakeUnlockController.wakeDetailsFor(isXiaomi = true))
        assertEquals("maafw:wake", WakeUnlockController.wakeDetailsFor(isXiaomi = false))
    }

    @Test
    fun gestureSettleScalesOnColdWakeAndStaysFixedOnWarmWake() {
        assertEquals(800L, WakeUnlockController.gestureSettleMs(0L, coldWake = false))
        assertEquals(800L, WakeUnlockController.gestureSettleMs(500L, coldWake = false))
        assertEquals(2_400L, WakeUnlockController.gestureSettleMs(0L, coldWake = true))
        assertEquals(2_600L, WakeUnlockController.gestureSettleMs(100L, coldWake = true))
        assertEquals(3_000L, WakeUnlockController.gestureSettleMs(2_000L, coldWake = true))
    }
}
