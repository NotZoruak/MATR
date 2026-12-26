package com.aliothmoon.maafw.runner

import com.aliothmoon.maafw.domain.RunMode
import com.aliothmoon.maafw.domain.ShutdownOnTaskEnd
import com.aliothmoon.maafw.i18n.uiTextFromFramework
import com.aliothmoon.maafw.notification.ShutdownNotice
import io.mockk.every
import io.mockk.mockk
import io.mockk.verify
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.test.StandardTestDispatcher
import kotlinx.coroutines.test.runTest
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test

@OptIn(kotlinx.coroutines.ExperimentalCoroutinesApi::class)
class DeviceShutdownTest {

    private val dispatcher = StandardTestDispatcher()
    private lateinit var scope: CoroutineScope
    private lateinit var notice: ShutdownNotice
    private lateinit var shutdown: DeviceShutdown

    private val runnerState = MutableStateFlow(RunnerState(phase = RunnerPhase.Idle))
    private val hasWaiters = MutableStateFlow(false)

    private val modeFlow = MutableStateFlow(ShutdownOnTaskEnd.ALWAYS)
    private var mode by modeFlow::value

    @Volatile
    private var noticeVisible = true

    /** 进程被冻结期间流走的时间，叠在虚拟时间上 */
    @Volatile
    private var frozenMs = 0L

    @Volatile
    private var flush: suspend () -> Unit = {}
    private var beforePersist: () -> Unit = {}
    private var beforeIpc: () -> Unit = {}

    @Volatile
    private var accepted = true

    @Volatile
    private var guardHeld = false

    @Volatile
    private var guardAllow = true

    @Volatile
    private var shutdownCalls = 0

    @Volatile
    private var flushedNotifications = 0

    @Volatile
    private var wakeLockAcquired = 0

    @Volatile
    private var wakeLockReleased = 0

    @Volatile
    private var onCancel: (() -> Unit)? = null

    @Before
    fun setUp() {
        scope = CoroutineScope(SupervisorJob() + dispatcher)
        notice = mockk(relaxed = true) {
            every { showCountdown(any(), any()) } answers {
                onCancel = secondArg()
                noticeVisible
            }
        }
        shutdown = DeviceShutdown(
            acquireWakeLock = {
                wakeLockAcquired++
                ({ wakeLockReleased++ })
            },
            runnerState = runnerState,
            hasWaitersFlow = hasWaiters,
            withShutdownGuard = { block ->
                if (!guardAllow || guardHeld) {
                    null
                } else {
                    guardHeld = true
                    try {
                        block()
                    } finally {
                        guardHeld = false
                    }
                }
            },
            awaitPendingNotifications = {
                flushedNotifications++
                flush()
            },
            requestRemoteShutdown = { canProceed ->
                beforeIpc()
                if (canProceed()) {
                    shutdownCalls++
                    accepted
                } else null
            },
            notice = notice,
            mode = { mode },
            modeChanges = modeFlow,
            setMode = { beforePersist(); mode = it },
            scope = scope,
            elapsedRealtimeMs = { dispatcher.scheduler.currentTime + frozenMs },
        )
    }

    @After
    fun tearDown() {
        scope.cancel()
    }

    private suspend fun end(
        result: ExecutionResult = ExecutionResult.Completed(emptyList()),
        stoppedAtLimit: Boolean = false,
        runMode: RunMode = RunMode.BACKGROUND,
    ) {
        delay(100)
        shutdown.onRunEnded(RunEndReason.Ran(result), stoppedAtLimit = stoppedAtLimit, runMode = runMode)
        delay(100)
    }

    @Test
    fun `normal notification flush can use its full timeout`() = runTest(dispatcher) {
        flush = { delay(30_000) }
        end()
        delay(91_000)
        assertEquals(1, shutdownCalls)
    }

    @Test
    fun `cancellation while consuming once stops the final request`() = runTest(dispatcher) {
        mode = ShutdownOnTaskEnd.ONCE
        beforePersist = { onCancel?.invoke() }
        end()
        delay(65_000)
        assertEquals(0, shutdownCalls)
        verify { notice.dismiss() }
    }

    @Test
    fun `a queued launch during reconnection cancels shutdown`() = runTest(dispatcher) {
        beforeIpc = { hasWaiters.value = true }
        end()
        delay(65_000)
        assertEquals(0, shutdownCalls)
        assertFalse(guardHeld)
        verify { notice.dismiss() }
    }

