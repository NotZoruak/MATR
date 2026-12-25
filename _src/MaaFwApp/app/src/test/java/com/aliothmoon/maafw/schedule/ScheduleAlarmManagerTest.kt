package com.aliothmoon.maafw.schedule

import android.app.AlarmManager
import android.app.PendingIntent
import android.content.Context
import android.os.SystemClock
import android.provider.Settings
import com.aliothmoon.maafw.FakeSharedPreferences
import com.aliothmoon.maafw.root.ScheduleWakePlan
import io.mockk.clearStaticMockk
import io.mockk.every
import io.mockk.mockk
import io.mockk.mockkStatic
import io.mockk.unmockkStatic
import io.mockk.verify
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.currentTime
import kotlinx.coroutines.test.runTest
import org.junit.AfterClass
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotSame
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.BeforeClass
import org.junit.Test
import java.time.DayOfWeek
import java.time.ZonedDateTime

/** 漏触发账本：正常链挂上的触发点、闹钟到达的触发点，换新触发点时据此判漏 */
@OptIn(ExperimentalCoroutinesApi::class)
class ScheduleAlarmManagerTest {

    private val platformAlarms = mockk<AlarmManager>(relaxed = true)
    private val ledger = FakeSharedPreferences()
    private val prefsByName = mutableMapOf<String, FakeSharedPreferences>("schedule_alarm_ledger" to ledger)
    private val context = mockk<Context> {
        every { getSystemService(Context.ALARM_SERVICE) } returns platformAlarms
        every { getSharedPreferences(any(), any()) } answers {
            prefsByName.getOrPut(firstArg()) { FakeSharedPreferences() }
        }
    }
    private lateinit var alarms: ScheduleAlarmManager
    private val jobSyncStates = mutableListOf<Boolean>()

    /** 同一 requestCode 在作废之前一直是同一个对象，与系统一致 */
    private val pendingIntents = mutableMapOf<Int, PendingIntent>()

    private fun newPendingIntent(code: Int): PendingIntent = mockk<PendingIntent> {
        every { cancel() } answers { pendingIntents.remove(code) }
    }.also { pendingIntents[code] = it }

    private fun armSlot(id: String): PendingIntent = newPendingIntent(id.hashCode() and 0x7FFFFFFF)

    private val hourly = ScheduleStrategy(
        id = "hourly",
        name = "Hourly",
        scheduleType = ScheduleType.INTERVAL,
        startTimeMs = System.currentTimeMillis() - 7_200_000L,
        intervalHours = 1,
    )

    @Before
    fun setUp() {
        clearStaticMockk(PendingIntent::class, SystemClock::class, Settings.Global::class)
        pendingIntents.clear()
        every { PendingIntent.getBroadcast(any(), any(), any(), any()) } answers {
            val code = secondArg<Int>()
            val noCreate = (arg<Int>(3) and PendingIntent.FLAG_NO_CREATE) != 0
            pendingIntents[code] ?: if (noCreate) null else newPendingIntent(code)
        }
        every { SystemClock.elapsedRealtime() } returns 30L * 86_400_000L
        jobSyncStates.clear()
        alarms = ScheduleAlarmManager(context) { jobSyncStates += it }
    }

    @Test
    fun missedOnlyAfterGraceAndWhenNotFired() {
        val armed = 1_000_000_000L
        val late = armed + ScheduleAlarmManager.MISSED_GRACE_MS
        assertFalse(ScheduleAlarmManager.isMissed(0L, 0L, late + 1, ScheduleAlarmManager.MISSED_GRACE_MS))
        assertFalse(ScheduleAlarmManager.isMissed(armed, 0L, late, ScheduleAlarmManager.MISSED_GRACE_MS))
        assertTrue(ScheduleAlarmManager.isMissed(armed, 0L, late + 1, ScheduleAlarmManager.MISSED_GRACE_MS))
        assertTrue(ScheduleAlarmManager.isMissed(armed, armed - 1, late + 1, ScheduleAlarmManager.MISSED_GRACE_MS))
        assertFalse(ScheduleAlarmManager.isMissed(armed, armed, late + 1, ScheduleAlarmManager.MISSED_GRACE_MS))
    }

