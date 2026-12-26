package com.aliothmoon.maafw.log

import android.content.ContentResolver
import android.content.Context
import android.net.Uri
import android.provider.DocumentsContract
import androidx.core.content.FileProvider
import io.mockk.clearMocks
import io.mockk.clearStaticMockk
import io.mockk.every
import io.mockk.mockk
import io.mockk.mockkObject
import io.mockk.mockkStatic
import io.mockk.unmockkObject
import io.mockk.unmockkStatic
import com.aliothmoon.maafw.MaaDispatchers
import io.mockk.verify
import java.io.IOException
import java.io.OutputStream
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.test.runTest
import org.junit.After
import org.junit.AfterClass
import org.junit.Assume.assumeTrue
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.BeforeClass
import org.junit.Test
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.File
import java.nio.file.Files
import java.nio.file.attribute.PosixFileAttributeView
import java.nio.file.attribute.PosixFilePermission
import java.util.Random
import java.util.zip.GZIPOutputStream
import java.util.zip.ZipFile
import java.util.zip.ZipInputStream
import kotlin.io.path.createTempDirectory

class LogExportServiceTest {

    private lateinit var base: File
    private lateinit var cacheExportDir: File

    @Before
    fun setUp() {
        base = createTempDirectory("log-export-service").toFile()
        cacheExportDir = createTempDirectory("log-export-cache").toFile()
        clearMocks(MaaDispatchers)
        clearStaticMockk(FileProvider::class)
        every { MaaDispatchers.IO } returns Dispatchers.Unconfined
    }

    @After
    fun tearDown() {
        base.deleteRecursively()
        cacheExportDir.deleteRecursively()
    }

    @Test
    fun `empty exports still contain device info`() = runTest {
        val zip = service().exportZip()

        assertNotNull(zip)
        ZipFile(zip).use { archive ->
            assertEquals(listOf("device_info.txt"), archive.entries().toList().map { it.name })
            assertEquals("device snapshot", archive.getInputStream(archive.getEntry("device_info.txt")).readBytes().decodeToString())
        }
    }

    @Test
    fun `log entries are packed and properties stay debug only`() = runTest {
        val log = File(base, "log/app.log").apply {
            parentFile!!.mkdirs()
            writeText("app log")
        }

        val zip = service().exportZip()

        assertNotNull(zip)
        ZipFile(zip).use { archive ->
            val names = archive.entries().toList().map { it.name }
            assertEquals(listOf("device_info.txt", "log/app.log"), names)
            assertEquals("device snapshot", archive.getInputStream(archive.getEntry("device_info.txt")).readBytes().decodeToString())
            assertEquals("app log", archive.getInputStream(archive.getEntry("log/app.log")).readBytes().decodeToString())
        }
        assertTrue(log.exists())
    }

    /** MaaFramework 会把替换后的 pipeline_override 原样写进 maafw.log，只能在导出这一步打码 */
    @Test
    fun `password plaintexts are masked in text logs only`() = runTest {
        File(base, "log/maafw.log").apply {
            parentFile!!.mkdirs()
            writeText("override={\"pin\":\"secret12\",\"code\":\"abc\"}\r\nsecret1234 again")
        }
        val image = byteArrayOf(0x73, 0x65, 0x63, 0x72, 0x65, 0x74, 0x31, 0x32)
        File(base, "debug/on_error/shot.png").apply {
            parentFile!!.mkdirs()
            writeBytes(image)
        }

        val zip = service(secrets = listOf("secret12", "secret1234", "abc")).exportZip()

        ZipFile(zip!!).use { archive ->
            assertEquals(
                "override={\"pin\":\"***\",\"code\":\"abc\"}\n*** again\n",
                archive.getInputStream(archive.getEntry("log/maafw.log")).readBytes().decodeToString(),
            )
            assertTrue(image.contentEquals(archive.getInputStream(archive.getEntry("debug/on_error/shot.png")).readBytes()))
        }
    }

