package com.aliothmoon.maafw.runner

import android.content.Context
import android.widget.Toast
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import com.aliothmoon.maafw.MaaDispatchers
import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.RemoteService
import com.aliothmoon.maafw.project.PiInstaller
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import okhttp3.HttpUrl
import okhttp3.HttpUrl.Companion.toHttpUrlOrNull
import timber.log.Timber
import java.io.IOException
import java.util.concurrent.TimeUnit

internal class WebViewRequest(
    val executionId: String,
    val id: Long,
    val url: String,
    val script: String,
    val output: String,
    val deadlineMs: Long,
    val service: RemoteService,
) {
    // 回复原来发起请求的服务，不转交给重连后的新进程。
    fun reply(success: Boolean) {
        runCatching { service.finishWebView(id, success) }
            .onFailure { Timber.w("MaaFwAppWebView: reply failed") }
    }
}

internal class WebViewSession(val url: HttpUrl) {
    var script by mutableStateOf<String?>(null)
    // 只收首次提交，关闭时交 null。网页拿不到保存路径。
    val result = CompletableDeferred<String?>()
}

/** Binder 只更新请求。关闭或远端断开时，collectLatest 同时取消等待和正在准备的写入。 */
class WebViewHost(
    private val context: Context,
    private val installer: PiInstaller,
    /** 取值函数而不是实例：屏保 → FocusDispatcher → RunnerPort → 这里成环 */
    private val screenSaver: () -> RunScreenSaver,
    scope: CoroutineScope,
) {
    private val current = MutableStateFlow<WebViewRequest?>(null)
    internal var foreground = false
    internal var session by mutableStateOf<WebViewSession?>(null)
        private set

    init {
        scope.launch(Dispatchers.Main.immediate) {
            current.collectLatest { request ->
                if (request == null) return@collectLatest
                val success = try {
                    show(request)
                } catch (e: CancellationException) {
                    throw e
                } catch (e: WebViewInputError) {
                    reject(R.string.web_action_open_failed, e.reason)
                } catch (e: IOException) {
                    reject(R.string.web_action_open_failed, "script read failed: ${e.javaClass.simpleName}")
                } catch (e: Exception) {
                    reject(R.string.web_action_open_failed, "page preparation failed: ${e.javaClass.simpleName}")
                } finally {
                    session = null
                    // 任务停止与超时走的是取消，照样要盖回去
                    withContext(NonCancellable) { screenSaver().restore() }
                }
                request.reply(success)
            }
        }
    }

    internal fun open(request: WebViewRequest) {
        current.value = request
    }

    internal fun close(executionId: String, id: Long? = null) {
        current.update { it?.takeUnless { req -> req.executionId == executionId && (id == null || req.id == id) } }
    }

    internal fun finish(opened: WebViewSession, text: String?) {
        if (session !== opened) return
        session = null
        opened.result.complete(text)
    }

    private suspend fun show(request: WebViewRequest): Boolean {
        if (!foreground) return reject(R.string.web_action_foreground, "not in foreground")
        val url = request.url.toHttpUrlOrNull()
        if (url == null || !url.isHttps || '*' in url.host || url.username.isNotEmpty() || url.password.isNotEmpty()) {
            return reject(R.string.web_action_open_failed, "invalid url")
        }
        // 屏保是悬浮窗，会盖住网页；Activity 在它下面仍是 RESUMED，上面的前台检查拦不住
        screenSaver().lift()
        // 请求通过校验就打开窗口；读取脚本只影响下方内容，期间仍能关闭窗口。
        val opened = WebViewSession(url)
        session = opened
        val (files, script) = withContext(MaaDispatchers.IO) {
            val files = WebViewFiles(installer.installedDir(), request.output)
            files to files.readScript(request.script)
        }
        opened.script = script
        val text = opened.result.await() ?: return false
        return try {
            withContext(MaaDispatchers.IO) {
                files.writeResult(text) {
                    current.value === request && TimeUnit.NANOSECONDS.toMillis(System.nanoTime()) < request.deadlineMs
                }
            }
        } catch (e: IOException) {
            reject(R.string.web_action_save_failed, "result write failed: ${e.javaClass.simpleName}")
        }
    }

    private fun reject(message: Int, reason: String): Boolean {
        Timber.w("MaaFwAppWebView: %s", reason)
        Toast.makeText(context, message, Toast.LENGTH_LONG).show()
        return false
    }
}