    @Test
    fun rearmingOverAnUnfiredSlotQueuesItAsMissed() {
        val stale = System.currentTimeMillis() - 3_600_000L
        ledger.data["armed:${hourly.id}"] = stale

        alarms.scheduleNext(hourly)
        assertEquals(
            listOf(ScheduleAlarmManager.MissedTrigger(hourly.id, stale, rebooted = false)),
            alarms.drainMissed(),
        )
        assertTrue(alarms.drainMissed().isEmpty())

        // 之后别的触发点到了：照报
        ledger.data["armed:${hourly.id}"] = stale
        alarms.scheduleNext(hourly)
        alarms.markFired(hourly.id, stale + 3_600_000L)
        assertEquals(1, alarms.drainMissed().size)

        // 同一触发点晚到：不报
        alarms.markFired(hourly.id, stale - 1)
        ledger.data["armed:${hourly.id}"] = stale
        alarms.scheduleNext(hourly)
        alarms.markFired(hourly.id, stale)
        assertTrue(alarms.drainMissed().isEmpty())
    }

    @Test
    fun bootAfterTheTriggerMarksItRebooted() {
        val stale = System.currentTimeMillis() - 3_600_000L
        // 半小时前开机，触发点在那之前
        every { SystemClock.elapsedRealtime() } returns 1_800_000L
        ledger.data["armed:${hourly.id}"] = stale

        alarms.scheduleNext(hourly)

        assertEquals(listOf(ScheduleAlarmManager.MissedTrigger(hourly.id, stale, rebooted = true)), alarms.drainMissed())
    }

    /** 整批重排先撤槽位再排下一环，旧触发点要留到判完漏触发 */
    @Test
    fun rescheduleAllJudgesTheOldSlotBeforeReplacingIt() {
        val stale = System.currentTimeMillis() - 3_600_000L
        ledger.data["armed:${hourly.id}"] = stale

        alarms.rescheduleAll(listOf(hourly))

        assertEquals(1, alarms.drainMissed().size)
        assertTrue((ledger.data["armed:${hourly.id}"] as Long) > System.currentTimeMillis())
    }

    @Test
    fun disablingOrFailingToRescheduleClearsArmedSlot() {
        ledger.data["armed:${hourly.id}"] = 1L
        alarms.cancel(hourly.id)
        assertFalse(ledger.data.containsKey("armed:${hourly.id}"))

        ledger.data["armed:${hourly.id}"] = System.currentTimeMillis() + 3_600_000L
        every { platformAlarms.setExactAndAllowWhileIdle(any(), any(), any()) } throws SecurityException("revoked")
        alarms.scheduleNext(hourly)
        assertFalse(ledger.data.containsKey("armed:${hourly.id}"))
        assertTrue(alarms.drainMissed().isEmpty())
    }

    /** 编辑保存：挂着的重试补的是错过的那一次，留着；没有才撤了重排，旧触发点一起撤 */
    @Test
    fun editKeepsAPendingRetryOtherwiseRearms() {
        val now = System.currentTimeMillis()
        ledger.data["retry:${hourly.id}"] = PendingRetry(now - 60_000L, retryCount = 1, triggerMs = now + 60_000L).encode()
        ledger.data["armed:${hourly.id}"] = now - 60_000L

        alarms.replace(hourly)
        assertTrue(ledger.data.containsKey("retry:${hourly.id}"))
        assertEquals(now - 60_000L, ledger.data["armed:${hourly.id}"])

        ledger.data.remove("retry:${hourly.id}")
        alarms.replace(hourly)
        assertTrue((ledger.data["armed:${hourly.id}"] as Long) > now)
        assertTrue(alarms.drainMissed().isEmpty())
    }

