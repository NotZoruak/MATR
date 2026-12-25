package com.aliothmoon.maafw.schedule

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.os.PowerManager
import androidx.core.content.ContextCompat
import com.aliothmoon.maafw.notification.NotificationCenter
import com.aliothmoon.maafw.notification.ScheduleNotice
import io.mockk.coEvery
import io.mockk.coVerify
import io.mockk.coVerifyOrder
import io.mockk.every
import io.mockk.just
import io.mockk.mockk
import io.mockk.mockkObject
import io.mockk.mockkStatic
import io.mockk.runs
import io.mockk.spyk
import io.mockk.unmockkObject
import io.mockk.unmockkStatic
import io.mockk.verify
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import org.junit.After
import org.junit.Before
import org.junit.Test
import org.koin.core.context.startKoin
import org.koin.core.context.stopKoin
import org.koin.dsl.module

class ScheduleReceiverTest {

    private val due = 1_700_000_000_000L
    private val strategy = mockk<ScheduleStrategy>(relaxed = true) {
        every { id } returns "daily"
        every { name } returns "每日"
    }
    private val lock = mockk<PowerManager.WakeLock>(relaxed = true) { every { isHeld } returns true }
    private val context = mockk<Context>()
    private val serviceIntent = mockk<Intent>()
    private val alarms = mockk<ScheduleAlarmManager>(relaxed = true)
    private val store = mockk<ScheduleStrategyStore>(relaxed = true) {
        every { isLoaded } returns MutableStateFlow(true)
        coEvery { findById("daily") } returns strategy
    }
    private val triggerLog = mockk<ScheduleTriggerLog>(relaxed = true)
    private val notifications = mockk<NotificationCenter>(relaxed = true)

    @Before
    fun setUp() {
        mockkObject(ScheduleTriggerClaim, ScheduleWakeLock, ScheduleExecutionService.Companion)
        every { ScheduleTriggerClaim.claim(any(), any(), any()) } returns true
        every { ScheduleTriggerClaim.markStarted(any(), any(), any(), any()) } just runs
        every { ScheduleWakeLock.acquire(any(), any()) } returns lock
        every { ScheduleWakeLock.release(any()) } just runs
        every { ScheduleExecutionService.triggerIntent(any(), any(), any(), any(), any()) } returns serviceIntent
        mockkStatic(ContextCompat::class)
        every { ContextCompat.startForegroundService(any(), any()) } just runs
        startKoin {
            modules(
                module {
                    single { alarms }
                    single { store }
                    single { triggerLog }
                    single { notifications }
                },
            )
        }
    }

    @After
    fun tearDown() {
        stopKoin()
        unmockkStatic(ContextCompat::class)
        unmockkObject(ScheduleTriggerClaim, ScheduleWakeLock, ScheduleExecutionService.Companion)
    }

    private fun alarm(retryCount: Int = 0) = mockk<Intent> {
        every { action } returns ScheduleAlarmManager.ACTION_SCHEDULE_TRIGGER
        every { getStringExtra(ScheduleAlarmManager.EXTRA_STRATEGY_ID) } returns "daily"
        every { getLongExtra(ScheduleAlarmManager.EXTRA_SCHEDULED_TIME, 0L) } returns due
        every { getIntExtra(ScheduleAlarmManager.EXTRA_RETRY_COUNT, 0) } returns retryCount
    }

    private fun receiveRejected() {
        every { ContextCompat.startForegroundService(any(), any()) } throws SecurityException("denied")
        receiveAsync()
    }

    /** 走 goAsync 的分支：等它交还广播 */
    private fun receiveAsync() = runBlocking {
        val finished = CompletableDeferred<Unit>()
        val receiver = spyk(ScheduleReceiver())
        every { receiver.goAsync() } returns mockk<BroadcastReceiver.PendingResult> {
            every { finish() } answers { finished.complete(Unit) }
        }
        receiver.onReceive(context, alarm())
        withTimeout(5_000L) { finished.await() }
    }

    @Test
    fun `rejected service rearms the chain before recording the failure`() {
        receiveRejected()

        coVerifyOrder {
            alarms.markDelivered("daily", due)
            alarms.scheduleNext(strategy, due)
            store.recordTrigger("daily", TriggerResult.FAILED_SERVICE_START, "denied", any())
            triggerLog.append(match { it.result == TriggerResult.FAILED_SERVICE_START && it.scheduledAt == due })
            notifications.onScheduleNotStarted("每日", any(), ScheduleNotice.FAILED)
        }
        verify(exactly = 0) { alarms.scheduleRetry(any(), any(), any()) }
        verify(exactly = 0) { ScheduleTriggerClaim.markStarted(any(), any(), any(), any()) }
        verify(exactly = 1) { ScheduleWakeLock.release(lock) }
    }

    @Test
    fun `failure to record does not break the chain`() {
        coEvery { store.recordTrigger(any(), any(), any(), any()) } throws IllegalStateException("disk full")

        receiveRejected()

        verify(exactly = 1) { alarms.scheduleNext(strategy, due) }
        verify(exactly = 1) { ScheduleWakeLock.release(lock) }
    }

    @Test
    fun `rejected service for a deleted rule only drops its slots`() {
        coEvery { store.findById("daily") } returns null

        receiveRejected()

        verify(exactly = 1) { alarms.forget("daily") }
        coVerify(exactly = 0) { triggerLog.append(any()) }
    }

    @Test
    fun `started alarm is marked for the daemon`() {
        ScheduleReceiver().onReceive(context, alarm())

        verify(exactly = 1) { ContextCompat.startForegroundService(context, serviceIntent) }
        verify(exactly = 1) { ScheduleTriggerClaim.markStarted(context, "daily", due, ScheduleTriggerSource.ALARM) }
    }

    @Test
    fun `alarm arriving after the daemon started is dropped but its own retry still runs`() {
        every { ScheduleTriggerClaim.claim(context, "daily", due) } returns false
        every { ScheduleTriggerClaim.startedBy(context, "daily", due) } returns ScheduleTriggerSource.DAEMON

        receiveAsync()
        verify(exactly = 0) { ContextCompat.startForegroundService(any(), any()) }
        // 时间往回拨后重存规则也走这里，那时没有别人续排
        verify(exactly = 1) { alarms.resumeChain(strategy, due) }

        ScheduleReceiver().onReceive(context, alarm(retryCount = 1))
        verify(exactly = 1) { ContextCompat.startForegroundService(context, serviceIntent) }
    }
}
