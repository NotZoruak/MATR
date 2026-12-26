package com.aliothmoon.maafw.remote

import com.aliothmoon.maafw.IMaaRunnerCallback
import com.aliothmoon.maafw.third.Ln
import io.mockk.every
import io.mockk.just
import io.mockk.mockkStatic
import io.mockk.runs
import io.mockk.unmockkStatic
import io.mockk.verify
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import java.util.concurrent.CompletableFuture
import java.util.concurrent.TimeUnit

class WebViewActionTest {
    private val action = WebViewAction()
    private var onOpen: (Long) -> Unit = {}
    private val closed = mutableListOf<Long>()
    private val callback = object : IMaaRunnerCallback.Default() {
        override fun onWebViewRequested(id: Long, url: String, script: String, output: String, deadlineMs: Long) = onOpen(id)
        override fun onWebViewClosed(id: Long) {
            closed += id
        }
    }
    private val param = WebViewParams("https://example.org/", "resource_android/data/web/color.js", "color.json")

    @Before
    fun setUp() {
        mockkStatic(Ln::class)
        every { Ln.w(any()) } just runs
    }

    @After
    fun tearDown() = unmockkStatic(Ln::class)

    @Test
    fun `invalid timeouts are rejected before opening a page`() {
        onOpen = { error("unexpected page") }
        for (ms in listOf(0L, 540_001L)) {
            assertFalse(action.run(param.copy(timeoutMs = ms), callback) { false })
        }
        verify(exactly = 2) { Ln.w("MaaFwAppWebView: invalid timeout_ms") }
    }

    @Test
    fun `another request cannot replace the pending one`() {
        onOpen = { id ->
            assertFalse(action.run(param, callback) { false })
            action.finish(id, true)
        }
        assertTrue(action.run(param, callback) { false })
        assertEquals(1, closed.size)
    }

    @Test
    fun `stop before the request prevents opening the page`() {
        onOpen = { error("unexpected page") }
        assertFalse(action.run(param, callback) { true })
    }

    @Test
    fun `stop releases the waiting thread and a late reply cannot complete the next request`() {
        val opened = CompletableFuture<Long>()
        onOpen = { opened.complete(it) }
        val result = CompletableFuture.supplyAsync { action.run(param, callback) { false } }
        val oldId = opened.get(3, TimeUnit.SECONDS)
        action.cancel()
        assertFalse(result.get(3, TimeUnit.SECONDS))
        assertEquals(listOf(oldId), closed)

        onOpen = { id ->
            action.finish(oldId, false)
            action.finish(id, true)
        }
        assertTrue(action.run(param, callback) { false })
    }

    @Test
    fun `timeout closes the page and returns failure`() {
        assertFalse(action.run(param.copy(timeoutMs = 10), callback) { false })
        verify { Ln.w("MaaFwAppWebView: timeout") }
        assertEquals(1, closed.size)
    }

    @Test
    fun `closing the page fails only that action`() {
        onOpen = { action.finish(it, false) }
        assertFalse(action.run(param, callback) { false })
    }
}