    @Test
    fun forgetDropsTheWholeLedgerOfAStrategy() {
        ledger.data["armed:${hourly.id}"] = 1L
        ledger.data["parked:${hourly.id}"] = 1L
        ledger.data["fired:${hourly.id}"] = 1L
        ledger.data["delivered:${hourly.id}"] = 1L

        alarms.forget(hourly.id)

        assertTrue(ledger.data.keys.none { it.endsWith(hourly.id) })
    }

    private fun enableDaemonWindow() {
        every { context.contentResolver } returns mockk()
        every { Settings.Global.getInt(any(), Settings.Global.BOOT_COUNT, any()) } returns 7
        ScheduleDaemonEntry.setEnabled(context, true)
        ScheduleDaemonEntry.markPlanSynced(context, hasEntries = true)
    }

    /** 两个时刻都在守护进程的 20 分钟宽限内，关闭守护后都已超过普通的 10 分钟宽限。 */
    private fun parkTwoFixedPoints(): Pair<ScheduleStrategy, List<Long>> {
        enableDaemonWindow()
        val now = ZonedDateTime.now().withSecond(0).withNano(0)
        val times = listOf(now.minusMinutes(17), now.minusMinutes(12))
        val rule = ScheduleStrategy(
            id = "twice",
            name = "Twice",
            daysOfWeek = DayOfWeek.values().toSet(),
            executionTimes = times.map { it.toLocalTime() }.sorted(),
        )
        val due = times.map { it.toInstant().toEpochMilli() }
        // 升级前已有一个暂存点，启动重排又换下了第二个。
        ledger.data["parked:${rule.id}"] = due.first()
        ledger.data["armed:${rule.id}"] = due.last()
        alarms.rescheduleAll(listOf(rule))
        assertTrue(alarms.drainMissed().isEmpty())
        return rule to due
    }

    @Test
    fun consecutiveParkedPointsSurviveRestartAndAreReportedOnceEach() {
        val (rule, due) = parkTwoFixedPoints()
        alarms = ScheduleAlarmManager(context) { jobSyncStates += it }
        val now = System.currentTimeMillis()
        assertEquals(due, alarms.pendingTriggers(rule.id, now - ScheduleWakePlan.MAX_CATCHUP_MS, now).sorted())

        ScheduleDaemonEntry.setEnabled(context, false)
        alarms.reconcile(listOf(rule))
        assertEquals(due, alarms.drainMissed().map { it.scheduledTimeMs })
        assertEquals(due, alarms.pendingTriggers(rule.id, now - ScheduleWakePlan.MAX_CATCHUP_MS, now).sorted())
        alarms.rescheduleAll(listOf(rule))
        assertTrue(alarms.drainMissed().isEmpty())
    }

    @Test
    fun lateDeliveryOfSecondPointDoesNotEraseTheFirst() {
        val (rule, due) = parkTwoFixedPoints()
        ScheduleTriggerClaim.claim(context, rule.id, due.last())
        ScheduleTriggerClaim.markStarted(context, rule.id, due.last(), ScheduleTriggerSource.ALARM)
        ScheduleDaemonEntry.setEnabled(context, false)
        alarms.reconcile(listOf(rule))
        assertEquals(listOf(due.first()), alarms.drainMissed().map { it.scheduledTimeMs })
    }

    @Test
    fun refusedDaemonWakeRestoresOnlyItsOwnPoint() {
        val (rule, due) = parkTwoFixedPoints()
        val previous = ScheduleAlarmManager.firedAt(context, rule.id)
        assertTrue(ScheduleTriggerClaim.claim(context, rule.id, due.first()))
        ScheduleAlarmManager.undoFired(context, rule.id, due.first(), previous)
        ScheduleDaemonEntry.setEnabled(context, false)
        alarms.reconcile(listOf(rule))
        assertEquals(due, alarms.drainMissed().map { it.scheduledTimeMs })
    }

    @Test
    fun cancellingRuleDropsAllParkedPoints() {
        val (rule, _) = parkTwoFixedPoints()
        alarms.cancel(rule.id)
        val now = System.currentTimeMillis()
        assertTrue(alarms.pendingTriggers(rule.id, now - ScheduleWakePlan.MAX_CATCHUP_MS, now).isEmpty())
        ScheduleDaemonEntry.setEnabled(context, false)
        alarms.rescheduleAll(listOf(rule))
        assertTrue(alarms.drainMissed().isEmpty())
    }

