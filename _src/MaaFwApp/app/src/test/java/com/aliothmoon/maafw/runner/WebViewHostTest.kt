package com.aliothmoon.maafw.runner

import android.content.Context
import android.widget.Toast
import com.aliothmoon.maafw.MaaDispatchers
import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.RemoteService
import com.aliothmoon.maafw.project.PiInstaller
import io.mockk.every
import io.mockk.mockk
import io.mockk.mockkObject
import io.mockk.mockkStatic
import io.mockk.unmockkObject
import io.mockk.unmockkStatic
import io.mockk.verify
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.asCoroutineDispatcher
import kotlinx.coroutines.test.StandardTestDispatcher
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.test.setMain
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertSame
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.util.concurrent.Executor

@OptIn(ExperimentalCoroutinesApi::class)
class WebViewHostTest {
    @get:Rule val temp = TemporaryFolder()

    private val dispatcher = StandardTestDispatcher()
    private val context = mockk<Context>()
    private val installer = mockk<PiInstaller>()
    private val service = mockk<RemoteService>(relaxed = true)
    private val screenSaver = object : RunScreenSaver {
        val calls = mutableListOf<String>()
        override suspend fun show() = ScreenSaverShow.SHOWN
        override suspend fun hide() = Unit
        override suspend fun lift() { calls += "lift" }
        override suspend fun restore() { calls += "restore" }
    }
    private val script = "resource_android/data/web/test.js"
    private val output get() = temp.root.resolve("webview/result.json")

    @Before
    fun setUp() {
        Dispatchers.setMain(dispatcher)
        mockkObject(MaaDispatchers)
        every { MaaDispatchers.IO } returns dispatcher
        mockkStatic(Toast::class)
        every { Toast.makeText(context, any<Int>(), Toast.LENGTH_LONG) } returns mockk(relaxed = true)
        every { installer.installedDir() } returns temp.root
        temp.root.resolve(script).apply {
            requireNotNull(parentFile).mkdirs()
            writeText("window.ready = true;", Charsets.UTF_8)
        }
    }

    @After
    fun tearDown() {
        unmockkStatic(Toast::class)
        unmockkObject(MaaDispatchers)
        Dispatchers.resetMain()
    }

    private fun TestScope.open(
        foreground: Boolean = true,
        url: String = "https://example.org/start",
        path: String = script,
        deadline: Long = Long.MAX_VALUE,
    ): WebViewHost {
        val host = WebViewHost(context, installer, { screenSaver }, backgroundScope)
        host.foreground = foreground
        host.open(WebViewRequest("e1", 7, url, path, "result.json", deadline, service))
        runCurrent()
        return host
    }

    @Test
    fun `window can be closed before script is ready`() = runTest(dispatcher) {
        // 在独立的 IO 队列里暂停读文件，窗口不需要脚本或 WebView 就能关闭。
        val io = ArrayDeque<Runnable>()
        every { MaaDispatchers.IO } returns Executor { io.addLast(it) }.asCoroutineDispatcher()
        val host = open()
        val session = checkNotNull(host.session)
        assertNull(session.script)
        host.finish(session, null)
        assertNull(host.session)
        io.removeFirst().run()
        runCurrent()
        assertNull(host.session)
        assertFalse(output.exists())
        verify(exactly = 1) { service.finishWebView(7, false) }
    }

    @Test
    fun `screen saver is lifted while the page is open and restored on every exit`() = runTest(dispatcher) {
        val submitted = open()
        assertEquals(listOf("lift"), screenSaver.calls)
        submitted.finish(checkNotNull(submitted.session), "blue")
        runCurrent()
        assertEquals(listOf("lift", "restore"), screenSaver.calls)

        screenSaver.calls.clear()
        open().close("e1", 7)
        runCurrent()
        assertEquals(listOf("lift", "restore"), screenSaver.calls)
    }

    @Test
    fun `rejected request leaves the screen saver alone`() = runTest(dispatcher) {
        open(foreground = false)
        open(url = "http://example.org")
        assertFalse("lift" in screenSaver.calls)
    }

    @Test
    fun `background request is rejected before reading script`() = runTest(dispatcher) {
        assertNull(open(foreground = false).session)
        verify(exactly = 0) { installer.installedDir() }
        verify { Toast.makeText(context, R.string.web_action_foreground, Toast.LENGTH_LONG) }
        verify { service.finishWebView(7, false) }
    }

    @Test
    fun `non HTTPS request never opens a window`() = runTest(dispatcher) {
        assertNull(open(url = "http://example.org").session)
        verify(exactly = 0) { installer.installedDir() }
        verify { service.finishWebView(7, false) }
    }

    @Test
    fun `missing script closes the window and reports open failure`() = runTest(dispatcher) {
        assertNull(open(path = "missing.js").session)
        verify { Toast.makeText(context, R.string.web_action_open_failed, Toast.LENGTH_LONG) }
        verify { service.finishWebView(7, false) }
    }

    @Test
    fun `only the first submission is written and acknowledged`() = runTest(dispatcher) {
        val host = open()
        val session = checkNotNull(host.session)
        assertEquals("window.ready = true;", session.script)
        host.finish(session, "  蓝色\n")
        host.finish(session, "discard")
        runCurrent()
        assertNull(host.session)
        assertEquals("  蓝色\n", output.readText(Charsets.UTF_8))
        verify(exactly = 1) { service.finishWebView(7, true) }
    }

    @Test
    fun `remote close only cancels its own session and ignores late submissions`() = runTest(dispatcher) {
        val host = open()
        val session = checkNotNull(host.session)
        host.close("e2", 7)
        host.close("e1", 8)
        runCurrent()
        assertSame(session, host.session)
        host.close("e1", 7)
        runCurrent()
        assertNull(host.session)
        host.finish(session, "late")
        runCurrent()
        assertFalse(output.exists())
        verify(exactly = 0) { service.finishWebView(any(), any()) }
    }

    @Test
    fun `expired submission leaves previous result untouched`() = runTest(dispatcher) {
        requireNotNull(output.parentFile).mkdirs()
        output.writeText("previous", Charsets.UTF_8)
        val host = open(deadline = Long.MIN_VALUE)
        host.finish(checkNotNull(host.session), "late")
        runCurrent()
        assertEquals("previous", output.readText(Charsets.UTF_8))
        verify { service.finishWebView(7, false) }
    }

    @Test
    fun `failed result write reports save failure`() = runTest(dispatcher) {
        assertTrue(output.mkdirs())
        val host = open()
        host.finish(checkNotNull(host.session), "blue")
        runCurrent()
        verify { Toast.makeText(context, R.string.web_action_save_failed, Toast.LENGTH_LONG) }
        verify { service.finishWebView(7, false) }
    }
}