    @Test
    fun `freeze while connecting cancels the request right before IPC`() = runTest(dispatcher) {
        beforeIpc = { frozenMs = 3 * 3_600_000L }
        end()
        delay(65_000)
        assertEquals(0, shutdownCalls)
        assertEquals(wakeLockAcquired, wakeLockReleased)
        verify { notice.dismiss() }
    }

    @Test
    fun `freezing during notification flush aborts shutdown`() = runTest(dispatcher) {
        flush = { delay(20_000) }
        end()
        delay(65_000)
        assertEquals(1, flushedNotifications)
        frozenMs = 3 * 3_600_000L
        delay(25_000)
        assertEquals(0, shutdownCalls)
    }

    @Test
    fun `natural end shuts down after countdown and holds guard during grace`() = runTest(dispatcher) {
        end()
        verify { notice.showCountdown(60_000L, any()) }
        delay(55_000)
        assertEquals(0, shutdownCalls)
        delay(10_000)
        assertEquals(1, shutdownCalls)
        assertEquals(1, flushedNotifications)
        assertTrue(guardHeld)
        assertEquals(ShutdownOnTaskEnd.ALWAYS, mode)
    }

    @Test
    fun `once stays selected during the countdown and is consumed before shutting down`() = runTest(dispatcher) {
        mode = ShutdownOnTaskEnd.ONCE
        end()
        assertEquals(ShutdownOnTaskEnd.ONCE, mode)
        delay(65_000)
        assertEquals(1, shutdownCalls)
        assertEquals(ShutdownOnTaskEnd.OFF, mode)
    }

    @Test
    fun `switching to never or disabling the lab feature aborts the countdown`() = runTest(dispatcher) {
        for (selected in listOf(ShutdownOnTaskEnd.ONCE, ShutdownOnTaskEnd.ALWAYS)) {
            mode = selected
            end()
            delay(10_000)
            mode = ShutdownOnTaskEnd.OFF
            delay(120_000)
            assertEquals(0, shutdownCalls)
            assertEquals(wakeLockAcquired, wakeLockReleased)
        }
    }

    @Test
    fun `run that never got past preparation does not shut down and keeps once`() = runTest(dispatcher) {
        mode = ShutdownOnTaskEnd.ONCE
        end(result = ExecutionResult.Failed(uiTextFromFramework("agent"), stage = FailureStage.PREPARING))
        delay(120_000)
        verify(exactly = 0) { notice.showCountdown(any(), any()) }
        assertEquals(0, shutdownCalls)
        assertEquals(ShutdownOnTaskEnd.ONCE, mode)
        assertFalse(shutdown.armedFor(RunEndReason.Ran(ExecutionResult.Failed(uiTextFromFramework("agent"), stage = FailureStage.PREPARING)), false, RunMode.BACKGROUND))
    }

    @Test
    fun `disconnecting the service counts as a manual stop`() = runTest(dispatcher) {
        mode = ShutdownOnTaskEnd.ONCE
        end(result = ExecutionResult.Failed(uiTextFromFramework("gone"), stage = FailureStage.DISCONNECTED))
        delay(120_000)
        verify(exactly = 0) { notice.showCountdown(any(), any()) }
        assertEquals(0, shutdownCalls)
        assertEquals(ShutdownOnTaskEnd.OFF, mode)
    }

    @Test
    fun `failure while running still shuts down`() = runTest(dispatcher) {
        end(result = ExecutionResult.Failed(uiTextFromFramework("err")))
        delay(65_000)
        assertEquals(1, shutdownCalls)
    }

    @Test
    fun `countdown that overran while the process was frozen is dropped`() = runTest(dispatcher) {
        end()
        delay(10_000)
        frozenMs = 3 * 3_600_000L
        delay(120_000)
        assertEquals(0, shutdownCalls)
        assertEquals(0, flushedNotifications)
        verify { notice.dismiss() }
    }

    @Test
    fun `no visible notification means no countdown`() = runTest(dispatcher) {
        noticeVisible = false
        mode = ShutdownOnTaskEnd.ONCE
        end()
        delay(120_000)
        assertEquals(0, shutdownCalls)
        assertEquals(ShutdownOnTaskEnd.OFF, mode)
        assertEquals(0, wakeLockAcquired)
    }

    @Test
    fun `once is consumed even when another run is already waiting`() = runTest(dispatcher) {
        mode = ShutdownOnTaskEnd.ONCE
        hasWaiters.value = true
        end()
        hasWaiters.value = false
        delay(120_000)
        assertEquals(0, shutdownCalls)
        assertEquals(ShutdownOnTaskEnd.OFF, mode)
    }