    /** 宽限期内重排换下旧触发点，再缩短宽限以触发结算。 */
    private fun parkThenExpire(): Long {
        enableDaemonWindow()
        val due = System.currentTimeMillis() - 15 * 60_000L
        ledger.data.remove("fired:${hourly.id}")
        ledger.data["armed:${hourly.id}"] = due
        assertTrue(alarms.scheduleNext(hourly))
        assertTrue(alarms.drainMissed().isEmpty())
        assertEquals(listOf(due), alarms.pendingTriggers(hourly.id, due - 1, due))
        ScheduleDaemonEntry.setEnabled(context, false)
        return due
    }

    @Test
    fun pointReplacedWithinGraceIsReportedOnceAfterGrace() {
        listOf<() -> Unit>(
            { alarms.reconcile(listOf(hourly)) },
            { alarms.rescheduleAll(listOf(hourly)) },
            { alarms.markFired(hourly.id, System.currentTimeMillis()) },
            // 生产路径都先认领，写完 fired: 再看就分不清了
            { ScheduleTriggerClaim.claim(context, hourly.id, System.currentTimeMillis()) },
        ).forEach { settle ->
            val expired = parkThenExpire()
            settle()
            assertEquals(
                listOf(ScheduleAlarmManager.MissedTrigger(hourly.id, expired, rebooted = false)),
                alarms.drainMissed(),
            )
            alarms.rescheduleAll(listOf(hourly))
            assertTrue(alarms.drainMissed().isEmpty())
        }
    }

    @Test
    fun replacedPointThatFiredLateIsNotReported() {
        val expired = parkThenExpire()
        alarms.markFired(hourly.id, expired)
        alarms.rescheduleAll(listOf(hourly))
        alarms.reconcile(listOf(hourly))
        assertTrue(alarms.drainMissed().isEmpty())
    }

    @Test
    fun parkedPointOutlivesALaterFiringAndIsStillReported() {
        enableDaemonWindow()
        val now = System.currentTimeMillis()
        val expired = now - 15 * 60_000L
        ledger.data["parked:${hourly.id}"] = expired
        ScheduleTriggerClaim.claim(context, hourly.id, now)
        alarms.reconcile(listOf(hourly))
        assertTrue(alarms.drainMissed().isEmpty())

        ScheduleDaemonEntry.setEnabled(context, false)
        alarms.reconcile(listOf(hourly))
        assertEquals(listOf(expired), alarms.drainMissed().map { it.scheduledTimeMs })
    }

    @Test
    fun daemonWindowPostponesTheMissedVerdict() {
        enableDaemonWindow()
        val now = System.currentTimeMillis()
        val late = now - 15 * 60_000L
        ledger.data["armed:${hourly.id}"] = late

        alarms.reconcile(listOf(hourly))
        assertTrue(alarms.drainMissed().isEmpty())
        assertEquals(late, ledger.data["armed:${hourly.id}"])

        alarms.rescheduleAll(listOf(hourly))
        assertTrue(alarms.drainMissed().isEmpty())
        assertEquals(listOf(late), alarms.pendingTriggers(hourly.id, now - ScheduleWakePlan.MAX_CATCHUP_MS, now))

        // 重启过、还没重推计划：守护进程不在，按平常的宽限判；判漏后仍留给它补
        every { Settings.Global.getInt(any(), Settings.Global.BOOT_COUNT, any()) } returns 8
        alarms.reconcile(listOf(hourly))
        assertEquals(listOf(late), alarms.drainMissed().map { it.scheduledTimeMs })
        assertEquals(listOf(late), alarms.pendingTriggers(hourly.id, now - ScheduleWakePlan.MAX_CATCHUP_MS, now))
    }

