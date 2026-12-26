package com.aliothmoon.maafw.privileged

import android.content.Context
import android.os.IBinder
import com.aliothmoon.maafw.BuildConfig
import com.aliothmoon.maafw.constant.ShellDirs
import com.aliothmoon.maafw.domain.RemoteBackend
import com.aliothmoon.maafw.root.BootstrapRegistry
import io.mockk.CapturingSlot
import io.mockk.justRun
import io.mockk.mockk
import io.mockk.slot
import kotlinx.coroutines.CompletableDeferred
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertSame
import org.junit.Assert.assertTrue
import org.junit.Assume.assumeTrue
import org.junit.Test
import java.io.File
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.CountDownLatch
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit
import java.util.concurrent.TimeoutException
import java.util.concurrent.atomic.AtomicInteger

/**
 * 进程连接器基座行为：IPC 状态机高变更区，失败 / 竞态路径必须有真行为测试兜底
 */
class ProcessServiceConnectorBehaviorTest {

    private val logFile = File.createTempFile("connector", ".log").apply { delete() }

    @After
    fun tearDown() {
        logFile.delete()
    }

    private class FakeRegistry : BootstrapRegistry {
        val pending = ConcurrentHashMap<String, CompletableDeferred<IBinder>>()

        override fun register(token: String): CompletableDeferred<IBinder> =
            CompletableDeferred<IBinder>().also { pending[token] = it }

        override fun unregister(token: String) {
            pending.remove(token)?.cancel()
        }

        /** 模拟 provider 回投；token 已注销返回 false */
        fun attach(token: String, binder: IBinder): Boolean =
            pending.remove(token)?.complete(binder) == true
    }

    private class FakeHandle(private val alive: Boolean, private val code: Int?) : SpawnHandle {
        override fun isAlive(): Boolean = alive
        override fun exitCode(): Int? = code
    }

    private class FakeSpawner : ProcessSpawner {
        var handle: SpawnHandle? = null
        var spawnError: Throwable? = null
        var onSpawn: () -> Unit = {}
        var rootCapable: Boolean = true
        var onRun: (String) -> List<String> = { emptyList() }
        val runCommands = CopyOnWriteArrayList<String>()
        val spawnCalls = AtomicInteger()
        private val kills = LinkedBlockingQueue<String>()

        override fun mayRunAsRoot(): Boolean = rootCapable

        override fun wrapCommand(launcherPath: String, invocation: String): String = invocation

        override fun run(command: String): List<String> {
            runCommands += command
            return onRun(command)
        }

        override fun spawn(command: String): SpawnHandle? {
            spawnCalls.incrementAndGet()
            onSpawn()
            spawnError?.let { throw it }
            return handle
        }

        override fun killResidual(processName: String) {
            kills.add(processName)
        }

        val findCalls = AtomicInteger()
        var residual: (call: Int) -> List<ResidualProcess> = { emptyList() }
        val forceKilled = CopyOnWriteArrayList<Int>()

        override fun findProcesses(processName: String): List<ResidualProcess> =
            residual(findCalls.incrementAndGet())

        override fun forceKill(pids: List<Int>) {
            forceKilled += pids
        }

        fun awaitKill(): Boolean = kills.poll(2, TimeUnit.SECONDS) != null
        fun killCount(): Int = kills.size
    }

    private class FakeConnector(
        spawner: ProcessSpawner,
        registry: BootstrapRegistry,
        private val logFile: File,
        timeoutMs: Long,
        private val markerFile: File = File(logFile.parentFile, "${logFile.name}.repaired"),
        private val extRoot: String? = null,
    ) : ProcessServiceConnectorBackend(spawner, registry) {
        override val backend = RemoteBackend.ROOT
        override val eventPrefix = "FAKE"
        override val processNameSuffix = "fake"
        override val serviceClass: Class<*> = Any::class.java
        override val logFileName = "fake.log"
        override val spawnTimeoutMs = timeoutMs
        override val residualGraceMs = 900L

        private val tokens = LinkedBlockingQueue<String>()
        private val destroyed = LinkedBlockingQueue<IBinder>()

        override fun buildStartCommand(token: String, logFile: File): String {
            tokens.add(token)
            return "fake-cmd"
        }

        override fun externalFilesRepairMarkerFile(): File = markerFile

        override fun externalFilesRootPath(): String? = extRoot

        override fun debugLogFile(): File = logFile

        override fun destroyRemote(binder: IBinder) {
            destroyed.add(binder)
        }

        fun awaitToken(): String = tokens.poll(5, TimeUnit.SECONDS) ?: error("token never assigned")
        fun awaitDestroyed(): IBinder? = destroyed.poll(5, TimeUnit.SECONDS)
    }

