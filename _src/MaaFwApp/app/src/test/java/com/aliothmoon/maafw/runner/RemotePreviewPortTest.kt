package com.aliothmoon.maafw.runner

import android.view.KeyEvent
import android.view.Surface
import com.aliothmoon.maafw.ITextInputSink
import com.aliothmoon.maafw.MaaDispatchers
import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.constant.TextInputResult
import com.aliothmoon.maafw.constant.VirtualDisplayStatus
import com.aliothmoon.maafw.i18n.uiTextOf
import com.aliothmoon.maafw.privileged.FakePrivilegedService
import com.aliothmoon.maafw.privileged.FakePrivilegedServicePort
import com.aliothmoon.maafw.privileged.PrivilegedServiceState
import io.mockk.clearMocks
import io.mockk.every
import io.mockk.mockk
import io.mockk.mockkObject
import io.mockk.unmockkObject
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import org.junit.AfterClass
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertSame
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.BeforeClass
import org.junit.Test

@OptIn(ExperimentalCoroutinesApi::class)
class RemotePreviewPortTest {

    private class SurfaceRecordingService : FakePrivilegedService() {
        val surfaces = mutableListOf<Surface?>()

        override fun setMonitorSurface(surface: Surface?) {
            surfaces += surface
        }
    }

    @Before
    fun setUp() {
        clearMocks(MaaDispatchers)
        every { MaaDispatchers.IO } returns Dispatchers.Unconfined
    }

    private fun TestScope.port(
        servicePort: FakePrivilegedServicePort,
        sink: ITextInputSink? = null,
    ) = RemotePreviewPort(backgroundScope, servicePort, MutableStateFlow(false), textInputSink = { sink })
        .also { runCurrent() }

    /** 模拟特权进程换了一个：断开，再带着新的服务面连上 */
    private fun TestScope.reconnect(servicePort: FakePrivilegedServicePort, next: FakePrivilegedService) {
        servicePort.service = null
        servicePort.emit(PrivilegedServiceState.Disconnected)
        runCurrent()
        servicePort.service = next
        servicePort.emit(PrivilegedServiceState.Connected)
        runCurrent()
    }

    @Test
    fun `a surface that arrives before the service is sent once it connects`() = runTest {
        val service = SurfaceRecordingService()
        val servicePort = FakePrivilegedServicePort(service = null).apply {
            emit(PrivilegedServiceState.Disconnected)
        }
        val port = port(servicePort)
        val surface = mockk<Surface>()

        port.attachSurface(surface)
        assertEquals(emptyList<Surface?>(), service.surfaces)

        reconnect(servicePort, service)

        assertEquals(listOf<Surface?>(surface), service.surfaces)
        assertEquals(0, port.surfaceEpoch.value)
    }

    @Test
    fun `a surface already handed to one service is not sent to the next`() = runTest {
        val first = SurfaceRecordingService()
        val second = SurfaceRecordingService()
        val servicePort = FakePrivilegedServicePort(first)
        val port = port(servicePort)
        val surface = mockk<Surface>()
        port.attachSurface(surface)

        reconnect(servicePort, second)

        assertEquals(emptyList<Surface?>(), second.surfaces)
        assertEquals(1, port.surfaceEpoch.value)
    }

    @Test
    fun `the replacement surface goes to the new service`() = runTest {
        val first = SurfaceRecordingService()
        val second = SurfaceRecordingService()
        val servicePort = FakePrivilegedServicePort(first)
        val port = port(servicePort)
        port.attachSurface(mockk())
        reconnect(servicePort, second)

        // UI 按 surfaceEpoch 重建 SurfaceView：旧的先销毁，新的再上报
        val replacement = mockk<Surface>()
        port.detachSurface()
        port.attachSurface(replacement)

        assertEquals(listOf<Surface?>(null, replacement), second.surfaces)
        assertEquals(1, port.surfaceEpoch.value)
    }

    @Test
    fun `reconnecting without a surface asks for nothing`() = runTest {
        val servicePort = FakePrivilegedServicePort(SurfaceRecordingService())
        val port = port(servicePort)

        reconnect(servicePort, SurfaceRecordingService())

        assertEquals(0, port.surfaceEpoch.value)
    }

    @Test
    fun `rapid create and destroy reach the service in call order`() = runTest {
        val service = SurfaceRecordingService()
        val port = port(FakePrivilegedServicePort(service))
        val surfaces = List(50) { mockk<Surface>() }

        surfaces.forEach { surface ->
            port.attachSurface(surface)
            port.detachSurface()
        }

        // 头一个 null 是连上时按当前状态补发的那次：还没有 Surface
        assertEquals(listOf<Surface?>(null) + surfaces.flatMap { listOf(it, null) }, service.surfaces)
        assertEquals(0, port.surfaceEpoch.value)
    }

    @Test
    fun `a surface destroyed while disconnected is not sent on reconnect`() = runTest {
        val service = SurfaceRecordingService()
        val servicePort = FakePrivilegedServicePort(service = null).apply {
            emit(PrivilegedServiceState.Disconnected)
        }
        val port = port(servicePort)

        port.attachSurface(mockk())
        port.detachSurface()
        reconnect(servicePort, service)

        // 只补发当前状态：已经销毁了，就是 null
        assertEquals(listOf<Surface?>(null), service.surfaces)
    }