    @Test
    fun undoneClaimIsJudgedMissedAgain() {
        val now = System.currentTimeMillis()
        val due = now - ScheduleAlarmManager.MISSED_GRACE_MS - 60_000L
        ledger.data["fired:${hourly.id}"] = due - 3_600_000L
        ledger.data["armed:${hourly.id}"] = due
        val before = ScheduleAlarmManager.firedAt(context, hourly.id)
        ScheduleTriggerClaim.claim(context, hourly.id, due)
        ScheduleAlarmManager.undoFired(context, hourly.id, due, before)
        assertEquals(due - 3_600_000L, ledger.data["fired:${hourly.id}"])
        alarms.reconcile(listOf(hourly))
        assertEquals(listOf(due), alarms.drainMissed().map { it.scheduledTimeMs })

        // 认领的是已被换下的那个点：放回 parked:，仍能判漏
        ledger.data["parked:${hourly.id}"] = due
        ScheduleTriggerClaim.claim(context, hourly.id, due)
        assertFalse(ledger.data.containsKey("parked:${hourly.id}"))
        ScheduleAlarmManager.undoFired(context, hourly.id, due, before)
        alarms.reconcile(listOf(hourly))
        assertEquals(listOf(due), alarms.drainMissed().map { it.scheduledTimeMs })
    }

    /** 守护进程先补跑再续排：扣着的旧闹钟要作废，放出来时才不会带着下一次的时刻 */
    @Test
    fun rearmingRevokesTheIntentAHeldAlarmStillPointsAt() {
        assertTrue(alarms.scheduleNext(hourly))
        val held = pendingIntents.values.single()

        assertTrue(alarms.scheduleNext(hourly, afterEpochMs = ledger.data["armed:${hourly.id}"] as Long))

        verify(exactly = 1) { platformAlarms.cancel(held) }
        verify(exactly = 1) { held.cancel() }
        val next = pendingIntents.values.single()
        assertNotSame(held, next)
        verify(exactly = 1) { platformAlarms.setExactAndAllowWhileIdle(any(), any(), next) }
    }

    /** 压着的闹钟随回前台一起放出来：先让它认领，不抢着判漏 */
    @Test
    fun patrolLetsALateAlarmArriveBeforeJudgingIt() = runTest {
        val due = System.currentTimeMillis() - 3_600_000L
        ledger.data["armed:${hourly.id}"] = due
        armSlot(hourly.id)

        val patrol = launch { alarms.patrol { listOf(hourly) } }
        advanceTimeBy(ScheduleAlarmManager.LATE_DELIVERY_WAIT_MS - 1)
        verify(exactly = 0) { platformAlarms.cancel(any<PendingIntent>()) }
        assertEquals(due, ledger.data["armed:${hourly.id}"])

        assertTrue(ScheduleTriggerClaim.claim(context, hourly.id, due))
        patrol.join()

        assertTrue(alarms.drainMissed().isEmpty())
        assertTrue((ledger.data["armed:${hourly.id}"] as Long) > System.currentTimeMillis())
    }

    @Test
    fun processStartLeavesALateAlarmToThePatrol() = runTest {
        val due = System.currentTimeMillis() - 3_600_000L
        val other = hourly.copy(id = "other")
        val rules = listOf(hourly, other)
        ledger.data["armed:${hourly.id}"] = due
        val lateSlot = armSlot(hourly.id)
        val otherSlot = armSlot(other.id)

        alarms.rescheduleAll(rules, holdLate = true)
        assertEquals(due, ledger.data["armed:${hourly.id}"])
        assertTrue((ledger.data["armed:${other.id}"] as Long) > System.currentTimeMillis())
        verify(exactly = 0) { platformAlarms.cancel(lateSlot) }
        verify(exactly = 1) { platformAlarms.cancel(otherSlot) }

        val patrol = launch { alarms.patrol { rules } }
        advanceTimeBy(ScheduleAlarmManager.LATE_DELIVERY_WAIT_MS - 1)
        assertTrue(ScheduleTriggerClaim.claim(context, hourly.id, due))
        patrol.join()

        assertTrue(alarms.drainMissed().isEmpty())
        assertTrue((ledger.data["armed:${hourly.id}"] as Long) > System.currentTimeMillis())
    }

