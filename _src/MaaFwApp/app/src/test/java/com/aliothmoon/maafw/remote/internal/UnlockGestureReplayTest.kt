package com.aliothmoon.maafw.remote.internal

import com.aliothmoon.maafw.bridge.TouchDiagnostics
import com.aliothmoon.maafw.domain.GesturePoint
import com.aliothmoon.maafw.domain.UnlockGesture
import com.aliothmoon.maafw.domain.UnlockGestureJson
import com.aliothmoon.maafw.domain.UnlockStep
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test

/** 步骤 → 注入时间轴、注入结果统计，以及持久化往返 */
class UnlockGestureReplayTest {

    @Test
    fun tapExpandsToDownHoldUp() {
        val gesture = gestureOf(UnlockStep.Tap(100, 200))
        assertEquals(
            listOf(
                InjectAction.Down(100, 200),
                InjectAction.Sleep(60),
                InjectAction.Up(100, 200),
            ),
            UnlockGestureReplay.timeline(gesture, 1080, 2220),
        )
    }

    @Test
    fun swipeEndsWithUpAtLastPoint() {
        val gesture = gestureOf(
            UnlockStep.Swipe(
                listOf(
                    GesturePoint(540, 1800, 0),
                    GesturePoint(540, 1400, 40),
                    GesturePoint(540, 900, 90),
                ),
            ),
        )
        assertEquals(
            listOf(
                InjectAction.Down(540, 1800),
                InjectAction.Sleep(40),
                InjectAction.Move(540, 1400),
                InjectAction.Sleep(50),
                InjectAction.Up(540, 900),
            ),
            UnlockGestureReplay.timeline(gesture, 1080, 2220),
        )
    }

    @Test
    fun delayBeforeStepBecomesLeadingSleep() {
        val gesture = gestureOf(
            UnlockStep.Tap(10, 10),
            UnlockStep.Tap(20, 20, delayBeforeMs = 250),
        )
        assertEquals(InjectAction.Sleep(250), UnlockGestureReplay.timeline(gesture, 1080, 2220)[3])
    }

    @Test
    fun timelineScalesToTargetResolution() {
        val gesture = gestureOf(UnlockStep.Tap(540, 1110))
        val actions = UnlockGestureReplay.timeline(gesture, 540, 1110)
        assertEquals(InjectAction.Down(270, 555), actions.first())
    }

    @Test
    fun replayStopsBeforeNextPressOnceKeyguardIsGone() {
        val actions = UnlockGestureReplay.timeline(
            gestureOf(UnlockStep.Tap(10, 10), UnlockStep.Tap(20, 20)),
            1080,
            2220,
        )
        val touch = FakeTouch()
        var asks = 0
        // 第一笔放行，第二笔前锁屏已经没了
        val stats = UnlockGestureReplay.play(actions, proceed = { asks++ == 0 }, touch)

        assertNull(stats)
        assertEquals(listOf("cancel", "down", "up", "cancel"), touch.calls)
    }

    @Test
    fun replayFinishesStrokeAlreadyPressed() {
        val actions = listOf(
            InjectAction.Down(1, 1),
            InjectAction.Move(2, 2),
            InjectAction.Up(3, 3),
        )
        val touch = FakeTouch()
        var asks = 0
        val stats = UnlockGestureReplay.play(actions, proceed = { asks++ == 0 }, touch)

        // 只在按下前问，按下后不会半路丢掉抬起留下悬空触点
        assertNotNull(stats)
        assertEquals(listOf("cancel", "down", "move", "up", "cancel"), touch.calls)
        assertEquals(1, asks)
    }

    @Test
    fun executeCountsAcceptedEventsAndClearsSlotsAround() {
        val touch = FakeTouch()
        val stats = play(swipe, touch)
        assertEquals(ReplayStats(downs = Delivery.ALL, events = Delivery.ALL), stats)
        assertTrue(stats.allAccepted)
        assertEquals(listOf("cancel", "down", "move", "up", "cancel"), touch.calls)
    }

