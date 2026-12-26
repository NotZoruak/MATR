package com.aliothmoon.maafw.project

import com.aliothmoon.maafw.MaaDispatchers
import com.aliothmoon.maafw.constant.AppPaths
import com.aliothmoon.maafw.log.LogCatalog
import io.mockk.clearMocks
import io.mockk.every
import io.mockk.mockkObject
import io.mockk.unmockkObject
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.runTest
import org.junit.AfterClass
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.BeforeClass
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File
import java.io.FileNotFoundException
import java.io.IOException
import java.io.InputStream

@OptIn(ExperimentalCoroutinesApi::class)
class PiUnpackDiagnosticsTest {

    @get:Rule
    val temp = TemporaryFolder()

    private val dispatcher = UnconfinedTestDispatcher()

    @Before
    fun setUp() {
        clearMocks(MaaDispatchers, AppPaths)
        every { MaaDispatchers.IO } returns dispatcher
    }

    @Test
    fun `persists failure report to internal dir and survives cold reload`() {
        val internal = temp.newFolder("internal")
        val external = temp.newFolder("external")
        val diag = PiUnpackDiagnostics(internalDir = internal, targetRoot = { external })

        diag.recordFailure("ensureInstalled", IOException("No space left on device"))

        val persisted = File(internal, LogCatalog.PI_UNPACK_DIAG_ENTRY)
        assertTrue(persisted.isFile)
        assertFalse(File(internal, "${LogCatalog.PI_UNPACK_DIAG_ENTRY}.tmp").exists())

        val reloaded = PiUnpackDiagnostics(internalDir = internal, targetRoot = { external }).readReport()
        assertNotNull(reloaded)
        assertTrue(reloaded!!.contains("PI Unpack Failure (ensureInstalled)"))
        assertTrue(reloaded.contains("No space left on device"))
        assertTrue(reloaded.contains("write(int)"))
    }

    @Test
    fun `keeps only latest 3 failure runs and clears on success`() {
        val internal = temp.newFolder("internal")
        val external = temp.newFolder("external")
        val diag = PiUnpackDiagnostics(internalDir = internal, targetRoot = { external })

        repeat(4) { i ->
            diag.recordFailure("attempt-$i", IOException("err-$i"))
        }

        val report = diag.readReport()!!
        assertFalse(report.contains("attempt-0"))
        assertTrue(report.contains("attempt-1"))
        assertTrue(report.contains("attempt-2"))
        assertTrue(report.contains("attempt-3"))

        diag.clear()
        assertNull(diag.readReport())
        assertFalse(File(internal, LogCatalog.PI_UNPACK_DIAG_ENTRY).exists())
    }

    @Test
    fun `describeError formats full cause chain`() {
        val root = IOException("disk full")
        val wrapped = IllegalStateException("unpack failed", root)

        val text = PiUnpackDiagnostics.describeError(wrapped)
        assertEquals(
            "java.lang.IllegalStateException: unpack failed -> caused by: java.io.IOException: disk full",
            text,
        )
    }

    @Test
    fun `coordinator records non-archive failure, skips archive failure, and clears on recovery`() = runTest(dispatcher) {
        val internal = temp.newFolder("internal")
        val external = temp.newFolder("external")
        every { AppPaths.ROOT } returns external
        val diag = PiUnpackDiagnostics(internalDir = internal, targetRoot = { external })

        // 1. 归档损坏属于包本身问题，不写存储诊断
        val (intact, damaged) = zeroFilledArchive(mapOf("resource/bulky.txt" to bulkyText(), "interface.json" to "{}"))
        val archiveCoordinator = PiInstallCoordinator(
            PiInstaller(ZipPiPackage(damaged, archiveCrc = crc32Of(intact)), versionCode = 1),
            diagnostics = diag,
        )
        assertFalse(archiveCoordinator.ensureInstalled())
        assertNull(diag.readReport())

        // 2. 非归档 IO 失败落内部诊断
        val brokenPkg = object : PiPackage {
            override fun manifest(): List<String> = listOf("interface.json")
            override fun open(path: String): InputStream = throw FileNotFoundException("EACCES: $path")
        }
        val ioCoordinator = PiInstallCoordinator(
            PiInstaller(brokenPkg, versionCode = 1),
            diagnostics = diag,
        )
        assertFalse(ioCoordinator.ensureInstalled())
        val report = diag.readReport()
        assertNotNull(report)
        assertTrue(report!!.contains("EACCES"))

        // 3. 随后重解成功时清除内部诊断
        val okPkg = MapPiPackage(mapOf("interface.json" to """{"interface_version":2}"""))
        val recoveryCoordinator = PiInstallCoordinator(
            PiInstaller(okPkg, versionCode = 1),
            diagnostics = diag,
        )
        assertTrue(recoveryCoordinator.reinstall())
        assertNull(diag.readReport())
    }

    companion object {
        @JvmStatic
        @BeforeClass
        fun mockObjects() = mockkObject(MaaDispatchers, AppPaths)

        @JvmStatic
        @AfterClass
        fun unmockObjects() = unmockkObject(MaaDispatchers, AppPaths)
    }
}
