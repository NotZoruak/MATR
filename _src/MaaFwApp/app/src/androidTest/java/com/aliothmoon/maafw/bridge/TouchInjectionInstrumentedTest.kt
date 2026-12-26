package com.aliothmoon.maafw.bridge

import android.os.SystemClock
import android.view.MotionEvent
import org.junit.Assert.assertEquals
import org.junit.Test

/** Check the actual MotionEvent properties handed to Android, not just logical slots. */
class TouchInjectionInstrumentedTest {
    @Test
    fun highManualContactIsEncodedAsPointerZeroAndAutomationKeepsItsOwnPointer() {
        val manual = TouchPointerSequence.plan(TouchPointerSequence.Kind.Down, emptyList(), 15, 180f, 960f)
        event(manual).let {
            try {
                assertEquals(MotionEvent.ACTION_DOWN, it.actionMasked)
                assertEquals(0, it.getPointerId(0))
                assertEquals(180f, it.x, 0f)
                assertEquals(960f, it.y, 0f)
            } finally { it.recycle() }
        }
        val automatic = TouchPointerSequence.plan(TouchPointerSequence.Kind.Down, manual.pointers, 0, 300f, 400f)
        event(automatic).let {
            try {
                assertEquals(MotionEvent.ACTION_POINTER_DOWN, it.actionMasked)
                assertEquals(1, it.actionIndex)
                assertEquals(0, it.getPointerId(0))
                assertEquals(1, it.getPointerId(1))
            } finally { it.recycle() }
        }
    }

    @Test
    fun cancelCarriesTheCanceledFlagAndZeroPressure() {
        val down = TouchPointerSequence.plan(TouchPointerSequence.Kind.Down, emptyList(), 0, 10f, 20f)
        val now = SystemClock.uptimeMillis()
        val event = obtain(down.pointers, now, MotionEvent.ACTION_CANCEL, MotionEvent.FLAG_CANCELED)
        try {
            assertEquals(MotionEvent.ACTION_CANCEL, event.actionMasked)
            assertEquals(MotionEvent.FLAG_CANCELED, event.flags and MotionEvent.FLAG_CANCELED)
            assertEquals(0f, event.getPressure(0), 0f)
        } finally { event.recycle() }
    }

    private fun event(step: TouchPointerSequence.Step): MotionEvent = obtain(
        step.pointers,
        SystemClock.uptimeMillis(),
        step.actionMasked or (step.changingIndex shl MotionEvent.ACTION_POINTER_INDEX_SHIFT),
        flags = 0,
    )

    private fun obtain(
        pointers: List<TouchPointerSequence.Pointer>,
        now: Long,
        action: Int,
        flags: Int,
    ): MotionEvent {
        val int = Int::class.javaPrimitiveType
        val long = Long::class.javaPrimitiveType
        val method = InputControlUtils::class.java
            .getDeclaredMethod("obtainEvent", List::class.java, long, long, int, int, int)
            .apply { isAccessible = true }
        return method.invoke(null, pointers, now, now, action, -1, flags) as MotionEvent
    }
}