    private class RecordingCallbacks : RemoteServiceConnectorBackend.Callbacks {
        val connected = mutableListOf<IBinder>()
        val errors = mutableListOf<Throwable>()
        val disconnected = AtomicInteger()
        private val connectedLatch = CountDownLatch(1)
        private val errorLatch = CountDownLatch(1)

        override fun onConnected(backend: RemoteBackend, binder: IBinder) {
            connected += binder
            connectedLatch.countDown()
        }

        override fun onDisconnected(backend: RemoteBackend) {
            disconnected.incrementAndGet()
        }

        override fun onError(backend: RemoteBackend, throwable: Throwable) {
            errors += throwable
            errorLatch.countDown()
        }

        fun awaitConnected() = connectedLatch.await(5, TimeUnit.SECONDS)
        fun awaitError() = errorLatch.await(5, TimeUnit.SECONDS)
    }

    private inner class Harness(timeoutMs: Long = 300L) {
        val spawner = FakeSpawner()
        val registry = FakeRegistry()
        val callbacks = RecordingCallbacks()
        val connector = FakeConnector(spawner, registry, logFile, timeoutMs).apply {
            initialize(mockk<Context>(relaxed = true))
        }

        /** 连接并回投一个 binder，返回其死亡回调 */
        fun connectAndAttach(): CapturingSlot<IBinder.DeathRecipient> {
            val binder = mockk<IBinder>(relaxed = true)
            val recipient = slot<IBinder.DeathRecipient>()
            justRun { binder.linkToDeath(capture(recipient), any()) }
            connector.connect(callbacks)
            assertTrue(registry.attach(connector.awaitToken(), binder))
            assertTrue(callbacks.awaitConnected())
            return recipient
        }
    }

    @Test
    fun spawnFailure_reportsOnceWithoutRetry() {
        val h = Harness()
        h.spawner.spawnError = IllegalStateException("launcher missing")

        h.connector.connect(h.callbacks)
        assertTrue(h.callbacks.awaitError())

        assertEquals(1, h.spawner.spawnCalls.get())
        assertEquals("launcher missing", h.callbacks.errors.single().message)
        assertTrue("失败后 token 必须注销", h.registry.pending.isEmpty())
        assertEquals("没拉起来就没有残留可清", 0, h.spawner.killCount())
    }

    @Test
    fun binderNeverArrives_timesOutAsTimeoutException() {
        val h = Harness(timeoutMs = 300L)

        h.connector.connect(h.callbacks)
        assertTrue(h.callbacks.awaitError())

        val error = h.callbacks.errors.single()
        assertTrue(
            "超时必须转成 TimeoutException 而非泄漏 CancellationException",
            error is TimeoutException,
        )
        assertTrue(error.message!!.contains("300ms"))
        assertTrue("超时必须清残留进程", h.spawner.awaitKill())
    }

    @Test
    fun launcherLogTail_isAppendedToFailure() {
        val h = Harness(timeoutMs = 300L)
        h.spawner.onSpawn = { logFile.writeText("[I] launcher start\n[E] execv failed: EACCES\n") }

        h.connector.connect(h.callbacks)
        assertTrue(h.callbacks.awaitError())

        val message = h.callbacks.errors.single().message!!
        assertTrue(
            message,
            message.contains("launcher log tail: [I] launcher start | [E] execv failed: EACCES"),
        )
    }

