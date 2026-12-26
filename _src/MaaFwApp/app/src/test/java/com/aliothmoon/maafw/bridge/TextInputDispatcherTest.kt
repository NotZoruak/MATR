package com.aliothmoon.maafw.bridge

import android.os.IBinder
import com.aliothmoon.maafw.ITextInputSink
import com.aliothmoon.maafw.constant.TextInputResult
import com.aliothmoon.maafw.third.Ln
import io.mockk.clearStaticMockk
import io.mockk.every
import io.mockk.just
import io.mockk.mockkStatic
import io.mockk.runs
import io.mockk.unmockkStatic
import org.junit.After
import org.junit.AfterClass
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.BeforeClass
import org.junit.Test

class TextInputDispatcherTest {

    @Before
    fun setUp() {
        TextInputDispatcher.sink = null
        clearStaticMockk(Ln::class)
        every { Ln.i(any()) } just runs
        every { Ln.w(any()) } just runs
        every { Ln.w(any(), any()) } just runs
    }

    @After
    fun tearDown() {
        TextInputDispatcher.sink = null
    }

    @Test
    fun isPrintableAscii_filtersNonAsciiAndCarriageReturn() {
        assertTrue(TextInputDispatcher.isPrintableAscii("Hello 123!@#\n\t"))
        assertFalse(TextInputDispatcher.isPrintableAscii("中文"))
        assertFalse(TextInputDispatcher.isPrintableAscii("café"))
        assertFalse(TextInputDispatcher.isPrintableAscii("line1\r\nline2"))
        assertFalse(TextInputDispatcher.isPrintableAscii("hi \uD83D\uDE00"))
    }

    @Test
    fun inputWithResult_rejectsOver16KiB() {
        val huge = "中".repeat(6000)
        assertEquals(TextInputResult.TEXT_TOO_LONG, TextInputDispatcher.inputWithResult(huge, 1, ""))
    }

    @Test
    fun inputWithResult_returnsNoSinkWhenNonAsciiAndSinkMissing() {
        assertEquals(TextInputResult.NO_SINK, TextInputDispatcher.inputWithResult("测试输入", 2, ""))
    }

    @Test
    fun taskAndManualInputReachDifferentSinkMethods() {
        val calls = mutableListOf<String>()
        TextInputDispatcher.sink = object : ITextInputSink {
            override fun asBinder(): IBinder? = null
            override fun setText(displayId: Int, targetPackage: String?, text: String?): Int {
                calls += "task:$displayId:$targetPackage:$text"
                return TextInputResult.OK
            }

            override fun setTextManually(displayId: Int, text: String?): Int {
                calls += "manual:$displayId:$text"
                return TextInputResult.NO_FOCUSED_INPUT
            }
        }

        assertEquals(TextInputResult.OK, TextInputDispatcher.inputWithResult("你好", 7, "com.game"))
        assertEquals(TextInputResult.NO_FOCUSED_INPUT, TextInputDispatcher.inputManually("世界", 7))

        assertEquals(listOf("task:7:com.game:你好", "manual:7:世界"), calls)
    }

    companion object {
        @JvmStatic
        @BeforeClass
        fun mockStatics() = mockkStatic(Ln::class)

        @JvmStatic
        @AfterClass
        fun unmockStatics() = unmockkStatic(Ln::class)
    }
}
