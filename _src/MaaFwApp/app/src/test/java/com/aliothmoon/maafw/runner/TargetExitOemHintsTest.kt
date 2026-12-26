package com.aliothmoon.maafw.runner

import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.log.TargetExitCause
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class TargetExitOemHintsTest {

    @Test
    fun hintResOrGeneric_mapsEachOemAndFallsBackToGeneric() {
        assertEquals(R.string.target_exit_oem_hint_miui, TargetExitOemHints.hintResOrGeneric("hyperos", "Xiaomi"))
        assertEquals(R.string.target_exit_oem_hint_vivo, TargetExitOemHints.hintResOrGeneric("originos", "vivo"))
        assertEquals(R.string.target_exit_oem_hint_oppo, TargetExitOemHints.hintResOrGeneric("coloros", "OPPO"))
        assertEquals(R.string.target_exit_oem_hint_honor, TargetExitOemHints.hintResOrGeneric("magicos", "HONOR"))
        assertEquals(R.string.target_exit_oem_hint_huawei, TargetExitOemHints.hintResOrGeneric("harmonyos", "HUAWEI"))
        assertEquals(R.string.target_exit_oem_hint_samsung, TargetExitOemHints.hintResOrGeneric("oneui", "samsung"))
        assertEquals(R.string.target_exit_oem_hint_lenovo, TargetExitOemHints.hintResOrGeneric("zuxos", "Lenovo"))
        assertEquals(R.string.target_exit_oem_hint_zte, TargetExitOemHints.hintResOrGeneric("myos", "nubia"))
        assertEquals(R.string.target_exit_oem_hint_meizu, TargetExitOemHints.hintResOrGeneric("flyme", "Meizu"))
        assertEquals(R.string.target_exit_oem_hint_generic, TargetExitOemHints.hintResOrGeneric("other", "Google"))
    }

    @Test
    fun shouldShowKeepAliveHint_coversBackgroundKillNonManualForceStopAndUnknown() {
        assertTrue(TargetExitOemHints.shouldShowKeepAliveHint(null))
        assertTrue(TargetExitOemHints.shouldShowKeepAliveHint(TargetExitCause(TargetExitCause.Kind.BACKGROUND_KILL, 0L, "x")))
        assertTrue(TargetExitOemHints.shouldShowKeepAliveHint(TargetExitCause(TargetExitCause.Kind.FORCE_STOPPED, 0L, "AutoLockOffClean")))
        assertFalse(TargetExitOemHints.shouldShowKeepAliveHint(TargetExitCause(TargetExitCause.Kind.FORCE_STOPPED, 0L, "USER_REQUESTED, single-cleaner")))
        assertFalse(TargetExitOemHints.shouldShowKeepAliveHint(TargetExitCause(TargetExitCause.Kind.LOW_MEMORY, 0L, "x")))
        assertFalse(TargetExitOemHints.shouldShowKeepAliveHint(TargetExitCause(TargetExitCause.Kind.CRASH, 0L, "x")))
    }

    @Test
    fun notificationResFor_matchesCauseKind() {
        assertEquals(
            R.string.notification_target_gone_background_kill,
            TargetExitOemHints.notificationResFor(TargetExitCause(TargetExitCause.Kind.BACKGROUND_KILL, 0L, "x")),
        )
        assertEquals(
            R.string.notification_target_gone_background_kill,
            TargetExitOemHints.notificationResFor(TargetExitCause(TargetExitCause.Kind.FORCE_STOPPED, 0L, "AutoLockOffClean")),
        )
        assertEquals(
            R.string.notification_target_gone_aborted,
            TargetExitOemHints.notificationResFor(TargetExitCause(TargetExitCause.Kind.FORCE_STOPPED, 0L, "single-cleaner")),
        )
        assertEquals(
            R.string.notification_target_gone_low_memory,
            TargetExitOemHints.notificationResFor(TargetExitCause(TargetExitCause.Kind.LOW_MEMORY, 0L, "x")),
        )
        assertEquals(
            R.string.notification_target_gone_crash,
            TargetExitOemHints.notificationResFor(TargetExitCause(TargetExitCause.Kind.CRASH, 0L, "x")),
        )
        assertEquals(
            R.string.notification_target_gone_aborted,
            TargetExitOemHints.notificationResFor(null),
        )
    }
}