    @Test
    fun processExitsBeforeBinder_failsFastWithExitCode() {
        val h = Harness(timeoutMs = 10_000L)
        h.spawner.handle = FakeHandle(alive = false, code = 126)

        val start = System.currentTimeMillis()
        h.connector.connect(h.callbacks)
        assertTrue(h.callbacks.awaitError())
        val elapsed = System.currentTimeMillis() - start

        val error = h.callbacks.errors.single()
        assertTrue("进程先退出必须秒级失败而非等满超时 (elapsed=${elapsed}ms)", elapsed < 3_000)
        assertTrue(error is ProcessExitedException)
        assertEquals(126, (error as ProcessExitedException).exitCode)
        assertTrue(h.spawner.awaitKill())
    }

    @Test
    fun processAliveUntilBinder_connects() {
        val h = Harness(timeoutMs = 5_000L)
        h.spawner.handle = FakeHandle(alive = true, code = null)

        h.connectAndAttach()

        assertEquals(1, h.callbacks.connected.size)
        assertTrue(h.callbacks.errors.isEmpty())
        assertFalse(h.connector.isConnecting)
        assertEquals("成功路径不得清进程", 0, h.spawner.killCount())
    }

    @Test
    fun disconnectThenLateBinder_isDropped() {
        val h = Harness(timeoutMs = 5_000L)
        h.connector.connect(h.callbacks)
        val token = h.connector.awaitToken()

        h.connector.disconnect(null)

        assertFalse("disconnect 后 token 应已注销", h.registry.attach(token, mockk(relaxed = true)))
        assertTrue("迟到的 binder 不得触发 onConnected", h.callbacks.connected.isEmpty())
        assertTrue("未连上就断开必须清残留进程", h.spawner.awaitKill())
    }

    @Test
    fun deathOfOldToken_isIgnored() {
        val h = Harness(timeoutMs = 5_000L)
        val recipient = h.connectAndAttach()

        // 第二次连接发起后，旧 binder 的死讯必须被丢弃（回调同步，无需等待）
        h.connector.connect(h.callbacks)
        h.connector.awaitToken()
        recipient.captured.binderDied()

        assertEquals("旧 token 死讯不得触发 onDisconnected", 0, h.callbacks.disconnected.get())
        h.connector.disconnect(null)
    }

    @Test
    fun deathOfCurrentToken_reportsDisconnected() {
        val h = Harness(timeoutMs = 5_000L)
        val recipient = h.connectAndAttach()

        recipient.captured.binderDied()

        assertEquals("当前连接死讯必须上抛", 1, h.callbacks.disconnected.get())
    }

    @Test
    fun binderFromSupersededConnect_isDropped() {
        val h = Harness(timeoutMs = 5_000L)
        h.connector.connect(h.callbacks)
        val token1 = h.connector.awaitToken()

        h.connector.connect(h.callbacks)
        val token2 = h.connector.awaitToken()

        assertFalse("被取代的 token 应已注销", h.registry.attach(token1, mockk(relaxed = true)))
        assertNotNull("新 token 仍在等待", h.registry.pending[token2])
        assertTrue(h.callbacks.connected.isEmpty())
        h.connector.disconnect(null)
    }

    @Test
    fun binderArrivedThenSuperseded_isDestroyed() {
        val h = Harness(timeoutMs = 5_000L)
        val binder = mockk<IBinder>(relaxed = true)
        h.spawner.onSpawn = {
            h.spawner.onSpawn = {}
            // 回投已到、连接器还没认领就被新一轮连接取代
            h.registry.attach(h.connector.awaitToken(), binder)
            h.connector.connect(h.callbacks)
        }

        h.connector.connect(h.callbacks)

        assertSame("没人认领的回投必须收掉", binder, h.connector.awaitDestroyed())
        assertTrue(h.callbacks.connected.isEmpty())
        h.connector.disconnect(null)
    }

    @Test
    fun residualExitingWithinGrace_isLeftAlone() {
        val h = Harness(timeoutMs = 5_000L)
        h.spawner.residual = { call -> if (call == 1) listOf(ResidualProcess(42, "00:03")) else emptyList() }

        h.connectAndAttach()

        assertTrue("宽限内自己退出的不得硬杀", h.spawner.forceKilled.isEmpty())
        assertEquals(1, h.spawner.spawnCalls.get())
    }