    @Test
    fun lateAlarmHeldAtProcessStartIsReportedOnceIfItNeverArrives() = runTest {
        val due = System.currentTimeMillis() - 3_600_000L
        ledger.data["armed:${hourly.id}"] = due

        alarms.rescheduleAll(listOf(hourly), holdLate = true)
        assertTrue(alarms.drainMissed().isEmpty())
        alarms.patrol { listOf(hourly) }

        assertEquals(listOf(due), alarms.drainMissed().map { it.scheduledTimeMs })
        assertTrue((ledger.data["armed:${hourly.id}"] as Long) > System.currentTimeMillis())
    }

    @Test
    fun triggerBeforeARebootIsNotHeldNorWaitedFor() = runTest {
        every { SystemClock.elapsedRealtime() } returns 1_800_000L
        val due = System.currentTimeMillis() - 3_600_000L

        ledger.data["armed:${hourly.id}"] = due
        alarms.rescheduleAll(listOf(hourly), holdLate = true)
        assertEquals(listOf(ScheduleAlarmManager.MissedTrigger(hourly.id, due, rebooted = true)), alarms.drainMissed())

        ledger.data["armed:${hourly.id}"] = due
        alarms.patrol { listOf(hourly) }
        assertEquals(0L, currentTime)
        assertTrue((ledger.data["armed:${hourly.id}"] as Long) > System.currentTimeMillis())
    }

    @Test
    fun patrolStillReportsAnAlarmThatNeverArrives() = runTest {
        val due = System.currentTimeMillis() - 3_600_000L
        ledger.data["armed:${hourly.id}"] = due

        assertEquals(1, alarms.patrol { listOf(hourly) })

        assertEquals(listOf(due), alarms.drainMissed().map { it.scheduledTimeMs })
        assertTrue((ledger.data["armed:${hourly.id}"] as Long) > System.currentTimeMillis())
    }

    @Test
    fun patrolUsesTheRulesAsOfAfterTheWait() = runTest {
        ledger.data["armed:${hourly.id}"] = System.currentTimeMillis() - 3_600_000L
        var rules = listOf(hourly)

        val patrol = launch { alarms.patrol { rules } }
        advanceTimeBy(1_000L)
        rules = listOf(hourly.copy(enabled = false))
        patrol.join()

        assertFalse(ledger.data.containsKey("armed:${hourly.id}"))
        assertTrue(alarms.drainMissed().isEmpty())
    }

    @Test
    fun patrolDoesNotWaitWithoutAnOverdueTrigger() = runTest {
        // 未挂载、宽限期内、到过没续排
        listOf(
            emptyMap(),
            mapOf("armed" to System.currentTimeMillis() - 60_000L),
            mapOf("armed" to System.currentTimeMillis() - 3_600_000L, "fired" to System.currentTimeMillis() - 3_600_000L),
        ).forEach { slots ->
            ledger.data.clear()
            slots.forEach { (key, value) -> ledger.data["$key:${hourly.id}"] = value }
            alarms.patrol { listOf(hourly) }
        }
        assertEquals(0L, currentTime)
    }

    /** 时间往回拨后重存规则，同一时刻被重挂、又被去重丢掉 */
    @Test
    fun redeliveredTriggerResumesTheChain() {
        val due = System.currentTimeMillis() - 1_000L
        ledger.data["armed:${hourly.id}"] = due
        ledger.data["fired:${hourly.id}"] = due

        alarms.resumeChain(hourly, due)

        assertTrue((ledger.data["armed:${hourly.id}"] as Long) > due)
        verify(exactly = 1) { platformAlarms.setExactAndAllowWhileIdle(any(), any(), any()) }
        assertTrue(alarms.drainMissed().isEmpty())

        // 已经续上，或挂着重试：槽位不动
        alarms.resumeChain(hourly, due)
        ledger.data["armed:${hourly.id}"] = due
        ledger.data["retry:${hourly.id}"] = PendingRetry(due, retryCount = 1, triggerMs = due + 60_000L).encode()
        alarms.resumeChain(hourly, due)
        verify(exactly = 1) { platformAlarms.setExactAndAllowWhileIdle(any(), any(), any()) }
    }

