package com.aliothmoon.maafw.remote.internal

import com.aliothmoon.maafw.remote.recovery.RecoveryJournalFile
import com.aliothmoon.maafw.remote.recovery.RecoveryJournalStore
import org.junit.After
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File

class ScreenManagerTest {

    @get:Rule
    val temp = TemporaryFolder()

    private var savedOps: ScreenManager.DisplaySizeOps? = null

    @Before
    fun setUp() {
        savedOps = ScreenManager.ops
        RecoveryJournalStore.deactivate()
    }

    @After
    fun tearDown() {
        savedOps?.let { ScreenManager.ops = it }
        RecoveryJournalStore.deactivate()
    }

    @Test
    fun `setForcedDisplaySize records journal and rolls back on initial failure`() {
        val file = File(temp.root, "journal.json")
        RecoveryJournalStore.activate(file, ownerPid = 10, bootId = "b1")
        var setResult = false
        var clearResult = true
        ScreenManager.ops = object : ScreenManager.DisplaySizeOps {
            override fun setForcedDisplaySize(width: Int, height: Int): Boolean = setResult
            override fun clearForcedDisplaySize(): Boolean = clearResult
        }

        // 首次失败应回滚标记
        assertFalse(ScreenManager.setForcedDisplaySize(720, 1280))
        assertFalse(file.exists())

        // 成功后写入标记
        setResult = true
        assertTrue(ScreenManager.setForcedDisplaySize(720, 1280))
        assertTrue(RecoveryJournalFile.read(file)?.displaySizeForced == true)

        // 二次失败不得冲掉已生效标记
        setResult = false
        assertFalse(ScreenManager.setForcedDisplaySize(1080, 1920))
        assertTrue(RecoveryJournalFile.read(file)?.displaySizeForced == true)

        // 清理失败保留标记，清理成功移除标记
        clearResult = false
        assertFalse(ScreenManager.clearForcedDisplaySize())
        assertTrue(RecoveryJournalFile.read(file)?.displaySizeForced == true)

        clearResult = true
        assertTrue(ScreenManager.clearForcedDisplaySize())
        assertFalse(file.exists())
    }
}