    @Test
    fun rejectedDownDropsTheRestOfStroke() {
        val stats = play(swipe, FakeTouch(acceptDown = false))
        assertEquals(ReplayStats(downs = Delivery.NONE, events = Delivery.NONE), stats)
        assertFalse(stats.allAccepted)
        assertEquals("downs none, events none", stats.toString())
    }

    @Test
    fun emptyReplayIsNotAllAccepted() {
        val stats = play(emptyList(), FakeTouch())
        assertFalse(stats.allAccepted)
    }

    @Test
    fun interruptedReplayStillLiftsFinger() {
        val touch = FakeTouch(failOnMove = true)
        assertThrows(IllegalStateException::class.java) {
            play(swipe, touch)
        }
        assertEquals("cancel", touch.calls.last())
    }

    @Test
    fun longSleepChunksAndRenewsKeepAwakeEveryInterval() {
        val sleeps = mutableListOf<Long>()
        var renewals = 0
        val actions = listOf(
            InjectAction.Down(1, 2),
            InjectAction.Sleep(4_500L),
            InjectAction.Up(1, 2),
        )
        val stats = checkNotNull(
            UnlockGestureReplay.play(
                actions = actions,
                proceed = { true },
                touch = FakeTouch(),
                onKeepAwake = { renewals++ },
                sleep = { sleeps += it },
            ),
        )
        assertTrue(stats.allAccepted)
        assertEquals(listOf(2_000L, 2_000L, 500L), sleeps)
        assertEquals(2, renewals)
    }

    @Test
    fun replayStatsCarriesRecoveryAndFailureReasonDiagnostics() {
        val touch = FakeTouch(
            acceptDown = false,
            diagnostics = TouchDiagnostics(recovered = true, lastFailureReason = "returned_false"),
        )
        val stats = play(swipe, touch)
        assertFalse(stats.allAccepted)
        assertTrue(stats.recovered)
        assertEquals("returned_false", stats.failureReason)
        assertEquals("downs none, events none, recovered=true, reason=returned_false", stats.toString())
    }

    private fun play(actions: List<InjectAction>, touch: ReplayTouch): ReplayStats =
        checkNotNull(UnlockGestureReplay.play(actions, proceed = { true }, touch))

    private val swipe = listOf(
        InjectAction.Down(1, 2),
        InjectAction.Move(3, 4),
        InjectAction.Up(5, 6),
    )

    /** 与 InputControlUtils 一致：没按下时 move/up 不会注入 */
    private class FakeTouch(
        private val acceptDown: Boolean = true,
        private val failOnMove: Boolean = false,
        private val diagnostics: TouchDiagnostics = TouchDiagnostics(),
    ) : ReplayTouch {
        val calls = mutableListOf<String>()
        private var pressed = false

        override fun down(x: Int, y: Int): Boolean {
            calls += "down"
            pressed = acceptDown
            return acceptDown
        }

        override fun move(x: Int, y: Int): Boolean {
            calls += "move"
            check(!failOnMove) { "interrupted" }
            return pressed
        }

        override fun up(x: Int, y: Int): Boolean {
            calls += "up"
            return pressed.also { pressed = false }
        }

        override fun cancel() {
            calls += "cancel"
            pressed = false
        }

        override fun finishRun(): TouchDiagnostics = diagnostics
    }

    @Test
    fun gestureSurvivesJsonRoundTrip() {
        val gesture = gestureOf(
            UnlockStep.Tap(1, 2),
            UnlockStep.LongPress(3, 4, holdMs = 800, delayBeforeMs = 120),
            UnlockStep.Swipe(listOf(GesturePoint(5, 6, 0)), delayBeforeMs = 30),
        )
        val json = UnlockGestureJson.encodeToString(UnlockGesture.serializer(), gesture)
        assertEquals(gesture, UnlockGestureJson.decodeFromString(UnlockGesture.serializer(), json))
    }

    private fun gestureOf(vararg steps: UnlockStep) = UnlockGesture(
        screenWidth = 1080,
        screenHeight = 2220,
        rotation = 0,
        steps = steps.toList(),
    )
}
