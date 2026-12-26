package com.aliothmoon.maafw.ui.components

import android.annotation.SuppressLint
import android.webkit.WebResourceRequest
import android.webkit.WebResourceResponse
import android.webkit.WebView
import android.webkit.WebViewClient
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import androidx.webkit.WebViewFeature
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.delay
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import okhttp3.HttpUrl.Companion.toHttpUrl
import org.junit.Assert.assertEquals
import org.junit.Assume.assumeTrue
import org.junit.Test
import org.junit.runner.RunWith

@RunWith(AndroidJUnit4::class)
class WebViewScriptTest {
    @Test
    fun onlyOriginalMainPageCanSubmitAfterLogin() {
        val result = load(
            "start",
            """
                window.choose = color => MaaWeb.postMessage('submit', JSON.stringify({color}));
                document.addEventListener('click', e => window.choose(e.target.dataset.color));
            """.trimIndent(),
        )
        assertEquals("""{"color":"blue"}""", result)
    }

    @Test
    fun onlySubmitWithStringDataIsAccepted() {
        val result = load(
            "message",
            """
                MaaWeb.postMessage('other', 'wrong method');
                MaaWeb.postMessage('submit', {color: 'red'});
                MaaWeb.postMessage('submit', '  蓝色\n');
            """.trimIndent(),
        )
        assertEquals("  蓝色\n", result)
    }

    @Test
    fun rendererCrashIsReportedInsteadOfKillingTheApp() {
        val instrumentation = InstrumentationRegistry.getInstrumentation()
        assumeTrue(WebViewFeature.isFeatureSupported(WebViewFeature.WEB_MESSAGE_LISTENER))
        assumeTrue(WebViewFeature.isFeatureSupported(WebViewFeature.DOCUMENT_START_SCRIPT))
        val gone = CompletableDeferred<Unit>()
        lateinit var view: WebView
        instrumentation.runOnMainSync {
            view = WebView(instrumentation.targetContext)
            view.openActionPage("https://color.test/".toHttpUrl(), "", {}, {}, { gone.complete(Unit) })
            view.loadUrl("chrome://crash")
        }
        try {
            runBlocking { withTimeout(10_000) { gone.await() } }
        } finally {
            instrumentation.runOnMainSync { view.destroy() }
        }
    }

    @Test
    fun pageDialogsReturnWhatTheUserChose() {
        val dialogs = WebPageDialogs()
        val shown = mutableListOf<String?>()
        val replies = ArrayDeque(listOf("", "", null, "新名字", null))
        val result = load(
            "message",
            """
                alert('提示');
                const values = [confirm('甲'), confirm('乙'), prompt('名字', '旧名字'), prompt('名字')];
                MaaWeb.postMessage('submit', JSON.stringify(values));
            """.trimIndent(),
            dialogs,
        ) {
            dialogs.current?.let {
                shown += "${it.origin} ${it.message} ${it.input}"
                dialogs.reply(it, replies.removeFirst())
                // 重复点击不能再答一次
                dialogs.reply(it, "重复")
            }
        }
        assertEquals("""[true,false,"新名字",null]""", result)
        assertEquals(
            listOf("提示 null", "甲 null", "乙 null", "名字 旧名字", "名字 ").map { "https://color.test $it" },
            shown,
        )
    }

    @SuppressLint("SetJavaScriptEnabled")
    private fun load(
        path: String,
        script: String,
        dialogs: WebPageDialogs? = null,
        onTick: () -> Unit = {},
    ): String {
        val instrumentation = InstrumentationRegistry.getInstrumentation()
        assumeTrue(WebViewFeature.isFeatureSupported(WebViewFeature.WEB_MESSAGE_LISTENER))
        assumeTrue(WebViewFeature.isFeatureSupported(WebViewFeature.DOCUMENT_START_SCRIPT))
        val url = "https://color.test/$path".toHttpUrl()
        val result = CompletableDeferred<String>()
        lateinit var view: WebView
        instrumentation.runOnMainSync {
            view = WebView(instrumentation.targetContext)
            view.settings.javaScriptEnabled = true
            view.webViewClient = ColorPages()
            view.webChromeClient = dialogs
            view.installActionScript(url, script) { result.complete(it) }
            view.loadUrl(url.toString())
        }
        try {
            return runBlocking {
                withTimeout(10_000) {
                    while (!result.isCompleted) {
                        instrumentation.runOnMainSync(onTick)
                        delay(50)
                    }
                    result.await()
                }
            }
        } finally {
            instrumentation.runOnMainSync { view.destroy() }
        }
    }

    /** 所有内容在内存里应答，没有网络或账号依赖。子帧抢先发消息，跨站页检查注入是否泄漏。 */
    private class ColorPages : WebViewClient() {
        override fun shouldInterceptRequest(view: WebView, request: WebResourceRequest): WebResourceResponse {
            val html = when (request.url.toString()) {
                "https://color.test/start" -> """<iframe src="/frame" onload="location.replace('https://login.test/')"></iframe>"""
                "https://color.test/frame" -> """
                    <script>MaaWebNative.postMessage(JSON.stringify({method: 'submit', data: 'iframe'}));</script>
                """
                "https://login.test/" -> """
                    <script>
                        const leaked = typeof MaaWeb !== 'undefined' || typeof MaaWebNative !== 'undefined'
                            || typeof choose !== 'undefined';
                        location.replace('https://color.test/' + (leaked ? 'leaked' : 'done'));
                    </script>
                """
                "https://color.test/leaked" -> """<script>MaaWeb.postMessage('submit', 'leaked')</script>"""
                "https://color.test/done" -> """
                    <button data-color="blue">蓝色</button>
                    <script>document.querySelector('button').click(); MaaWeb.postMessage('submit', 'duplicate');</script>
                """
                "https://color.test/message" -> "<body>message</body>"
                else -> ""
            }
            return WebResourceResponse("text/html", "UTF-8", html.byteInputStream(Charsets.UTF_8))
        }
    }
}