    @Test
    fun `unreadable log file is skipped without failing export`() = runTest {
        assumeTrue(
            Files.getFileStore(base.toPath())
                .supportsFileAttributeView(PosixFileAttributeView::class.java)
        )
        val readable = File(base, "log/app.log").apply {
            parentFile!!.mkdirs()
            writeText("app log")
        }
        val unreadable = File(base, "debug/logcat/service.log").apply {
            parentFile!!.mkdirs()
            writeText("privileged log")
        }

        try {
            Files.setPosixFilePermissions(unreadable.toPath(), setOf(PosixFilePermission.OWNER_WRITE))
            val zip = service().exportZip()

            assertNotNull(zip)
            ZipFile(zip).use { archive ->
                val names = archive.entries().toList().map { it.name }
                assertEquals(listOf("device_info.txt", "log/app.log", "export_skipped.txt"), names)
                assertEquals(
                    "app log",
                    archive.getInputStream(archive.getEntry("log/app.log")).readBytes().decodeToString()
                )
                assertTrue(
                    archive.getInputStream(archive.getEntry("export_skipped.txt"))
                        .readBytes()
                        .decodeToString()
                        .startsWith("debug/logcat/service.log:")
                )
            }
        } finally {
            Files.setPosixFilePermissions(
                unreadable.toPath(),
                setOf(PosixFilePermission.OWNER_READ, PosixFilePermission.OWNER_WRITE)
            )
        }
        assertTrue(readable.exists())
        assertTrue(unreadable.exists())
    }

    /** 必带的不看预算 */
    @Test
    fun `backups and images past the size budget are dropped and listed`() = runTest {
        File(base, "log/maafw.log").apply {
            parentFile!!.mkdirs()
            writeText("current")
        }
        File(base, "log/maafw.bak.2026.10.08-10.34.10.978.log").writeText("older")
        File(base, "log/on_error/shot.png").apply {
            parentFile!!.mkdirs()
            writeBytes(byteArrayOf(1, 2, 3))
        }

        ZipFile(service(maxZipBytes = 1).exportZip()!!).use { archive ->
            assertEquals(
                listOf("device_info.txt", "log/maafw.log", "export_skipped.txt"),
                archive.entries().toList().map { it.name },
            )
            assertEquals(
                setOf(
                    "log/maafw.bak.2026.10.08-10.34.10.978.log: over export size budget",
                    "log/on_error/shot.png: over export size budget",
                ),
                archive.getInputStream(archive.getEntry("export_skipped.txt")).readBytes().decodeToString().lines().toSet(),
            )
        }

        ZipFile(service().exportZip()!!).use { archive ->
            assertEquals(
                setOf("device_info.txt", "log/maafw.log", "log/maafw.bak.2026.10.08-10.34.10.978.log", "log/on_error/shot.png"),
                archive.entries().toList().map { it.name }.toSet(),
            )
        }

        // 存到本机的全量包不过预算
        ZipFile(service(maxZipBytes = 1).exportZip(sizeLimited = false)!!).use { archive ->
            assertEquals(
                setOf("device_info.txt", "log/maafw.log", "log/maafw.bak.2026.10.08-10.34.10.978.log", "log/on_error/shot.png"),
                archive.entries().toList().map { it.name }.toSet(),
            )
        }
    }

    /** 只靠各目录轮流装，三个截图目录各分三分之一；错图先拿走剩下预算的一半 */
    @Test
    fun `newest error shots claim half of the remaining budget first`() = runTest {
        val now = System.currentTimeMillis()
        fun image(path: String, seed: Int, ageMs: Long) = File(base, path).apply {
            parentFile!!.mkdirs()
            // 随机字节压不动，每张在包里约占 40KB
            writeBytes(ByteArray(40_000).also { Random(seed.toLong()).nextBytes(it) })
            setLastModified(now - ageMs)
        }
        for (i in 1..8) {
            image("log/on_error/e$i.png", i, i * 60_000L)
            image("log/focus/f$i.png", 100 + i, i * 60_000L - 1_000)
            image("log/manual/m$i.png", 200 + i, i * 60_000L - 2_000)
        }

        ZipFile(service(maxZipBytes = 365_000).exportZip()!!).use { archive ->
            val names = archive.entries().toList().map { it.name }.toSet()
            assertTrue((1..4).all { "log/on_error/e$it.png" in names })
            assertTrue((5..8).none { "log/on_error/e$it.png" in names })
        }
    }

    private fun packedText(zip: File, name: String): String? = ZipFile(zip).use { archive ->
        archive.getEntry(name)?.let { archive.getInputStream(it).readBytes().decodeToString() }
    }

