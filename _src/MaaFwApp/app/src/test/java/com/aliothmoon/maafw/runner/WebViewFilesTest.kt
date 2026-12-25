package com.aliothmoon.maafw.runner

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.IOException

class WebViewFilesTest {
    @get:Rule val temp = TemporaryFolder()

    @Test
    fun `script is relative to PI and only completed writes replace a result`() {
        val root = temp.newFolder("pi")
        val script = "resource_android/data/web/choose.js"
        root.resolve(script).apply {
            requireNotNull(parentFile).mkdirs()
            writeText("MaaWeb.postMessage('submit', '蓝色')", Charsets.UTF_8)
        }
        val files = WebViewFiles(root, "color.json")
        assertEquals("MaaWeb.postMessage('submit', '蓝色')", files.readScript(script))
        val target = root.resolve("webview/color.json")
        assertTrue(files.writeResult("蓝色") { true })
        assertFalse(files.writeResult("discard") { false })
        assertEquals("蓝色", target.readText(Charsets.UTF_8))
        assertTrue(files.writeResult("red") { true })
        assertEquals("red", target.readText(Charsets.UTF_8))
        assertEquals(listOf("color.json"), root.resolve("webview").list()?.toList())
    }

    @Test
    fun `failed rename does not leave a temporary result`() {
        val root = temp.newFolder("pi")
        root.resolve("webview/color.json").mkdirs()
        val files = WebViewFiles(root, "color.json")
        assertThrows(IOException::class.java) { files.writeResult("red") { true } }
        assertEquals(listOf("color.json"), root.resolve("webview").list()?.toList())
    }

    @Test
    fun `script and output cannot escape their directories`() {
        val root = temp.newFolder("pi")
        val outputError = assertThrows(WebViewInputError::class.java) { WebViewFiles(root, "../color.json") }
        assertEquals("invalid output filename", outputError.reason)
        val files = WebViewFiles(root, "color.json")
        val scriptError = assertThrows(WebViewInputError::class.java) { files.readScript("../other.js") }
        assertEquals("script outside project", scriptError.reason)
    }
}
