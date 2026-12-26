package com.aliothmoon.maafw.log

import android.util.Log
import io.mockk.every
import io.mockk.mockk
import io.mockk.mockkStatic
import io.mockk.unmockkStatic
import io.mockk.verify
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Before
import org.junit.Test
import timber.log.Timber

class AppLogTreeTest {

    private val writer = mockk<AppLogWriter>(relaxed = true)
    private val tree = AppLogTree(writer) { true }
    private val lines = mutableListOf<String>()

    @Before
    fun setUp() {
        mockkStatic(Log::class)
        mockkStatic(NativeLogLib::class)
        every { Log.println(any(), any(), any()) } answers { lines += thirdArg<String>(); 0 }
        every { Log.getStackTraceString(any()) } answers { firstArg<Throwable>().stackTraceToString() }
        Timber.plant(tree)
    }

    @After
    fun tearDown() {
        Timber.uproot(tree)
        unmockkStatic(NativeLogLib::class)
        unmockkStatic(Log::class)
    }

    @Test
    fun `stack trace is written once`() {
        every { NativeLogLib.isLiblogHooked() } returns true

        Timber.tag("t").w(IllegalStateException("boom"), "failed")

        assertEquals(1, Regex("IllegalStateException: boom").findAll(lines.joinToString("\n")).count())
        verify(exactly = 0) { writer.writeDirect(any(), any(), any()) }
    }

    @Test
    fun `falls back to direct write with the same single trace when the hook is not in place`() {
        every { NativeLogLib.isLiblogHooked() } returns false

        Timber.tag("t").w(IllegalStateException("boom"), "failed")

        verify(exactly = 1) {
            writer.writeDirect(
                Log.WARN,
                "t",
                match { Regex("IllegalStateException: boom").findAll(it).count() == 1 },
            )
        }
    }
}
