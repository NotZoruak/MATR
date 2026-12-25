package com.aliothmoon.maafw.root

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class ScheduleWakePlanTest {

    @Test
    fun `serialize and parse round-trip sorts entries chronologically`() {
        val plan = ScheduleWakePlan(
            123L,
            0,
            "/data/app/base.apk",
            listOf(
                ScheduleWakePlan.Entry("b", 2_000_000L),
                ScheduleWakePlan.Entry("a", 1_000_000L),
            ),
        )
        val parsed = ScheduleWakePlan.parse(plan.serialize())
        assertEquals(plan, parsed)
        assertEquals(listOf("a", "b"), parsed!!.entries.map { it.strategyId })
        assertEquals(1_000_000L + ScheduleWakePlan.GRACE_MS, parsed.entries[0].wakeAtMs())
    }

    @Test
    fun `empty entries serialize and parse cleanly`() {
        val plan = ScheduleWakePlan(5L, 10, "/data/app/base.apk", emptyList())
        val parsed = ScheduleWakePlan.parse(plan.serialize())
        assertEquals(plan, parsed)
        assertTrue(parsed!!.entries.isEmpty())
    }

    @Test
    fun `parse rejects bad headers missing required fields or malformed numbers`() {
        assertNull(ScheduleWakePlan.parse(null))
        assertNull(ScheduleWakePlan.parse(""))
        assertNull(ScheduleWakePlan.parse("wrong-header\nversionCode=1\nuser=0\napk=/a.apk\n"))
        assertNull(ScheduleWakePlan.parse("maafw-sched-plan 1\nuser=0\napk=/a.apk\n"))
        assertNull(ScheduleWakePlan.parse("maafw-sched-plan 1\nversionCode=1\napk=/a.apk\n"))
        assertNull(ScheduleWakePlan.parse("maafw-sched-plan 1\nversionCode=1\nuser=0\napk=   \n"))
        assertNull(ScheduleWakePlan.parse("maafw-sched-plan 1\nversionCode=abc\nuser=0\napk=/a.apk\n"))
    }

    @Test
    fun `invalid entry ids and timestamps are skipped`() {
        assertFalse(ScheduleWakePlan.Entry.isValidId(""))
        assertFalse(ScheduleWakePlan.Entry.isValidId("a,b"))
        assertFalse(ScheduleWakePlan.Entry.isValidId("a\nb"))
        assertFalse(ScheduleWakePlan.Entry.isValidId("x".repeat(129)))
        assertTrue(ScheduleWakePlan.Entry.isValidId("x".repeat(128)))

        val raw = """
            maafw-sched-plan 1
            versionCode=1
            user=0
            apk=/a.apk
            entry=bad,0
            entry=bad,-5
            entry=ok,1000
            entry=,2000
            entry=nope,notnum
        """.trimIndent()
        val parsed = ScheduleWakePlan.parse(raw)!!
        assertEquals(listOf(ScheduleWakePlan.Entry("ok", 1000L)), parsed.entries)
    }

    @Test
    fun `firstPending and expired partition around MAX_CATCHUP_MS and handled set`() {
        val now = 10_000_000L
        val tooOld = ScheduleWakePlan.Entry("old", now - ScheduleWakePlan.MAX_CATCHUP_MS - 1L)
        val handledEntry = ScheduleWakePlan.Entry("done", now - 60_000L)
        val atBoundary = ScheduleWakePlan.Entry("edge", now - ScheduleWakePlan.MAX_CATCHUP_MS)
        val future = ScheduleWakePlan.Entry("next", now + 60_000L)
        val plan = ScheduleWakePlan(1L, 0, "/a.apk", listOf(future, tooOld, handledEntry, atBoundary))

        val handled = setOf(handledEntry.key())
        assertEquals(listOf(tooOld), plan.expired(now, handled))
        assertEquals(atBoundary, plan.firstPending(now, handled))
        assertEquals(future, plan.firstPending(now, handled + atBoundary.key()))
        assertNull(plan.firstPending(now, handled + atBoundary.key() + future.key()))
    }

    @Test
    fun `path and lock helpers format userId consistently`() {
        assertEquals("sched/u0", ScheduleWakePlan.dirName(0))
        assertEquals("sched/u999", ScheduleWakePlan.dirName(999))
        assertEquals("sched_daemon_u10.log", ScheduleWakePlan.logFileName(10))
        assertEquals(
            listOf("sched_daemon_u10.log.old", "sched_daemon_u10.log"),
            ScheduleWakePlan.logFileNames(10),
        )
        assertEquals("4321 77\n", ScheduleWakePlan.lockState(4321, 77L))
    }
}
