package com.aliothmoon.maafw.ui.components

import android.annotation.SuppressLint
import android.graphics.Bitmap
import android.view.ViewGroup
import android.webkit.RenderProcessGoneDetail
import android.webkit.WebResourceRequest
import android.webkit.WebView
import android.webkit.WebViewClient
import android.widget.Toast
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.viewinterop.AndroidView
import androidx.lifecycle.compose.LifecycleResumeEffect
import androidx.webkit.WebMessageCompat
import androidx.webkit.WebViewCompat
import androidx.webkit.WebViewFeature
import com.aliothmoon.maafw.MaaDispatchers
import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.runner.WebViewHost
import kotlinx.coroutines.withContext
import kotlinx.serialization.Serializable
import kotlinx.serialization.SerializationException
import kotlinx.serialization.json.Json
import okhttp3.HttpUrl
import okhttp3.HttpUrl.Companion.toHttpUrlOrNull
import org.koin.compose.koinInject
import timber.log.Timber

@Composable
internal fun WebViewActionDialog(isInPip: Boolean, host: WebViewHost = koinInject()) {
    LifecycleResumeEffect(isInPip) {
        host.foreground = !isInPip
        onPauseOrDispose { host.foreground = false }
    }
    val session = host.session ?: return
    key(session) {
        var origin by remember { mutableStateOf(session.url.origin()) }
        var webView by remember { mutableStateOf<WebView?>(null) }
        val close = { host.finish(session, null) }
        ActionWindow(
            title = origin,
            onClose = close,
            onBack = {
                val view = webView
                if (view != null && view.canGoBack()) view.goBack() else close()
            },
        ) {
            val script = session.script ?: return@ActionWindow
            ActionWebView(
                url = session.url,
                script = script,
                onViewChanged = { webView = it },
                onOriginChanged = { origin = it },
                onFinish = { host.finish(session, it) },
            )
        }
    }
}

@Composable
private fun ActionWebView(
    url: HttpUrl,
    script: String,
    onViewChanged: (WebView?) -> Unit,
    onOriginChanged: (String) -> Unit,
    onFinish: (String?) -> Unit,
) {
    var supported by remember { mutableStateOf(false) }
    val dialogs = remember { WebPageDialogs() }
    val context = LocalContext.current
    val fail = { message: Int, reason: String ->
        Timber.w("MaaFwAppWebView: %s", reason)
        Toast.makeText(context, message, Toast.LENGTH_LONG).show()
        onFinish(null)
    }
    LaunchedEffect(Unit) {
        // 首次查询能力可能加载 WebView 内核，不在窗口的布局过程中做这件事。
        supported = withContext(MaaDispatchers.IO) {
            // 系统没有启用的 WebView 时，能力查询直接抛 Error
            WebView.getCurrentWebViewPackage() != null &&
                WebViewFeature.isFeatureSupported(WebViewFeature.WEB_MESSAGE_LISTENER) &&
                WebViewFeature.isFeatureSupported(WebViewFeature.DOCUMENT_START_SCRIPT)
        }
        if (!supported) fail(R.string.web_action_update, "WebView missing or unsupported")
    }
    if (!supported) return
    AndroidView(
        modifier = Modifier.fillMaxSize(),
        factory = { ctx ->
            WebView(ctx).apply {
                // fillMaxSize 只约束 Compose 测量，WebView 在 WRAP_CONTENT 下可能按零高度计算网页视口。
                layoutParams = ViewGroup.LayoutParams(
                    ViewGroup.LayoutParams.MATCH_PARENT,
                    ViewGroup.LayoutParams.MATCH_PARENT,
                )
                webChromeClient = dialogs
                onViewChanged(this)
                openActionPage(url, script, onOriginChanged, onFinish) {
                    fail(R.string.web_action_crashed, "renderer gone")
                }
            }
        },
        onRelease = {
            onViewChanged(null)
            dialogs.cancel()
            it.destroy()
        },
    )
    WebPageDialog(dialogs)
}

internal fun HttpUrl.origin(): String = HttpUrl.Builder()
    .scheme(scheme).host(host).port(port)
    .build().toString().removeSuffix("/")

@SuppressLint("SetJavaScriptEnabled")
internal fun WebView.openActionPage(
    url: HttpUrl,
    script: String,
    showOrigin: (String) -> Unit,
    submit: (String) -> Unit,
    onRendererGone: () -> Unit,
) {
    settings.apply {
        javaScriptEnabled = true
        domStorageEnabled = true
        allowFileAccess = false
        allowContentAccess = false
    }
    webViewClient = object : WebViewClient() {
        override fun shouldOverrideUrlLoading(view: WebView, request: WebResourceRequest): Boolean =
            request.url.scheme != "https"

        override fun onPageStarted(view: WebView, url: String, favicon: Bitmap?) {
            url.toHttpUrlOrNull()?.let { showOrigin(it.origin()) }
        }

        // 返回 false 系统会连 App 进程一起杀掉
        override fun onRenderProcessGone(view: WebView, detail: RenderProcessGoneDetail): Boolean {
            onRendererGone()
            return true
        }
    }
    installActionScript(url, script, submit)
    loadUrl(url.toString())
}

@Serializable
private data class WebViewMessage(val method: String, val data: String)

// 弹窗在创建 WebView 前已检查这两项能力。
@SuppressLint("RequiresFeature")
internal fun WebView.installActionScript(url: HttpUrl, script: String, submit: (String) -> Unit) {
    // 登录可跨站跳转，但只有原始来源能看到消息接口；同源 iframe 也不能代主页面提交。
    val allowed = setOf(url.origin())
    WebViewCompat.addWebMessageListener(this, "MaaWebNative", allowed) { _, message, _, mainFrame, _ ->
        if (!mainFrame || message.type != WebMessageCompat.TYPE_STRING) return@addWebMessageListener
        val text = message.data ?: return@addWebMessageListener
        val call = try {
            Json.decodeFromString<WebViewMessage>(text)
        } catch (_: SerializationException) {
            Timber.w("MaaFwAppWebView: invalid message")
            return@addWebMessageListener
        }
        if (call.method == "submit") submit(call.data)
    }
    val bridge = """
        if (window === window.top) {
            window.MaaWeb = {
                postMessage(method, data) {
                    MaaWebNative.postMessage(JSON.stringify({ method, data }));
                }
            };
    """.trimIndent()
    WebViewCompat.addDocumentStartJavaScript(this, "$bridge\n$script\n}", allowed)
}
