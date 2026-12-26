package com.aliothmoon.maafw.third.wrappers

import android.os.IBinder
import android.os.IInterface
import android.os.SystemClock
import com.aliothmoon.maafw.third.Ln
import io.mockk.clearStaticMockk
import io.mockk.every
import io.mockk.just
import io.mockk.mockkStatic
import io.mockk.runs
import io.mockk.unmockkStatic
import org.junit.AfterClass
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.BeforeClass
import org.junit.Test
import java.lang.reflect.InvocationTargetException

class PowerManagerClientErrorTest {

    @Before
    fun setUp() {
        clearStaticMockk(Ln::class, SystemClock::class)
        every { SystemClock.uptimeMillis() } returns 1234L
        every { Ln.w(any()) } just runs
        every { Ln.e(any(), any()) } just runs
    }

    @Test
    fun acquireProviderAbstractMethodErrorIsClientSide() {
        val cause = clientProviderError()
        assertTrue(PowerManager.isClientSideProviderError(cause))
        assertTrue(PowerManager.isClientSideProviderError(InvocationTargetException(cause)))
    }

    @Test
    fun otherFailuresAreNotClientSide() {
        assertFalse(PowerManager.isClientSideProviderError(null))
        assertFalse(PowerManager.isClientSideProviderError(IllegalStateException("no")))
        assertFalse(PowerManager.isClientSideProviderError(InvocationTargetException(RemoteException())))
    }

    @Test
    fun wakeUpPassesCustomDetailsAndFallsBackToDefault() {
        val stub = FakePowerBinder()
        val pm = PowerManager(stub)

        assertTrue(pm.wakeUp())
        assertEquals("maafw:wake", stub.lastDetails)

        assertTrue(pm.wakeUp("android.policy:FINGERPRINT"))
        assertEquals("android.policy:FINGERPRINT", stub.lastDetails)

        assertTrue(pm.wakeUp(""))
        assertEquals("maafw:wake", stub.lastDetails)

        assertTrue(pm.wakeUp(null))
        assertEquals("maafw:wake", stub.lastDetails)
    }

    @Test
    fun wakeUpWithDisplayIdPassesDisplayIdAndHandlesClientError() {
        val stub = FakePowerBinder()
        val pm = PowerManager(stub)

        assertTrue(pm.wakeUp(8))
        assertEquals(8, stub.lastDisplayId)
        assertEquals("maafw:wake", stub.lastDetails)

        stub.failure = clientProviderError()
        assertTrue(pm.wakeUp(9))
        assertEquals(9, stub.lastDisplayId)

        stub.failure = SecurityException("denied")
        assertFalse(pm.wakeUp(10))
    }

    private fun clientProviderError() = AbstractMethodError(
        "abstract method \"android.content.IContentProvider " +
            "android.content.ContentResolver.acquireProvider" +
            "(android.content.Context, java.lang.String)\"",
    )

    private class FakePowerBinder : IInterface {
        var lastDisplayId: Int = -1
        var lastDetails: String? = null
        var failure: Throwable? = null

        override fun asBinder(): IBinder? = null

        @Suppress("unused")
        fun wakeUp(
            time: Long,
            reason: Int,
            details: String,
            opPackageName: String,
        ) {
            lastDetails = details
            failure?.let { throw it }
        }

        @Suppress("unused")
        fun wakeUpWithDisplayId(
            time: Long,
            reason: Int,
            details: String,
            opPackageName: String,
            displayId: Int,
        ) {
            lastDisplayId = displayId
            lastDetails = details
            failure?.let { throw it }
        }
    }

    private class RemoteException : Exception()

    companion object {
        @JvmStatic
        @BeforeClass
        fun mockStatics() = mockkStatic(Ln::class, SystemClock::class)

        @JvmStatic
        @AfterClass
        fun unmockStatics() = unmockkStatic(Ln::class, SystemClock::class)
    }
}
