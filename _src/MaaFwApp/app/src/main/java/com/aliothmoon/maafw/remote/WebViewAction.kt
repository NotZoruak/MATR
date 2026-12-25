package com.aliothmoon.maafw.remote

import com.aliothmoon.maafw.IMaaRunnerCallback
import com.aliothmoon.maafw.third.Ln
import kotlinx.serialization.SerialName
import kotlinx.serialization.Serializable
import java.util.concurrent.CompletableFuture
import java.util.concurrent.TimeUnit
import java.util.concurrent.TimeoutException
import java.util.concurrent.atomic.AtomicLong
import java.util.concurrent.atomic.AtomicReference

@Serializable
internal data class WebViewParams(
    val url: String,
    val script: String,
    val output: String,
    @SerialName("timeout_ms") val timeoutMs: Long = 180_000,
)

/** 只阻塞正在执行 Custom Action 的 native 线程。停止和 Binder 回复不需要等 worker。 */
internal class WebViewAction {
    private class Request(val id: Long) {
        val result = CompletableFuture<Boolean>()
    }

    private val sequence = AtomicLong()
    private val pending = AtomicReference<Request?>()

    fun run(args: WebViewParams, callback: IMaaRunnerCallback, isStopping: () -> Boolean): Boolean {
        // 给嵌套调用留出回包时间，不能等到 Agent 通信自身超时。
        if (args.timeoutMs !in 1..9 * 60_000L) {
            Ln.w("MaaFwAppWebView: invalid timeout_ms")
            return false
        }
        val request = Request(sequence.incrementAndGet())
        if (!pending.compareAndSet(null, request)) {
            Ln.w("MaaFwAppWebView: another request pending")
            return false
        }
        try {
            // 先发布 pending 再查停止标志，避免两者之间漏掉 stop()。
            if (isStopping()) return false
            val deadline = TimeUnit.NANOSECONDS.toMillis(System.nanoTime()) + args.timeoutMs
            callback.onWebViewRequested(request.id, args.url, args.script, args.output, deadline)
            val remaining = deadline - TimeUnit.NANOSECONDS.toMillis(System.nanoTime())
            return request.result.get(remaining, TimeUnit.MILLISECONDS)
        } catch (_: TimeoutException) {
            Ln.w("MaaFwAppWebView: timeout")
            return false
        } finally {
            pending.set(null)
            callback.onWebViewClosed(request.id)
        }
    }

    fun finish(id: Long, success: Boolean) {
        pending.get()?.takeIf { it.id == id }?.result?.complete(success)
    }

    fun cancel() {
        pending.get()?.result?.complete(false)
    }
}