    @Test
    fun residualStuckPastGrace_isForceKilledBeforeSpawn() {
        val h = Harness(timeoutMs = 5_000L)
        h.spawner.residual = { listOf(ResidualProcess(42, "1-02:03:04")) }
        var killedBeforeSpawn: List<Int>? = null
        h.spawner.onSpawn = { killedBeforeSpawn = h.spawner.forceKilled.toList() }

        h.connectAndAttach()

        assertEquals("超期残留必须在拉起前硬杀", listOf(42), killedBeforeSpawn)
    }

    @Test
    fun externalFilesRepair_marksDoneOnlyAfterUid0Confirms_andSkipsSubsequentRuns() {
        val marker = File.createTempFile("uid0-repair-marker", ".flag").apply { delete() }
        try {
            val spawner = FakeSpawner()
            val registry = FakeRegistry()
            val connector = FakeConnector(
                spawner = spawner,
                registry = registry,
                logFile = logFile,
                timeoutMs = 5_000L,
                markerFile = marker,
                extRoot = "/storage/emulated/0/Android/data/com.example/files",
            ).apply {
                initialize(mockk<Context>(relaxed = true))
            }

            fun connectOnce() {
                val callbacks = RecordingCallbacks()
                val binder = mockk<IBinder>(relaxed = true)
                connector.connect(callbacks)
                assertTrue(registry.attach(connector.awaitToken(), binder))
                assertTrue(callbacks.awaitConnected())
            }

            // 1. Shizuku adb 模式（mayRunAsRoot=false）：不跑修复也不写标记
            spawner.rootCapable = false
            connectOnce()
            assertFalse(marker.isFile)
            assertTrue(spawner.runCommands.isEmpty())

            // 2. 通道未知/非 uid 0 跑了命令但无回显：仍不写标记
            spawner.rootCapable = true
            spawner.onRun = { emptyList() }
            connectOnce()
            assertFalse(marker.isFile)
            assertEquals(1, spawner.runCommands.size)
            assertTrue(spawner.runCommands.single().contains("echo $EXTERNAL_FILES_REPAIRED_MARKER"))

            // 3. 切回 root 实跑并回显确认：落盘一次性标记
            spawner.onRun = { listOf(EXTERNAL_FILES_REPAIRED_MARKER) }
            connectOnce()
            assertTrue(marker.isFile)
            assertEquals(2, spawner.runCommands.size)

            // 4. 第二次 root 拉起不再扫描外部目录
            connectOnce()
            assertEquals(2, spawner.runCommands.size)
        } finally {
            marker.delete()
        }
    }

    @Test
    fun shellOwnershipRepair_alwaysCoversSharedAgentRoot() {
        val cmd = shellOwnershipRepairCommand(ShellDirs.AGENT_ROOT.absolutePath)
        assertTrue(cmd.contains(ShellDirs.AGENT_ROOT.absolutePath))
        assertTrue(cmd.contains("chown -h 2000:2000"))
    }

    /** 到期提醒：1736e50d 一次性属主修复到 [EXTERNAL_FILES_REPAIR_REMOVABLE_SINCE] 后整块删除 */
    @Test
    fun externalFilesRepairMigration_hasNotReachedRemovableSince() {
        fun parseVersion(v: String): List<Int>? =
            Regex("""^v?(\d+)\.(\d+)\.(\d+)""").find(v)?.groupValues?.drop(1)?.map(String::toInt)

        // 浅克隆或没拉 tag 时版本名退化成短哈希，判不了到没到期
        val current = parseVersion(BuildConfig.MAFW_APP_VERSION)
        assumeTrue("版本名 ${BuildConfig.MAFW_APP_VERSION} 不是 x.y.z", current != null)
        val removable = parseVersion(EXTERNAL_FILES_REPAIR_REMOVABLE_SINCE)!!
        val cmp = current!!.zip(removable).map { (a, b) -> a.compareTo(b) }.firstOrNull { it != 0 } ?: 0
        assertTrue(
            "external files uid 0 repair 已到可删除版本 $EXTERNAL_FILES_REPAIR_REMOVABLE_SINCE" +
                "（当前 ${BuildConfig.MAFW_APP_VERSION}），整块删除修复逻辑与本测试",
            cmp < 0,
        )
    }
}
