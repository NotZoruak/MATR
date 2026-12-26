package com.aliothmoon.maafw.root

import android.os.IBinder
import io.mockk.mockk
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.After
import org.junit.Test
import java.io.Closeable
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicInteger

class RootServiceBootstrapRegistryTest {

    @After
    fun tearDown() = RootServiceBootstrapRegistry.setRemoteLogLevelProvider(null)

    private fun resources(count: Int, closed: AtomicInteger) = List(count) { Closeable { closed.incrementAndGet() } }

    @Suppress("UNCHECKED_CAST")
    private fun ageBy(token: String, seconds: Long) {
        val map = RootServiceBootstrapRegistry::class.java.getDeclaredField("trackedHandshakeFds")
            .apply { isAccessible = true }
            .get(RootServiceBootstrapRegistry) as ConcurrentHashMap<String, Any>
        val tracked = map.getValue(token)
        tracked.javaClass.getDeclaredField("createdAtNanos")
            .apply { isAccessible = true }
            .setLong(tracked, System.nanoTime() - TimeUnit.SECONDS.toNanos(seconds))
    }

    @Test
    fun ackClosesHandshakeAndLogFdsOnce() {
        val closed = AtomicInteger()
        RootServiceBootstrapRegistry.trackHandshakeFds("t1", mockk<IBinder>(), resources(1, closed))
        assertTrue(RootServiceBootstrapRegistry.trackLogFds("t1", resources(8, closed)))
        assertEquals(0, closed.get())

        repeat(2) { RootServiceBootstrapRegistry.closeHandshakeFds("t1") }

        assertEquals(9, closed.get())
    }

    @Test
    fun logFdsAreRefusedWithoutAPendingHandshake() {
        assertFalse(RootServiceBootstrapRegistry.trackLogFds("unknown", resources(1, AtomicInteger())))
    }

    @Test
    fun binderDeathClosesOnlyItsOwnFds() {
        val dead = AtomicInteger()
        val alive = AtomicInteger()
        val deadBinder = mockk<IBinder>()
        RootServiceBootstrapRegistry.trackHandshakeFds("dead", deadBinder, resources(1, dead))
        RootServiceBootstrapRegistry.trackLogFds("dead", resources(8, dead))
        RootServiceBootstrapRegistry.trackHandshakeFds("alive", mockk<IBinder>(), resources(4, alive))

        RootServiceBootstrapRegistry.closeHandshakeFdsForBinder(deadBinder)

        assertEquals(9, dead.get())
        assertEquals(0, alive.get())
        RootServiceBootstrapRegistry.closeHandshakeFds("alive")
        assertEquals(4, alive.get())
    }

    @Test
    fun unackedFdsAreClosedOnceStale() {
        val stale = AtomicInteger()
        val fresh = AtomicInteger()
        RootServiceBootstrapRegistry.trackHandshakeFds("stale", mockk<IBinder>(), resources(3, stale))
        ageBy("stale", 31)

        RootServiceBootstrapRegistry.trackHandshakeFds("fresh", mockk<IBinder>(), resources(2, fresh))

        assertEquals(3, stale.get())
        assertEquals(0, fresh.get())
        RootServiceBootstrapRegistry.closeHandshakeFds("fresh")
    }

    @Test
    fun logLevelIsAvailableWithoutLogFds() {
        assertNull(RootServiceBootstrapRegistry.remoteLogMinPriority())
        RootServiceBootstrapRegistry.setRemoteLogLevelProvider { 2 }

        assertNull(RootServiceBootstrapRegistry.openRemoteLogHandshake())
        assertEquals(2, RootServiceBootstrapRegistry.remoteLogMinPriority())
    }
}