    @Test
    fun daemonPlanStartsAfterTheLastDeliveryWhenTheClockWentBack() {
        val now = System.currentTimeMillis()
        assertEquals(now, alarms.planStartMs(hourly.id, now))
        ledger.data["delivered:${hourly.id}"] = now - 60_000L
        assertEquals(now, alarms.planStartMs(hourly.id, now))
        ledger.data["delivered:${hourly.id}"] = now + 2 * 3_600_000L
        assertEquals(now + 2 * 3_600_000L, alarms.planStartMs(hourly.id, now))
    }

    @Test
    fun reconcileActionCoversAllStates() {
        val now = 1_000_000_000L
        val grace = ScheduleAlarmManager.MISSED_GRACE_MS

        assertEquals(
            ScheduleAlarmManager.ReconcileAction.REPAIR,
            ScheduleAlarmManager.reconcileAction(0L, 0L, now, hasPendingIntent = false, graceMs = grace),
        )
        assertEquals(
            ScheduleAlarmManager.ReconcileAction.REPAIR,
            ScheduleAlarmManager.reconcileAction(now - grace - 1, 0L, now, hasPendingIntent = true, graceMs = grace),
        )
        // 刚过点但在宽限期内（等待 ROM 延迟投递） -> 保持不动，严禁误杀
        assertEquals(
            ScheduleAlarmManager.ReconcileAction.KEEP,
            ScheduleAlarmManager.reconcileAction(now - 90_000L, 0L, now, hasPendingIntent = true, graceMs = grace),
        )
        assertEquals(
            ScheduleAlarmManager.ReconcileAction.KEEP,
            ScheduleAlarmManager.reconcileAction(now - grace, 0L, now, hasPendingIntent = false, graceMs = grace),
        )
        // 已 markFired 但未完成下次续排 -> 补挂
        assertEquals(
            ScheduleAlarmManager.ReconcileAction.REPAIR,
            ScheduleAlarmManager.reconcileAction(now - 30_000L, now - 30_000L, now, hasPendingIntent = false, graceMs = grace),
        )
        assertEquals(
            ScheduleAlarmManager.ReconcileAction.KEEP,
            ScheduleAlarmManager.reconcileAction(now + 60_000L, 0L, now, hasPendingIntent = true, graceMs = grace),
        )
        assertEquals(
            ScheduleAlarmManager.ReconcileAction.REPAIR,
            ScheduleAlarmManager.reconcileAction(now + 60_000L, 0L, now, hasPendingIntent = false, graceMs = grace),
        )
    }