    private fun frameworkLog(path: String, vararg lines: String) = File(base, path).apply {
        parentFile!!.mkdirs()
        writeText(lines.joinToString("\n", postfix = "\n"))
    }

    private val event = "[2026-12-19 16:10:19.000][INF][EventDispatcher.hpp] !!!OnEventNotify!!! [msg=Node.Recognition.Failed]"

    /** 事件行在外壳与每个 agent 的 maafw.log 里各写一份，限体积时只留外壳那份 */
    @Test
    fun `duplicate events are dropped from agent framework logs`() = runTest {
        frameworkLog("log/maafw.log", event, "shell")
        frameworkLog("pi/debug/maafw.log", event, "agent pin=secret12", event)
        frameworkLog("pi/debug/go-service.log", "$event quoted")

        val limited = service(secrets = listOf("secret12"), maxZipBytes = 1_000_000).exportZip()!!
        assertEquals("$event\nshell\n", packedText(limited, "log/maafw.log"))
        assertEquals("agent pin=***\n", packedText(limited, "pi/debug/maafw.log"))
        assertEquals("$event quoted\n", packedText(limited, "pi/debug/go-service.log"))
        assertEquals(
            "pi/debug/maafw.log: 2 event lines left out, duplicates of the shell maafw.log",
            packedText(limited, "export_skipped.txt"),
        )

        val full = service(maxZipBytes = 1_000_000).exportZip(sizeLimited = false)!!
        assertEquals("$event\nagent pin=secret12\n$event\n", packedText(full, "pi/debug/maafw.log"))
        assertNull(packedText(full, "export_skipped.txt"))
    }

    @Test
    fun `agent events stay when the shell framework log is missing`() = runTest {
        frameworkLog("pi/debug/maafw.log", event, "agent")

        val zip = service(maxZipBytes = 1_000_000).exportZip()!!

        assertEquals("$event\nagent\n", packedText(zip, "pi/debug/maafw.log"))
    }

    @Test
    fun `oversized logs keep only whole lines from the tail`() = runTest {
        val lines = (100..199).map { "line $it" }.toTypedArray()
        frameworkLog("log/maafw.log", *lines)
        frameworkLog("pi/debug/go-service.log", *lines)

        // 每行 9 字节，切点落在行中间
        val zip = service(maxZipBytes = 1_000_000, logTailBytes = 40).exportZip()!!

        assertEquals("line 196\nline 197\nline 198\nline 199\n", packedText(zip, "log/maafw.log"))
        assertEquals("line 198\nline 199\n", packedText(zip, "pi/debug/go-service.log"))
        assertEquals(
            setOf(
                "log/maafw.log: first 860 bytes left out, only the tail is packed",
                "pi/debug/go-service.log: first 880 bytes left out, only the tail is packed",
            ),
            packedText(zip, "export_skipped.txt")!!.lines().toSet(),
        )

        val full = service(logTailBytes = 40).exportZip(sizeLimited = false)!!
        assertEquals(900, packedText(full, "log/maafw.log")!!.length)
    }

    /** 截图再多，运行记录、agent 日志与最近一份主日志备份也得在包里 */
    @Test
    fun `run records agent logs and the newest backup survive a flood of screenshots`() = runTest {
        val now = System.currentTimeMillis()
        fun random(path: String, size: Int, ageMs: Long) = File(base, path).apply {
            parentFile!!.mkdirs()
            writeBytes(ByteArray(size).also { Random(path.hashCode().toLong()).nextBytes(it) })
            setLastModified(now - ageMs)
        }
        frameworkLog("log/maafw.log", "shell")
        frameworkLog("log/run/run_a.jsonl", "run").setLastModified(now - 3_600_000L)
        frameworkLog("pi/debug/go-service.log", "agent").setLastModified(now - 3_600_000L)
        random("log/maafw.bak.2026.12.19-16.10.20.077.log.gz", 100_000, 3_000_000L)
        random("log/maafw.bak.2026.12.19-14.21.38.903.log.gz", 100_000, 9_000_000L)
        random("pi/debug/maafw.bak.2026.12.19-14.21.38.903.log.gz", 100_000, 1_000L)
        for (i in 1..20) random("log/on_error/e$i.png", 40_000, i * 1_000L)

        ZipFile(service(maxZipBytes = 300_000).exportZip()!!).use { archive ->
            val names = archive.entries().toList().map { it.name }.toSet()
            assertTrue("log/run/run_a.jsonl" in names)
            assertTrue("pi/debug/go-service.log" in names)
            assertTrue("log/maafw.bak.2026.12.19-16.10.20.077.log.gz" in names)
            assertTrue("log/on_error/e1.png" in names)
            assertFalse("pi/debug/maafw.bak.2026.12.19-14.21.38.903.log.gz" in names)
        }
    }

