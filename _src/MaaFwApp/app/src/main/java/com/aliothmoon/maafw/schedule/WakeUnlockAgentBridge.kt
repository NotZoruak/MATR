package com.aliothmoon.maafw.schedule

import com.aliothmoon.maafw.settings.AppSettingsGateway
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import timber.log.Timber
import java.io.BufferedReader
import java.io.BufferedWriter
import java.io.Closeable
import java.io.InputStreamReader
import java.io.OutputStreamWriter
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.ServerSocket
import java.net.Socket
import java.security.SecureRandom

/** 为 Agent 提供仅限本机访问的唤醒解锁桥接，不把锁屏凭据下发到 Agent。 */
class WakeUnlockAgentBridge(
    private val engine: WakeUnlockEngine,
    private val settings: AppSettingsGateway,
    private val gestures: UnlockGestureReader,
) : Closeable {

    private val token = ByteArray(TOKEN_BYTES).also(SecureRandom()::nextBytes)
        .joinToString("") { "%02x".format(it.toInt() and 0xff) }
    private val lock = Any()
    private var server: ServerSocket? = null
    private var thread: Thread? = null

    /** 启动本机桥接服务；重复调用不会创建多个监听端口。 */
    fun start() {
        synchronized(lock) {
            if (server != null) return
            val socket = ServerSocket()
            socket.reuseAddress = true
            socket.bind(InetSocketAddress(InetAddress.getByName("127.0.0.1"), 0))
            server = socket
            thread = Thread({ serve(socket) }, "MaaFwApp-WakeUnlockBridge").apply {
                isDaemon = true
                start()
            }
            Timber.i("wake unlock agent bridge started on loopback:%d", socket.localPort)
        }
    }

    /** 返回给 Agent 子进程的环境变量；环境中只有随机令牌，不包含 PIN 或手势。 */
    fun agentEnvironment(): Map<String, String> {
        start()
        val port = synchronized(lock) { checkNotNull(server).localPort }
        return mapOf(
            ENV_PORT to port.toString(),
            ENV_TOKEN to token,
        )
    }

    private fun serve(socket: ServerSocket) {
        while (!socket.isClosed) {
            runCatching { socket.accept() }
                .onSuccess(::handle)
                .onFailure {
                    if (!socket.isClosed) Timber.w(it, "wake unlock agent bridge accept failed")
                }
        }
    }

    private fun handle(socket: Socket) {
        socket.use { client ->
            runCatching {
                client.soTimeout = REQUEST_TIMEOUT_MS.toInt()
                val reader = BufferedReader(InputStreamReader(client.getInputStream(), Charsets.UTF_8))
                val writer = BufferedWriter(OutputStreamWriter(client.getOutputStream(), Charsets.UTF_8))
                val requestToken = reader.readLine()
                val operation = reader.readLine()
                val result = if (requestToken != token) {
                    WakeResult.UNSUPPORTED
                } else {
                    when (operation) {
                        OP_WAKE -> runBlocking {
                            runCatching {
                                withTimeout(REQUEST_TIMEOUT_MS) { engine.unlockConfigured(settings, gestures) }
                            }.getOrElse {
                                Timber.w(it, "wake unlock agent bridge operation timed out or failed")
                                WakeResult.IPC_FAILED
                            }
                        }
                        OP_SLEEP -> runBlocking {
                            runCatching {
                                withTimeout(REQUEST_TIMEOUT_MS) { engine.lockAndSleep() }
                            }.getOrElse {
                                Timber.w(it, "lock and sleep agent bridge operation timed out or failed")
                                WakeResult.IPC_FAILED
                            }
                        }
                        else -> WakeResult.UNSUPPORTED
                    }
                }
                writer.write(result.code.toString())
                writer.newLine()
                writer.flush()
            }.onFailure { Timber.w(it, "wake unlock agent bridge request failed") }
        }
    }

    override fun close() {
        synchronized(lock) {
            server?.close()
            server = null
            thread = null
        }
    }

    private companion object {
        const val ENV_PORT = "PI_MATR_WAKE_UNLOCK_PORT"
        const val ENV_TOKEN = "PI_MATR_WAKE_UNLOCK_TOKEN"
        const val OP_WAKE = "wake"
        const val OP_SLEEP = "sleep"
        const val TOKEN_BYTES = 24
        const val REQUEST_TIMEOUT_MS = 180_000L
    }
}
