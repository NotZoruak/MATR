package com.aliothmoon.maafw.schedule

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.time.DayOfWeek
import java.time.LocalTime
import java.time.ZoneId
import java.time.ZonedDateTime

class ScheduleDaemonPlanTest {

    @Test
    fun `planEntries merges pending and future triggers within horizon and respects caps`() {
        val now = 1_700_000_000_000L
        val enabledA = ScheduleStrategy(id = "a", name = "A", enabled = true)
        val enabledB = ScheduleStrategy(id = "b", name = "B", enabled = true)
        val disabled = ScheduleStrategy(id = "off", name = "Off", enabled = false)
        val badId = ScheduleStrategy(id = "bad,id", name = "Bad", enabled = true)

        val entries = ScheduleDaemonSync.planEntries(
            strategies = listOf(enabledA, enabledB, disabled, badId),
            nowMs = now,
            pending = { s -> if (s.id == "a") listOf(now - 30_000L) else emptyList() },
            startAfter = { now },
            nextAfter = { s, after ->
                when (s.id) {
                    "a" -> after + 3_600_000L
                    // 超出 8 天窗口应停止
                    "b" -> if (after == now) now + 60_000L else now + ScheduleDaemonSync.HORIZON_MS + 1L
                    else -> after + 60_000L
                }
            },
        )

        // a: 1 pending + 4 future; b: 1 future; disabled/badId ignored
        assertEquals(6, entries.size)
        assertEquals("a", entries[0].strategyId)
        assertEquals(now - 30_000L, entries[0].scheduledTimeMs)
        assertEquals("b", entries[1].strategyId)
        assertEquals(now + 60_000L, entries[1].scheduledTimeMs)
        assertTrue(entries.zipWithNext().all { (x, y) -> x.scheduledTimeMs <= y.scheduledTimeMs })
    }

    @Test
    fun `planEntries caps total size at MAX_ENTRIES`() {
        val now = 1_700_000_000_000L
        val strategies = (1..30).map { ScheduleStrategy(id = "s$it", name = "S$it", enabled = true) }

        val entries = ScheduleDaemonSync.planEntries(
            strategies = strategies,
            nowMs = now,
            pending = { emptyList() },
            startAfter = { now },
            nextAfter = { _, after -> after + 60_000L },
        )

        assertEquals(ScheduleDaemonSync.MAX_ENTRIES, entries.size)
    }

    @Test
    fun `isTriggerTime validates FIXED_TIME and INTERVAL schedules`() {
        val zone = ZoneId.systemDefault()
        val mondayEight = ZonedDateTime.of(2026, 6, 1, 8, 30, 0, 0, zone)
        assertEquals(DayOfWeek.MONDAY, mondayEight.dayOfWeek)
        val mondayMs = mondayEight.toInstant().toEpochMilli()

        val fixed = ScheduleStrategy(
            id = "fixed",
            name = "Fixed",
            scheduleType = ScheduleType.FIXED_TIME,
            daysOfWeek = setOf(DayOfWeek.MONDAY),
            executionTimes = listOf(LocalTime.of(8, 30)),
        )
        assertTrue(ScheduleAlarmManager.isTriggerTime(fixed, mondayMs))
        assertFalse(ScheduleAlarmManager.isTriggerTime(fixed, mondayEight.plusMinutes(1).toInstant().toEpochMilli()))
        assertFalse(ScheduleAlarmManager.isTriggerTime(fixed, mondayEight.plusDays(1).toInstant().toEpochMilli()))
        assertFalse(ScheduleAlarmManager.isTriggerTime(fixed, 0L))

        val interval = ScheduleStrategy(
            id = "interval",
            name = "Interval",
            scheduleType = ScheduleType.INTERVAL,
            startTimeMs = mondayMs,
            intervalDays = 1,
            intervalHours = 2,
        )
        val stepMs = (1 * 24L + 2L) * 3_600_000L
        assertTrue(ScheduleAlarmManager.isTriggerTime(interval, mondayMs))
        assertTrue(ScheduleAlarmManager.isTriggerTime(interval, mondayMs + stepMs * 3))
        assertFalse(ScheduleAlarmManager.isTriggerTime(interval, mondayMs - stepMs))
        assertFalse(ScheduleAlarmManager.isTriggerTime(interval, mondayMs + stepMs + 60_000L))
    }
}
