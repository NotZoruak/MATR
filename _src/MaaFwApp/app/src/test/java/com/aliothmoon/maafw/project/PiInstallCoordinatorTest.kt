package com.aliothmoon.maafw.project

import com.aliothmoon.maafw.MaaDispatchers
import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.constant.AppPaths
import com.aliothmoon.maafw.i18n.UiText
import io.mockk.clearMocks
import io.mockk.every
import io.mockk.mockkObject
import io.mockk.unmockkObject
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.runTest
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean
import org.junit.AfterClass
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.BeforeClass
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File
import java.io.FileNotFoundException
import java.io.InputStream

/**
 * 只断言终态与「这一轮到底解没解」
 *
 * 中间的 [PiInstallState.Unpacking] 不断言：进度由解包线程池回报，StateFlow 会把连着来的
 * 几条合并掉，断言它必然出现过就是在赌调度。逐条目回报本身由 `PiInstallerTest` 覆盖
 */
@OptIn(ExperimentalCoroutinesApi::class)
class PiInstallCoordinatorTest {

    @get:Rule
    val temp = TemporaryFolder()

    private val dispatcher = UnconfinedTestDispatcher()

    @Before
    fun mockGlobals() {
        clearMocks(MaaDispatchers, AppPaths)
        every { MaaDispatchers.IO } returns dispatcher
    }

    private val files = mapOf(
        "interface.json" to """{"interface_version":2}""",
        "tasks/a.json" to "{}",
    )

    private fun coordinatorFor(pkg: PiPackage, base: File, versionCode: Int = 11): PiInstallCoordinator {
        every { AppPaths.ROOT } returns base
        return PiInstallCoordinator(PiInstaller(pkg, versionCode))
    }

    @Test
    fun `初始态是未检查`() = runTest(dispatcher) {
        val coordinator = coordinatorFor(MapPiPackage(files), temp.newFolder("external"))

        assertEquals(PiInstallState.NotChecked, coordinator.state.value)
    }

    @Test
    fun `首次解包完成后就绪`() = runTest(dispatcher) {
        val pkg = MapPiPackage(files)
        val coordinator = coordinatorFor(pkg, temp.newFolder("external"))

        assertTrue(coordinator.ensureInstalled())

        assertEquals(PiInstallState.Ready, coordinator.state.value)
        assertEquals(files.size, pkg.openCount)
    }

    @Test
    fun `已就绪时不再解包`() = runTest(dispatcher) {
        val pkg = MapPiPackage(files)
        val coordinator = coordinatorFor(pkg, temp.newFolder("external"))
        coordinator.ensureInstalled()

        assertTrue(coordinator.ensureInstalled())

        assertEquals(files.size, pkg.openCount)
    }

    @Test
    fun `reinstall 无条件重解`() = runTest(dispatcher) {
        val pkg = MapPiPackage(files)
        val coordinator = coordinatorFor(pkg, temp.newFolder("external"))
        coordinator.ensureInstalled()

        assertTrue(coordinator.reinstall())

        assertEquals(files.size * 2, pkg.openCount)
        assertEquals(PiInstallState.Ready, coordinator.state.value)
    }

    /** 失败不抛给调用方：返回 false，调用方据此跳过 reload */
    @Test
    fun `解包失败落到 Failed`() = runTest(dispatcher) {
        val coordinator = coordinatorFor(BrokenPiPackage, temp.newFolder("external"))

        assertFalse(coordinator.ensureInstalled())

        assertTrue(coordinator.state.value is PiInstallState.Failed)
        assertEquals(R.string.pi_install_failed_message, failedMessageRes(coordinator))
    }

    /** 包坏了重试没用，弹窗得让人重新下载，而不是去查存储空间 */
    @Test
    fun `安装包损坏时提示重新下载`() = runTest(dispatcher) {
        val (intact, damaged) = zeroFilledArchive(mapOf("resource/bulky.txt" to bulkyText(), "interface.json" to "{}"))
        val pkg = ZipPiPackage(damaged, archiveCrc = crc32Of(intact))
        val coordinator = coordinatorFor(pkg, temp.newFolder("external"))

        assertFalse(coordinator.ensureInstalled())

        assertEquals(R.string.pi_install_failed_corrupt, failedMessageRes(coordinator))
    }

    private fun failedMessageRes(coordinator: PiInstallCoordinator): Int {
        val failed = coordinator.state.value as PiInstallState.Failed
        return (failed.message as UiText.Resource).resId
    }

    /** 弹窗上的「重试」走的就是这条；Failed 不是终点 */
    @Test
    fun `Failed 之后仍能重试到就绪`() = runTest(dispatcher) {
        val base = temp.newFolder("external")
        coordinatorFor(BrokenPiPackage, base).ensureInstalled()

        val coordinator = coordinatorFor(MapPiPackage(files), base)
        assertTrue(coordinator.reinstall())

        assertEquals(PiInstallState.Ready, coordinator.state.value)
    }

    /** 调用方取消时不能把 Checking / Unpacking 留给 UI 弹窗或后来的等待者 */
    @Test
    fun `解包期间被取消会重置回 NotChecked 且后续可继续安装`() = runTest(dispatcher) {
        every { MaaDispatchers.IO } returns Dispatchers.IO
        val base = temp.newFolder("external")
        val entered = CountDownLatch(1)
        val release = CountDownLatch(1)
        val shouldBlock = AtomicBoolean(true)
        val blockingPkg = object : PiPackage {
            override fun manifest(): List<String> = listOf("interface.json", "tasks/a.json")
            override fun open(path: String): InputStream {
                if (shouldBlock.get() && path == "tasks/a.json") {
                    entered.countDown()
                    release.await(5, TimeUnit.SECONDS)
                }
                return files.getValue(path).byteInputStream()
            }
        }
        val coordinator = coordinatorFor(blockingPkg, base)

        val job = launch { coordinator.ensureInstalled() }
        assertTrue(entered.await(5, TimeUnit.SECONDS))
        job.cancel()
        release.countDown()
        job.cancelAndJoin()

        assertEquals(PiInstallState.NotChecked, coordinator.state.value)
        // 重置后同一实例再跑一次能正常完成就绪
        shouldBlock.set(false)
        assertTrue(coordinator.ensureInstalled())
        assertEquals(PiInstallState.Ready, coordinator.state.value)
    }

    @Test
    fun `检查阶段抛 CancellationException 也会重置回 NotChecked`() = runTest(dispatcher) {
        val cancellingPkg = object : PiPackage {
            override fun manifest(): List<String> = throw CancellationException("cancelled")
            override fun open(path: String): InputStream = throw AssertionError("unreachable")
        }
        val coordinator = coordinatorFor(cancellingPkg, temp.newFolder("external"))

        val thrown = runCatching { coordinator.ensureInstalled() }.exceptionOrNull()
        assertTrue(thrown is CancellationException)
        assertEquals(PiInstallState.NotChecked, coordinator.state.value)
    }

    private object BrokenPiPackage : PiPackage {
        override fun manifest(): List<String> = listOf("interface.json")

        override fun open(path: String): InputStream = throw FileNotFoundException(path)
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
