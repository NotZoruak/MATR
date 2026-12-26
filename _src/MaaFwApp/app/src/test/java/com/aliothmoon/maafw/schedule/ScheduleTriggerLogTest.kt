package com.aliothmoon.maafw.schedule

import com.aliothmoon.maafw.MaaDispatchers
import com.aliothmoon.maafw.constant.AppPaths
import com.aliothmoon.maafw.log.LogCatalog
import io.mockk.clearMocks
import io.mockk.every
import io.mockk.mockkObject
import io.mockk.unmockkObject
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.runTest
import org.junit.AfterClass
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Before
import org.junit.BeforeClass
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File

class ScheduleTriggerLogTest {

    @get:Rule
    val temp = TemporaryFolder()

    private val log = ScheduleTriggerLog()

    @Before
    fun setUp() {
        clearMocks(AppPaths, MaaDispatchers)
        every { AppPaths.LOG_DIR } returns temp.newFolder("log")
        every { MaaDispatchers.IO } returns Dispatchers.Unconfined
    }

    private fun entry(scheduledAt: Long) = TriggerLogEntry(
        strategyId = "s1",
        strategyName = "rule",
        scheduledAt = scheduledAt,
        actualAt = scheduledAt + 1,
        result = TriggerResult.FAILED_START,
        failureReason = TriggerFailureReason.EXPIRED,
        detail = "detail",
    )

    @Test
    fun `删一条只去掉那一条，其余照原样读得回来`() = runTest {
        val entries = listOf(entry(1L), entry(2L), entry(3L))
        entries.forEach { log.append(it) }

        log.delete(entries[1].stableId)

        assertEquals(listOf(entries[2], entries[0]), log.readAll())
    }

    @Test
    fun `删到一条不剩时整份文件撤掉`() = runTest {
        val only = entry(1L)
        log.append(only)

        log.delete(only.stableId)

        assertEquals(emptyList<TriggerLogEntry>(), log.readAll())
    }

    @Test
    fun `并发追加与原子删除不丢记录也不留临时文件`() = runTest {
        val dir = temp.newFolder("concurrent-log")
        every { AppPaths.LOG_DIR } returns dir
        every { MaaDispatchers.IO } returns Dispatchers.IO

        coroutineScope {
            repeat(20) { i ->
                launch { log.append(entry(100L + i)) }
            }
        }

        val all = log.readAll()
        assertEquals(20, all.size)
        log.delete(all.first().stableId)
        assertEquals(19, log.readAll().size)
        assertFalse(File(dir, "${LogCatalog.SCHEDULE_TRIGGER_LOG}.tmp").exists())
    }

    companion object {
        @JvmStatic
        @BeforeClass
        fun mockObjects() = mockkObject(AppPaths, MaaDispatchers)

        @JvmStatic
        @AfterClass
        fun unmockObjects() = unmockkObject(AppPaths, MaaDispatchers)
    }
}
