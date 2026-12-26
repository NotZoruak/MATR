package com.aliothmoon.maafw.privileged

import android.os.IBinder
import android.os.SystemClock
import com.aliothmoon.maafw.RemoteService
import com.aliothmoon.maafw.domain.RemoteBackend
import com.aliothmoon.maafw.privileged.RemoteServiceManager.ServiceState
import io.mockk.clearMocks
import io.mockk.clearStaticMockk
import io.mockk.every
import io.mockk.mockk
import io.mockk.mockkObject
import io.mockk.mockkStatic
import io.mockk.unmockkObject
import io.mockk.unmockkStatic
import io.mockk.verify
import kotlinx.coroutines.flow.MutableStateFlow
import org.junit.After
import org.junit.AfterClass
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.BeforeClass
import org.junit.Test

/** 同一后端连上就死连续 3 次停止自动重连，换后端或手动重连重新计数 */
class RemoteServiceManagerBreakerTest {

    private val callbacks = field("connectorCallbacks").get(RemoteServiceManager)
        as RemoteServiceConnectorBackend.Callbacks

    @Before
    fun setUp() {
        reset()
        clearMocks(ShizukuManager, RootManager, RemoteAccessCoordinator)
        clearStaticMockk(SystemClock::class)
        every { ShizukuManager.isAvailable() } returns false
        every { ShizukuManager.isGranted() } returns false
        every { RootManager.isAvailable() } returns false
        every { RootManager.isGranted() } returns false
        every { SystemClock.elapsedRealtime() } returns 1_000L
        configure(RemoteBackend.SHIZUKU)
    }

    @After
    fun tearDown() = reset()

    @Test
    fun bindAfterShizukuStops_keepsTheIndependentlyRunningService() {
        val service = mockk<RemoteService>(relaxed = true)
        val binder = mockk<IBinder>(relaxed = true) {
            every { queryLocalInterface(any()) } returns service
            every { isBinderAlive } returns true
        }
        field("boundBackend").set(RemoteServiceManager, RemoteBackend.SHIZUKU)
        callbacks.onConnected(RemoteBackend.SHIZUKU, binder)
        try {
            RemoteServiceManager.bind()
            assertEquals(service, RemoteServiceManager.serviceOrNull())
            // 授权快照已恢复，查询拉起身份时 Shizuku 又停了。
            every { RemoteAccessCoordinator.refresh() } returns RemoteAccessState(shizukuAvailable = true, shizukuGranted = true)
            every { ShizukuManager.serverUid() } returns null
            RemoteServiceManager.bind()
            assertEquals(service, RemoteServiceManager.serviceOrNull())
            verify(exactly = 0) { service.destroy() }
        } finally {
            callbacks.onDisconnected(RemoteBackend.SHIZUKU)
        }
    }

    @Test
    fun sameBackend_threeQuickDeaths_refusesBind() {
        repeat(3) { connectThenDie(RemoteBackend.SHIZUKU) }

        RemoteServiceManager.bind()

        assertRefused(true)
    }

    @Test
    fun twoQuickDeaths_stillBinds() {
        repeat(2) { connectThenDie(RemoteBackend.SHIZUKU) }

        RemoteServiceManager.bind()

        assertRefused(false)
    }

    @Test
    fun otherBackend_resetsCount() {
        repeat(3) { connectThenDie(RemoteBackend.SHIZUKU) }
        configure(RemoteBackend.ROOT)

        RemoteServiceManager.bind()

        assertRefused(false)
    }

    @Test
    fun force_resetsCount() {
        repeat(3) { connectThenDie(RemoteBackend.SHIZUKU) }

        RemoteServiceManager.bind(force = true)

        assertRefused(false)
    }

    @Test
    fun binderDied_recordsDiedBackendBeforeClearingBoundBackend() {
        repeat(3) {
            field("boundBackend").set(RemoteServiceManager, RemoteBackend.ROOT)
            val binder = mockk<IBinder>(relaxed = true)
            callbacks.onConnected(RemoteBackend.ROOT, binder)
            val recipient = field("currentDeathRecipient").get(RemoteServiceManager) as IBinder.DeathRecipient
            recipient.binderDied()
        }
        configure(RemoteBackend.ROOT)

        RemoteServiceManager.bind()

        assertRefused(true)
    }

    /** 特权侧先拿到开关，再对外宣布已连上；反过来头一轮会按「全关」跑 */
    @Test
    fun handshake_sendsLabFlagsBeforePublishingConnected() {
        val service = mockk<RemoteService>(relaxed = true)
        val binder = mockk<IBinder>(relaxed = true) { every { queryLocalInterface(any()) } returns service }
        var stateWhenSent: ServiceState? = null
        every { service.setLabFlags(any()) } answers { stateWhenSent = currentState() }
        val provider = field("remoteLabFlagsProviderRef")
        val original = provider.get(RemoteServiceManager)
        try {
            provider.set(RemoteServiceManager, { setOf("flag_a") })
            field("boundBackend").set(RemoteServiceManager, RemoteBackend.SHIZUKU)

            callbacks.onConnected(RemoteBackend.SHIZUKU, binder)

            verify(exactly = 1) { service.setLabFlags(arrayOf("flag_a")) }
            assertTrue(stateWhenSent.toString(), stateWhenSent !is ServiceState.Connected)
            assertTrue(currentState() is ServiceState.Connected)
        } finally {
            provider.set(RemoteServiceManager, original)
            callbacks.onDisconnected(RemoteBackend.SHIZUKU)
        }
    }

    private fun connectThenDie(backend: RemoteBackend) {
        field("boundBackend").set(RemoteServiceManager, backend)
        callbacks.onConnected(backend, mockk<IBinder>(relaxed = true))
        callbacks.onDisconnected(backend)
    }

    private fun configure(backend: RemoteBackend) {
        every { RemoteAccessCoordinator.refresh() } returns RemoteAccessState(configuredBackend = backend)
    }

    private fun assertRefused(refused: Boolean) {
        val state = currentState()
        assertTrue(state.toString(), state is ServiceState.Error)
        val message = (state as ServiceState.Error).exception.message.orEmpty()
        assertEquals(message, refused, message.contains("in a row"))
    }

    @Suppress("UNCHECKED_CAST")
    private fun currentState(): ServiceState =
        (field("_state").get(RemoteServiceManager) as MutableStateFlow<ServiceState>).value

    private fun reset() {
        field("quickDeaths").setInt(RemoteServiceManager, 0)
        field("quickDeathBackend").set(RemoteServiceManager, null)
        field("boundBackend").set(RemoteServiceManager, null)
        @Suppress("UNCHECKED_CAST")
        (field("_state").get(RemoteServiceManager) as MutableStateFlow<ServiceState>).value = ServiceState.Disconnected
    }

    companion object {
        private fun field(name: String) =
            RemoteServiceManager::class.java.getDeclaredField(name).apply { isAccessible = true }

        @JvmStatic
        @BeforeClass
        fun mockObjects() {
            mockkObject(ShizukuManager, RootManager, RemoteAccessCoordinator)
            mockkStatic(SystemClock::class)
        }

        @JvmStatic
        @AfterClass
        fun unmockObjects() {
            unmockkStatic(SystemClock::class)
            unmockkObject(RemoteAccessCoordinator, ShizukuManager, RootManager)
        }
    }
}