    /** v6 起轮转备份压成了 .log.gz，里面的明文一样要打码 */
    @Test
    fun `gzipped backups are unpacked to mask passwords`() = runTest {
        val name = "log/maafw.bak.2026.12.01-08.00.00.000.log.gz"
        val backup = File(base, name).apply {
            parentFile!!.mkdirs()
            GZIPOutputStream(outputStream()).use { it.write("pin=secret12\r\nok\n".toByteArray()) }
        }

        ZipFile(service(secrets = listOf("secret12")).exportZip()!!).use { archive ->
            assertEquals(listOf("device_info.txt", name.removeSuffix(".gz")), archive.entries().toList().map { it.name })
            assertEquals("pin=***\nok\n", archive.getInputStream(archive.getEntry(name.removeSuffix(".gz"))).readBytes().decodeToString())
        }
        // 没有要打码的就原样带，不白解一遍
        ZipFile(service().exportZip()!!).use { archive ->
            assertTrue(backup.readBytes().contentEquals(archive.getInputStream(archive.getEntry(name)).readBytes()))
        }
    }

    @Test
    fun `broken gzip never leaks plaintext`() = runTest {
        File(base, "log/maafw.bak.2026.12.01-08.00.00.000.log.gz").apply {
            parentFile!!.mkdirs()
            writeText("pin=secret12")
        }
        val whole = ByteArrayOutputStream().also { bytes ->
            GZIPOutputStream(bytes).use { gz -> repeat(5_000) { gz.write("pin=secret12 line $it\n".toByteArray()) } }
        }.toByteArray()
        File(base, "log/maafw.bak.2026.12.02-08.00.00.000.log.gz").writeBytes(whole.copyOf(whole.size / 2))

        ZipFile(service(secrets = listOf("secret12")).exportZip()!!).use { archive ->
            val entries = archive.entries().toList()
            entries.forEach { entry ->
                assertFalse(archive.getInputStream(entry).readBytes().decodeToString().contains("secret12"))
            }
            val skipped = archive.getInputStream(archive.getEntry("export_skipped.txt")).readBytes().decodeToString().lines()
            assertEquals(2, skipped.size)
            assertTrue(skipped.all { it.startsWith("log/maafw.bak.2026.12.0") })
        }
    }

    @Test
    fun `falls back to cache export dir when external export dir is unavailable`() = runTest {
        // 用同名普通文件占住 log，模拟外置日志目录不可写
        File(base, "log").writeText("blocked")

        val zip = service().exportZip()

        assertNotNull(zip)
        assertEquals(cacheExportDir.canonicalFile, zip!!.parentFile!!.canonicalFile)
        ZipFile(zip).use { archive ->
            assertEquals(listOf("device_info.txt"), archive.entries().toList().map { it.name })
        }
    }

    @Test
    fun `streams directly to saf uri when both export directories are unavailable`() = runTest {
        File(base, "log").writeText("blocked")
        val blockedFallback = File(cacheExportDir, "blocked_file").apply { writeText("not a dir") }
        val output = ByteArrayOutputStream()
        val uri = mockk<Uri>()
        val resolver = mockk<ContentResolver> {
            every { openOutputStream(uri) } returns output
            every { query(uri, any(), any(), any(), any()) } returns null
        }
        val ctx = mockk<Context> {
            every { contentResolver } returns resolver
        }

        val name = service(context = ctx, fallbackDir = blockedFallback).exportTo(uri, sizeLimited = true)

        assertNotNull(name)
        val entries = mutableListOf<String>()
        ZipInputStream(ByteArrayInputStream(output.toByteArray())).use { zis ->
            while (true) {
                val entry = zis.nextEntry ?: break
                entries += entry.name
            }
        }
        assertEquals(listOf("device_info.txt"), entries)
    }