    @Test
    fun reconcileRepairsBrokenStrategies_andKeepsHealthyDelayedOrPendingRetryAlarms() {
        val now = System.currentTimeMillis()
        val missed = hourly.copy(id = "missed", startTimeMs = now - 7_200_000L)
        val inGrace = hourly.copy(id = "in-grace", startTimeMs = now - 7_200_000L)
        val healthy = hourly.copy(id = "healthy", startTimeMs = now + 3_600_000L)
        val firedUnrearmed = hourly.copy(id = "fired-stuck", startTimeMs = now - 7_200_000L)
        val wipedPending = hourly.copy(id = "wiped-pi", startTimeMs = now + 3_600_000L)
        val retryAlive = hourly.copy(id = "retry-alive", startTimeMs = now - 7_200_000L)
        val retryWiped = hourly.copy(id = "retry-wiped", startTimeMs = now - 7_200_000L)
        val disabledStale = hourly.copy(id = "disabled", enabled = false)

        val slots = mutableMapOf<Int, PendingIntent>()
        fun slotFor(id: String): PendingIntent =
            slots.getOrPut(id.hashCode() and 0x7FFFFFFF) { mockk(relaxed = true) }

        val wipedCodes = setOf(
            "wiped-pi".hashCode() and 0x7FFFFFFF,
            "retry-wiped".hashCode() and 0x7FFFFFFF,
        )
        every { PendingIntent.getBroadcast(any(), any(), any(), any()) } answers {
            val code = secondArg<Int>()
            val flags = arg<Int>(3)
            val noCreate = (flags and PendingIntent.FLAG_NO_CREATE) != 0
            if (noCreate && code in wipedCodes) null else slots.getOrPut(code) { mockk(relaxed = true) }
        }

        ledger.data["armed:missed"] = now - 3_600_000L
        ledger.data["armed:in-grace"] = now - 90_000L
        ledger.data["armed:healthy"] = now + 3_600_000L
        ledger.data["armed:fired-stuck"] = now - 60_000L
        ledger.data["fired:fired-stuck"] = now - 60_000L
        ledger.data["armed:wiped-pi"] = now + 3_600_000L
        ledger.data["armed:retry-alive"] = now - 60_000L
        ledger.data["retry:retry-alive"] = PendingRetry(now - 60_000L, retryCount = 1, triggerMs = now + 30_000L).encode()
        ledger.data["armed:retry-wiped"] = now - 60_000L
        ledger.data["retry:retry-wiped"] = PendingRetry(now - 60_000L, retryCount = 2, triggerMs = now + 30_000L).encode()
        ledger.data["armed:disabled"] = now + 3_600_000L

        val repaired = alarms.reconcile(
            listOf(missed, inGrace, healthy, firedUnrearmed, wipedPending, retryAlive, retryWiped, disabledStale),
        )
        // missed + fired-stuck + wiped-pi + retry-wiped = 4
        assertEquals(4, repaired)

        // 仅 missed 入队漏触发
        assertEquals(listOf("missed"), alarms.drainMissed().map { it.strategyId })
        assertFalse(alarms.hasPendingMissed())

        // 宽限期、健康未来策略、在途重试绝不能被撤掉或重挂
        verify(exactly = 0) { platformAlarms.cancel(slotFor("in-grace")) }
        verify(exactly = 0) { platformAlarms.setExactAndAllowWhileIdle(any(), any(), slotFor("in-grace")) }
        verify(exactly = 0) { platformAlarms.cancel(slotFor("healthy")) }
        verify(exactly = 0) { platformAlarms.setExactAndAllowWhileIdle(any(), any(), slotFor("healthy")) }
        verify(exactly = 0) { platformAlarms.cancel(slotFor("retry-alive")) }
        verify(exactly = 0) { platformAlarms.setExactAndAllowWhileIdle(any(), any(), slotFor("retry-alive")) }

        // 受损四条全部补挂，禁用残留被清理
        verify(exactly = 1) { platformAlarms.setExactAndAllowWhileIdle(any(), any(), slotFor("missed")) }
        verify(exactly = 1) { platformAlarms.setExactAndAllowWhileIdle(any(), any(), slotFor("fired-stuck")) }
        verify(exactly = 1) { platformAlarms.setExactAndAllowWhileIdle(any(), any(), slotFor("wiped-pi")) }
        verify(exactly = 1) { platformAlarms.setExactAndAllowWhileIdle(any(), any(), slotFor("retry-wiped")) }
        verify(exactly = 1) { platformAlarms.cancel(slotFor("disabled")) }
        assertFalse(ledger.data.containsKey("armed:disabled"))
        assertTrue(ledger.data.containsKey("retry:retry-wiped"))

        // 仍有启用策略 -> 巡检 Job 保持开启；全禁用后再巡检 -> 关闭
        assertTrue(jobSyncStates.last())
        alarms.reconcile(listOf(disabledStale))
        assertFalse(jobSyncStates.last())
    }

    companion object {
        @JvmStatic
        @BeforeClass
        fun mockStatics() = mockkStatic(PendingIntent::class, SystemClock::class, Settings.Global::class)

        @JvmStatic
        @AfterClass
        fun unmockStatics() = unmockkStatic(PendingIntent::class, SystemClock::class, Settings.Global::class)
    }
}
