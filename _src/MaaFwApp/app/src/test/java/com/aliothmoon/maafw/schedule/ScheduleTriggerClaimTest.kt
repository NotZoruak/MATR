package com.aliothmoon.maafw.schedule

import android.content.Context
import com.aliothmoon.maafw.FakeSharedPreferences
import io.mockk.every
import io.mockk.mockk
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class ScheduleTriggerClaimTest {

    private val prefsByName = mutableMapOf<String, FakeSharedPreferences>()
    private val context = mockk<Context> {
        every { getSharedPreferences(any(), any()) } answers {
            prefsByName.getOrPut(firstArg()) { FakeSharedPreferences() }
        }
    }

    @Test
    fun `two-phase claim allows fallback until markStarted succeeds`() {
        val t = 1_700_000_060_000L

        assertTrue(ScheduleTriggerClaim.claim(context, "s1", t))
        // claim 记了 fired，但未 markStarted，另一通道仍可接手
        assertEquals(t, prefsByName["schedule_alarm_ledger"]?.data?.get("fired:s1"))
        assertNull(ScheduleTriggerClaim.startedBy(context, "s1", t))
        assertTrue(ScheduleTriggerClaim.claim(context, "s1", t))

        // 前台服务启动成功后再 markStarted：后续重复调用被拒
        ScheduleTriggerClaim.markStarted(context, "s1", t, ScheduleTriggerSource.DAEMON)
        assertFalse(ScheduleTriggerClaim.claim(context, "s1", t))
        assertEquals(ScheduleTriggerSource.DAEMON, ScheduleTriggerClaim.startedBy(context, "s1", t))

        // 不同计划时刻（即便更早，兼容时钟回拨）仍允许认领
        assertTrue(ScheduleTriggerClaim.claim(context, "s1", t - 60_000L))
        assertNull(ScheduleTriggerClaim.startedBy(context, "s1", t - 60_000L))
    }

    @Test
    fun `prune removes stale strategy keys and source tags`() {
        val t = 1_700_000_120_000L
        ScheduleTriggerClaim.markStarted(context, "keep", t, ScheduleTriggerSource.ALARM)
        ScheduleTriggerClaim.markStarted(context, "gone", t, ScheduleTriggerSource.DAEMON_ACTIVITY)

        ScheduleTriggerClaim.prune(context, setOf("keep"))

        assertEquals(ScheduleTriggerSource.ALARM, ScheduleTriggerClaim.startedBy(context, "keep", t))
        assertNull(ScheduleTriggerClaim.startedBy(context, "gone", t))
        val startedData = prefsByName["schedule_started"]!!.data
        assertFalse(startedData.containsKey("gone"))
        assertFalse(startedData.containsKey("gone#src"))
    }
}