    @Test
    fun `short run while pushes are still flushing aborts shutdown`() = runTest(dispatcher) {
        flush = { delay(25_000) }
        end()
        delay(65_000)
        assertEquals(1, flushedNotifications)
        runnerState.value = RunnerState(phase = RunnerPhase.Running)
        delay(1_000)
        runnerState.value = RunnerState(phase = RunnerPhase.Idle)
        delay(120_000)
        assertEquals(0, shutdownCalls)
    }

    @Test
    fun `countdown interrupted by process death is discarded on next start`() = runTest(dispatcher) {
        every { notice.dismissStale() } returns true
        mode = ShutdownOnTaskEnd.ONCE
        shutdown.discardInterruptedCountdown()
        assertEquals(ShutdownOnTaskEnd.OFF, mode)

        every { notice.dismissStale() } returns false
        mode = ShutdownOnTaskEnd.ONCE
        shutdown.discardInterruptedCountdown()
        assertEquals(ShutdownOnTaskEnd.ONCE, mode)
    }

    @Test
    fun `manual stop consumes once without shutdown`() = runTest(dispatcher) {
        mode = ShutdownOnTaskEnd.ONCE
        end(result = ExecutionResult.Cancelled(emptyList()), stoppedAtLimit = false)
        delay(65_000)
        verify(exactly = 0) { notice.showCountdown(any(), any()) }
        assertEquals(0, shutdownCalls)
        assertEquals(ShutdownOnTaskEnd.OFF, mode)
    }

    @Test
    fun `manual stop keeps always without shutdown`() = runTest(dispatcher) {
        end(result = ExecutionResult.Cancelled(emptyList()), stoppedAtLimit = false)
        delay(65_000)
        assertEquals(0, shutdownCalls)
        assertEquals(ShutdownOnTaskEnd.ALWAYS, mode)
    }

    @Test
    fun `duration limit stop still triggers shutdown`() = runTest(dispatcher) {
        end(result = ExecutionResult.Cancelled(emptyList()), stoppedAtLimit = true)
        delay(65_000)
        assertEquals(1, shutdownCalls)
    }

    @Test
    fun `off mode and foreground mode do nothing`() = runTest(dispatcher) {
        mode = ShutdownOnTaskEnd.OFF
        end(result = ExecutionResult.Completed(emptyList()))
        delay(65_000)
        assertEquals(0, shutdownCalls)

        mode = ShutdownOnTaskEnd.ALWAYS
        end(result = ExecutionResult.Completed(emptyList()), runMode = RunMode.FOREGROUND)
        delay(65_000)
        assertEquals(0, shutdownCalls)
    }

    @Test
    fun `cancel from notification aborts countdown and releases resources`() = runTest(dispatcher) {
        end()
        delay(10_000)
        onCancel!!.invoke()
        delay(60_000)
        assertEquals(0, shutdownCalls)
        verify { notice.dismiss() }
        assertFalse(guardHeld)
        assertEquals(wakeLockAcquired, wakeLockReleased)
    }

    @Test
    fun `new run or waiter during countdown aborts shutdown`() = runTest(dispatcher) {
        end(result = ExecutionResult.Failed(uiTextFromFramework("err")))
        delay(10_000)
        runnerState.value = RunnerState(phase = RunnerPhase.Preparing)
        delay(60_000)
        assertEquals(0, shutdownCalls)
        verify { notice.dismiss() }
    }

    @Test
    fun `queued waiter aborts countdown immediately`() = runTest(dispatcher) {
        end()
        delay(10_000)
        hasWaiters.value = true
        delay(60_000)
        assertEquals(0, shutdownCalls)
        verify { notice.dismiss() }
    }

    @Test
    fun `rejected shutdown releases guard and notifies failure`() = runTest(dispatcher) {
        accepted = false
        end()
        delay(65_000)
        assertEquals(1, shutdownCalls)
        verify { notice.showFailed() }
        assertFalse(guardHeld)
        assertEquals(wakeLockAcquired, wakeLockReleased)
    }

    @Test
    fun `accepted but still running notifies failure after grace`() = runTest(dispatcher) {
        end()
        delay(65_000)
        verify(exactly = 0) { notice.showFailed() }
        assertTrue(guardHeld)
        delay(60_000)
        verify { notice.showFailed() }
        assertFalse(guardHeld)
        assertEquals(wakeLockAcquired, wakeLockReleased)
    }
}