    @Test
    fun `a service swap during rapid switching sends later surfaces only to the new service`() = runTest {
        val old = SurfaceRecordingService()
        val new = SurfaceRecordingService()
        val servicePort = FakePrivilegedServicePort(old)
        val port = port(servicePort)
        val first = mockk<Surface>()
        val second = mockk<Surface>()
        val replacement = mockk<Surface>()

        port.attachSurface(first)
        port.detachSurface()
        port.attachSurface(second)
        reconnect(servicePort, new)
        port.detachSurface()
        port.attachSurface(replacement)

        assertEquals(listOf(null, first, null, second), old.surfaces)
        assertEquals(listOf(null, replacement), new.surfaces)
        assertEquals(1, port.surfaceEpoch.value)
    }

    @Test
    fun `preview min interval updates deduplicate and sync across reconnect`() = runTest {
        val first = SurfaceRecordingService()
        val second = SurfaceRecordingService()
        val servicePort = FakePrivilegedServicePort(first)
        val port = port(servicePort)

        assertEquals(listOf(PreviewPort.DEFAULT_MIN_INTERVAL_MS), first.previewMinIntervals)

        port.setMinIntervalMs(PreviewPort.PIP_MIN_INTERVAL_MS)
        port.setMinIntervalMs(PreviewPort.PIP_MIN_INTERVAL_MS)
        assertEquals(
            listOf(PreviewPort.DEFAULT_MIN_INTERVAL_MS, PreviewPort.PIP_MIN_INTERVAL_MS),
            first.previewMinIntervals,
        )

        reconnect(servicePort, second)
        assertEquals(listOf(PreviewPort.PIP_MIN_INTERVAL_MS), second.previewMinIntervals)

        port.setMinIntervalMs(PreviewPort.DEFAULT_MIN_INTERVAL_MS)
        assertEquals(
            listOf(PreviewPort.PIP_MIN_INTERVAL_MS, PreviewPort.DEFAULT_MIN_INTERVAL_MS),
            second.previewMinIntervals,
        )
    }

    @Test
    fun `preview min interval clamps below default and syncs cached pip interval on connect`() = runTest {
        val service = SurfaceRecordingService()
        val servicePort = FakePrivilegedServicePort(service = null).apply {
            emit(PrivilegedServiceState.Disconnected)
        }
        val port = port(servicePort)
        val surface = mockk<Surface>()

        port.attachSurface(surface)
        port.setMinIntervalMs(PreviewPort.PIP_MIN_INTERVAL_MS)
        reconnect(servicePort, service)

        assertEquals(listOf(PreviewPort.PIP_MIN_INTERVAL_MS), service.previewMinIntervals)
        assertEquals(listOf<Surface?>(surface), service.surfaces)

        port.setMinIntervalMs(0)
        assertEquals(
            listOf(PreviewPort.PIP_MIN_INTERVAL_MS, PreviewPort.DEFAULT_MIN_INTERVAL_MS),
            service.previewMinIntervals,
        )
    }

    @Test
    fun `refreshInputCapability reflects virtual display own focus status`() = runTest {
        val service = FakePrivilegedService().apply {
            virtualDisplayStatus = VirtualDisplayStatus(displayId = 5, hasOwnFocus = true)
        }
        val port = port(FakePrivilegedServicePort(service))

        assertTrue(port.refreshInputCapability())
        assertTrue(port.canInjectInput.value)

        service.virtualDisplayStatus = VirtualDisplayStatus(displayId = 5, hasOwnFocus = false)
        assertFalse(port.refreshInputCapability())
        assertFalse(port.canInjectInput.value)
    }

    @Test
    fun `idle preview text input registers sink and surfaces typed failure message`() = runTest {
        val sink = mockk<ITextInputSink>()
        val service = FakePrivilegedService().apply {
            virtualDisplayStatus = VirtualDisplayStatus(displayId = 5, hasOwnFocus = true)
            injectTextResult = TextInputResult.NO_FOCUSED_INPUT
        }
        val port = port(FakePrivilegedServicePort(service), sink = sink)

        port.prepareTextInput()
        assertSame(sink, service.textInputSink)

        val failure = port.injectText("你好")
        assertEquals(listOf("你好"), service.injectedTexts)
        assertEquals(uiTextOf(R.string.text_input_no_focused_input), failure)

        service.injectTextResult = TextInputResult.OK
        assertNull(port.injectText("ok"))
    }

    @Test
    fun `sendKey forwards function key and clears capability when own focus is lost`() = runTest {
        val service = FakePrivilegedService().apply {
            virtualDisplayStatus = VirtualDisplayStatus(displayId = 5, hasOwnFocus = true)
        }
        val port = port(FakePrivilegedServicePort(service))
        assertTrue(port.refreshInputCapability())

        assertTrue(port.sendKey(KeyEvent.KEYCODE_DEL))
        assertEquals(listOf(KeyEvent.KEYCODE_DEL), service.sentKeys)

        service.sendKeyResult = false
        service.virtualDisplayStatus = VirtualDisplayStatus(displayId = -1, hasOwnFocus = false)
        assertFalse(port.sendKey(KeyEvent.KEYCODE_ENTER))
        assertFalse(port.canInjectInput.value)
    }

    companion object {
        @JvmStatic
        @BeforeClass
        fun mockObjects() = mockkObject(MaaDispatchers)

        @JvmStatic
        @AfterClass
        fun unmockObjects() = unmockkObject(MaaDispatchers)
    }
}