    @Test
    fun `shareIntent returns null when FileProvider throws`() = runTest {
        val ctx = mockk<Context> {
            every { packageName } returns "com.example.app"
        }
        every { FileProvider.getUriForFile(any(), any(), any()) } throws IllegalArgumentException("unmapped path")

        assertNull(service(context = ctx).shareIntent())
    }

    @Test
    fun `packs PI unpack diagnostics entry when present`() = runTest {
        val zip = service(piUnpackDiagnostics = { "=== PI Unpack Failure ===\nENOSPC" }).exportZip()

        assertNotNull(zip)
        ZipFile(zip!!).use { archive ->
            val names = archive.entries().toList().map { it.name }
            assertEquals(listOf("device_info.txt", LogCatalog.PI_UNPACK_DIAG_ENTRY), names)
            assertEquals(
                "=== PI Unpack Failure ===\nENOSPC",
                archive.getInputStream(archive.getEntry(LogCatalog.PI_UNPACK_DIAG_ENTRY)).readBytes().decodeToString(),
            )
        }
    }

    @Test
    fun `packs remote runtime logs and avc denied snapshot with secret redaction`() = runTest {
        val extras = LogExportService.RemoteExportExtras(
            runtimeLogs = mapOf("shizuku_launch_debug.log" to "boot pin=secret12 ok"),
            avcDenied = "avc: denied { write } scontext=u:r:shell:s0",
        )
        val zip = service(
            secrets = listOf("secret12"),
            remoteExtras = { extras },
        ).exportZip()

        assertNotNull(zip)
        ZipFile(zip!!).use { archive ->
            val names = archive.entries().toList().map { it.name }
            assertEquals(
                listOf("device_info.txt", "remote/shizuku_launch_debug.log", "remote/avc_denied.log"),
                names,
            )
            assertEquals(
                "boot pin=*** ok",
                archive.getInputStream(archive.getEntry("remote/shizuku_launch_debug.log")).readBytes().decodeToString(),
            )
            assertEquals(
                "avc: denied { write } scontext=u:r:shell:s0",
                archive.getInputStream(archive.getEntry("remote/avc_denied.log")).readBytes().decodeToString(),
            )
        }
    }

    @Test
    fun `a target that fails halfway is deleted`() = runTest {
        File(base, "log/app.log").apply { parentFile!!.mkdirs(); writeText("line") }
        val target = mockk<Uri>()
        val resolver = mockk<ContentResolver> {
            every { openOutputStream(target) } returns object : OutputStream() {
                override fun write(b: Int) = throw IOException("no space left")
            }
        }
        mockkStatic(DocumentsContract::class)
        try {
            every { DocumentsContract.deleteDocument(resolver, target) } returns true

            assertNull(service(context = mockk { every { contentResolver } returns resolver }).exportTo(target, sizeLimited = true))

            verify(exactly = 1) { DocumentsContract.deleteDocument(resolver, target) }
        } finally {
            unmockkStatic(DocumentsContract::class)
        }
    }

    private fun service(
        context: Context = mockk<Context>(),
        secrets: List<String> = emptyList(),
        maxZipBytes: Long = Long.MAX_VALUE,
        piUnpackDiagnostics: () -> String? = { null },
        remoteExtras: suspend () -> LogExportService.RemoteExportExtras = { LogExportService.RemoteExportExtras() },
        fallbackDir: File = cacheExportDir,
        logTailBytes: Long = Long.MAX_VALUE,
    ) = LogExportService(
        context = context,
        baseDir = { base },
        roots = { listOf(File(base, "log"), File(base, "debug")) },
        piLogs = { LogExportCollector.PiLogs(File(base, "pi"), listOf("debug/**/*.log")) },
        debugMode = { false },
        deviceInfo = { "device snapshot" },
        secrets = { secrets },
        maxZipBytes = maxZipBytes,
        logTailBytes = logTailBytes,
        piUnpackDiagnostics = piUnpackDiagnostics,
        remoteExtras = remoteExtras,
        fallbackExportDir = { fallbackDir },
    )

    companion object {
        @JvmStatic
        @BeforeClass
        fun mockObjects() {
            mockkObject(MaaDispatchers)
            mockkStatic(FileProvider::class)
        }

        @JvmStatic
        @AfterClass
        fun unmockObjects() {
            unmockkStatic(FileProvider::class)
            unmockkObject(MaaDispatchers)
        }
    }
}
