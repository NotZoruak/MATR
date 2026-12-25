package com.aliothmoon.maafw.remote.recovery

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class RecoveryExecutorTest {

    private class FakeActions(
        var displayOk: Boolean = true,
        var panelOk: Boolean = true,
        var xmsfOk: Boolean = true,
        var touchDisableOk: Boolean = true,
    ) : RecoveryActions {
        val calls = mutableListOf<String>()

        override fun clearForcedDisplaySize(): Boolean {
            calls += "display"
            return displayOk
        }

        override fun restorePanelIfAwake(): Boolean {
            calls += "panel"
            return panelOk
        }

        override fun restoreXmsf(): Boolean {
            calls += "xmsf"
            return xmsfOk
        }

        override fun restoreTouchDisableMode(value: String): Boolean {
            calls += "touch_disable_mode:$value"
            return touchDisableOk
        }
    }

    @Test
    fun `same boot recovers all four dirty flags and returns empty journal`() {
        val actions = FakeActions()
        val journal = RecoveryJournal(
            ownerPid = 100,
            bootId = "boot-1",
            displaySizeForced = true,
            panelOff = true,
            xmsfCut = true,
            touchDisableModeRestoreValue = "1",
        )

        val remaining = RecoveryExecutor.recover(journal, "boot-1", actions)

        assertTrue(remaining.isEmpty)
        assertNull(remaining.touchDisableModeRestoreValue)
        assertEquals(listOf("display", "panel", "xmsf", "touch_disable_mode:1"), actions.calls)
    }

    @Test
    fun `across reboot recovers displaySizeForced and touchDisableMode but skips panel and xmsf`() {
        val actions = FakeActions()
        val journal = RecoveryJournal(
            ownerPid = 100,
            bootId = "boot-old",
            displaySizeForced = true,
            panelOff = true,
            xmsfCut = true,
            touchDisableModeRestoreValue = "1",
        )

        val remaining = RecoveryExecutor.recover(journal, "boot-new", actions)

        assertTrue(remaining.isEmpty)
        assertEquals(listOf("display", "touch_disable_mode:1"), actions.calls)
    }

    @Test
    fun `partial failures stay recorded in remaining journal while successful steps clear`() {
        val actions = FakeActions(displayOk = true, panelOk = false, xmsfOk = true, touchDisableOk = false)
        val journal = RecoveryJournal(
            ownerPid = 100,
            bootId = "boot-1",
            displaySizeForced = true,
            panelOff = true,
            xmsfCut = true,
            touchDisableModeRestoreValue = "1",
        )

        val remaining = RecoveryExecutor.recover(journal, "boot-1", actions)

        assertFalse(remaining.isEmpty)
        assertFalse(remaining.displaySizeForced)
        assertTrue(remaining.panelOff)
        assertFalse(remaining.xmsfCut)
        assertEquals("1", remaining.touchDisableModeRestoreValue)
        assertEquals(0, remaining.ownerPid)
    }
}
