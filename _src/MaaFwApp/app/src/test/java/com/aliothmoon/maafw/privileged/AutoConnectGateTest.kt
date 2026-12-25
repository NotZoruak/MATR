package com.aliothmoon.maafw.privileged

import android.content.Context
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.LifecycleOwner
import androidx.lifecycle.LifecycleRegistry
import androidx.lifecycle.ProcessLifecycleOwner
import com.aliothmoon.maafw.domain.RemoteBackend
import com.aliothmoon.maafw.settings.AppSettingsManager
import io.mockk.coEvery
import io.mockk.coVerify
import io.mockk.every
import io.mockk.mockk
import io.mockk.mockkObject
import io.mockk.unmockkObject
import java.util.concurrent.atomic.AtomicBoolean
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.setMain
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Before
import org.junit.Test

/** 巡检 Job 冷启动的进程先不连特权进程，回前台或定时到点才连；其余启动照旧 */
@OptIn(ExperimentalCoroutinesApi::class)
class AutoConnectGateTest {

    private val processOwner = object : LifecycleOwner {
        override val lifecycle = LifecycleRegistry.createUnsafe(this)
    }
    private val gate = AutoConnectGate()
    private val granted = RemoteAccessState(shizukuAvailable = true, shizukuGranted = true)
    private val access = FakeRemoteAccessPort(granted)
    private var binds = 0
    private val disconnected = FakePrivilegedServicePort(null).apply { emit(PrivilegedServiceState.Disconnected) }
    private val servicePort = object : PrivilegedServicePort by disconnected {
        override fun bind(force: Boolean) {
            binds++
        }
    }
    private val settings = mockk<AppSettingsManager> {
        every { skipShizukuCheck } returns MutableStateFlow(false)
        every { shizukuLaunchPackage } returns MutableStateFlow("")
        every { startupBackend } returns MutableStateFlow(RemoteBackend.SHIZUKU)
    }
    private val context = mockk<Context> { every { applicationContext } returns this@mockk }

    @Before
    fun setUp() {
        Dispatchers.setMain(UnconfinedTestDispatcher())
        mockkObject(ProcessLifecycleOwner.Companion, SystemPermissionRequester, ShizukuManager, RootManager)
        every { ProcessLifecycleOwner.get() } returns processOwner
        every { SystemPermissionRequester.isGranted(any(), any()) } returns false
        every { ShizukuManager.isAvailable() } returns false
        every { RootManager.isAvailable() } returns true
        every { RootManager.isGranted() } returns false
        coEvery { RootManager.requestPermission() } returns true
    }

    @After
    fun tearDown() {
        unmockkObject(ProcessLifecycleOwner.Companion, SystemPermissionRequester, ShizukuManager, RootManager)
        Dispatchers.resetMain()
    }

    private fun startPermissionManager() = PermissionManager(context, settings, servicePort, access, gate)

    @Test
    fun `ordinary start connects as soon as access is granted`() {
        gate.onAppReady()
        startPermissionManager()
        assertEquals(1, binds)
    }

    @Test
    fun `patrol start connects only once the app comes to the foreground`() {
        gate.markPatrolStart()
        gate.onAppReady()
        startPermissionManager()
        assertEquals(0, binds)

        processOwner.lifecycle.handleLifecycleEvent(Lifecycle.Event.ON_START)
        assertEquals(1, binds)
    }

    @Test
    fun `patrol start connects when a schedule comes due`() {
        gate.markPatrolStart()
        gate.onAppReady()
        startPermissionManager()

        gate.open()
        assertEquals(1, binds)
    }

    /** 界面已开时巡检才来：不收回，也不多连一次 */
    @Test
    fun `patrol in a running process changes nothing`() {
        gate.onAppReady()
        startPermissionManager()

        gate.markPatrolStart()
        processOwner.lifecycle.handleLifecycleEvent(Lifecycle.Event.ON_START)
        assertEquals(1, binds)
    }

    /** 授权在放行前被撤：放行后不拿旧结论去连 */
    @Test
    fun `access revoked while held back is not used`() {
        gate.markPatrolStart()
        gate.onAppReady()
        startPermissionManager()

        access.emit(RemoteAccessState())
        gate.open()
        assertEquals(0, binds)

        access.emit(granted)
        assertEquals(1, binds)
    }

    @Test
    fun `patrol start does not ask for root until released`() {
        val initialized = RemoteAccessCoordinator::class.java.getDeclaredField("initialized")
            .apply { isAccessible = true }
            .get(RemoteAccessCoordinator) as AtomicBoolean
        val before = initialized.getAndSet(false)
        try {
            gate.markPatrolStart()
            gate.onAppReady()
            RemoteAccessCoordinator.initialize({ RemoteBackend.ROOT }, gate)
            coVerify(exactly = 0) { RootManager.requestPermission() }

            gate.open()
            coVerify(exactly = 1) { RootManager.requestPermission() }
        } finally {
            initialized.set(before)
            // object 是全进程一份，后端来源还原成缺省
            RemoteAccessCoordinator::class.java.getDeclaredField("backendProvider")
                .apply { isAccessible = true }
                .set(RemoteAccessCoordinator, null)
        }
    }
}
