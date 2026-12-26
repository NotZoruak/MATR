package com.aliothmoon.maafw.remote.internal

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test

class DisplayFrameProbeTest {

    private var frames = 1L
    private var attached = true
    private var detachCalls = 0
    private var nowMs = 0L

    private fun probe(
        onSleep: () -> Unit = {},
        onDetach: () -> Unit = {},
        onAttach: () -> Unit = {},
    ) = DisplayFrameProbe.probe(
        frameCount = { frames },
        detach = { detachCalls++; attached = false; onDetach() },
        attach = { attached = true; onAttach() },
        sleepMs = { nowMs += it; onSleep() },
    )

    @Test
    fun drawingAppIsAliveWithoutTouchingTheSurface() {
        assertTrue(probe(onSleep = { frames++ }))
        assertEquals(0, detachCalls)
    }

    @Test
    fun staticScreenIsAliveOnceTheSwapForcesAFrame() {
        assertTrue(probe(onAttach = { frames++ }))
        assertEquals(1, detachCalls)
        assertTrue(attached)
    }

    @Test
    fun secondSwapStillCounts() {
        var attaches = 0
        assertTrue(probe(onAttach = { if (++attaches == 2) frames++ }))
        assertEquals(2, detachCalls)
    }

    @Test
    fun deadDisplayIsReportedWithinBoundAndSurfaceIsRestored() {
        assertFalse(probe())
        assertEquals(2, detachCalls)
        assertTrue(attached)
        assertTrue("took ${nowMs}ms", nowMs <= 2_500)
    }

    @Test
    fun surfaceIsRestoredWhenTheSwapThrows() {
        assertThrows(IllegalStateException::class.java) {
            probe(onDetach = { error("display gone") })
        }
        assertTrue(attached)
    }
}
