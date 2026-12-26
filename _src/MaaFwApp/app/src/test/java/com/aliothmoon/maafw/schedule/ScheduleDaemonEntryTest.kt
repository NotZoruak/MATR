package com.aliothmoon.maafw.schedule

import android.content.Context
import android.os.Bundle
import com.aliothmoon.maafw.FakeSharedPreferences
import com.aliothmoon.maafw.root.ScheduleWakeDaemon
import io.mockk.every
import io.mockk.just
import io.mockk.mockk
import io.mockk.mockkConstructor
import io.mockk.mockkObject
import io.mockk.runs
import io.mockk.unmockkConstructor
import io.mockk.unmockkObject
import io.mockk.verify
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Before
import org.junit.Test

class ScheduleDaemonEntryTest {

    private val due = System.currentTimeMillis() - 1_000L
    private val prefs = mutableMapOf<String, FakeSharedPreferences>()
    private val context = mockk<Context> {
        every { getSharedPreferences(any(), any()) } answers {
            prefs.getOrPut(firstArg()) { FakeSharedPreferences() }
        }
        every { contentResolver } returns mockk()
    }
    private var resultCode: Int? = null

    @Before
    fun setUp() {
        mockkConstructor(Bundle::class)
        every { anyConstructed<Bundle>().putInt(ScheduleWakeDaemon.KEY_RESULT, any()) } answers { resultCode = secondArg() }
        every { anyConstructed<Bundle>().putString(any(), any()) } just runs
        mockkObject(ScheduleTriggerClaim, ScheduleWakeLock)
        every { ScheduleWakeLock.acquire(any(), any()) } returns mockk(relaxed = true)
        every { ScheduleWakeLock.release(any()) } just runs
        every { ScheduleTriggerClaim.startService(any(), any(), any(), any(), any()) } just runs
        ScheduleDaemonEntry.setEnabled(context, true)
    }

    @After
    fun tearDown() {
        unmockkObject(ScheduleTriggerClaim, ScheduleWakeLock)
        unmockkConstructor(Bundle::class)
    }

    private fun knock(deadline: Long = System.currentTimeMillis() + 60_000L, via: String? = null): Int? {
        resultCode = null
        ScheduleDaemonEntry.onTrigger(
            context,
            mockk {
                every { getString(ScheduleWakeDaemon.KEY_STRATEGY_ID) } returns "daily"
                every { getLong(ScheduleWakeDaemon.KEY_SCHEDULED_TIME, 0L) } returns due
                every { getLong(ScheduleWakeDaemon.KEY_DEADLINE, 0L) } returns deadline
                every { getString(ScheduleWakeDaemon.KEY_VIA) } returns via
            },
        )
        return resultCode
    }

    private fun firedAt() = prefs["schedule_alarm_ledger"]?.data?.get("fired:daily")

    @Test
    fun `claims and starts with the source it was knocked through`() {
        assertEquals(ScheduleWakeDaemon.RESULT_CLAIMED, knock())
        assertEquals(ScheduleWakeDaemon.RESULT_CLAIMED, knock(via = ScheduleWakeDaemon.VIA_ACTIVITY))

        verify { ScheduleTriggerClaim.startService(context, "daily", due, 0, ScheduleTriggerSource.DAEMON) }
        verify { ScheduleTriggerClaim.startService(context, "daily", due, 0, ScheduleTriggerSource.DAEMON_ACTIVITY) }
        assertEquals(due, firedAt())
    }

    @Test
    fun `a call past its deadline is dropped without claiming`() {
        assertEquals(ScheduleWakeDaemon.RESULT_FAILED, knock(deadline = System.currentTimeMillis() - 1L))

        assertNull(firedAt())
        verify(exactly = 0) { ScheduleTriggerClaim.startService(any(), any(), any(), any(), any()) }
    }

    @Test
    fun `tells the daemon to stop once disabled`() {
        ScheduleDaemonEntry.setEnabled(context, false)

        assertEquals(ScheduleWakeDaemon.RESULT_STOP, knock())
        assertNull(firedAt())
    }

    @Test
    fun `reports already started without starting again`() {
        ScheduleTriggerClaim.markStarted(context, "daily", due, ScheduleTriggerSource.ALARM)

        assertEquals(ScheduleWakeDaemon.RESULT_ALREADY_STARTED, knock())
        verify(exactly = 0) { ScheduleTriggerClaim.startService(any(), any(), any(), any(), any()) }
    }

    @Test
    fun `rolls the claim back when the service is refused`() {
        prefs.getOrPut("schedule_alarm_ledger") { FakeSharedPreferences() }.data["fired:daily"] = due - 86_400_000L
        var firedAtStart: Any? = null
        every { ScheduleTriggerClaim.startService(any(), any(), any(), any(), any()) } answers {
            firedAtStart = firedAt()
            throw SecurityException("denied")
        }

        assertEquals(ScheduleWakeDaemon.RESULT_FAILED, knock())

        assertEquals(due, firedAtStart)
        assertEquals(due - 86_400_000L, firedAt())
        assertNull(ScheduleTriggerClaim.startedBy(context, "daily", due))
    }
}
