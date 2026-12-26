package com.aliothmoon.maafw.remote.recovery

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File

class RecoveryJournalTest {

    @get:Rule
    val temp = TemporaryFolder()

    @Test
    fun `writeAtomic round-trips dirty journal and deletes file when empty`() {
        val file = File(temp.root, "nested/journal.json")
        val dirty = RecoveryJournal(
            ownerPid = 1234,
            bootId = "boot-a",
            displaySizeForced = true,
            panelOff = true,
            xmsfCut = true,
        )

        assertTrue(RecoveryJournalFile.writeAtomic(file, dirty))
        assertTrue(file.isFile)
        assertEquals(dirty, RecoveryJournalFile.read(file))

        assertTrue(RecoveryJournalFile.writeAtomic(file, RecoveryJournal(ownerPid = 1234, bootId = "boot-a")))
        assertFalse(file.exists())
        assertNull(RecoveryJournalFile.read(file))
    }

    @Test
    fun `read returns null for corrupted json without throwing`() {
        val file = File(temp.root, "journal.json").apply { writeText("{corrupted") }
        assertNull(RecoveryJournalFile.read(file))
    }

    @Test
    fun `session persists state transitions and rolls back in-memory state when writer fails`() {
        val file = File(temp.root, "journal.json")
        var allowWrite = true
        val session = RecoveryJournalSession(
            file = file,
            ownerPid = 42,
            bootId = "b1",
            writer = { target, journal ->
                if (!allowWrite) false else RecoveryJournalFile.writeAtomic(target, journal)
            },
        )

        assertFalse(file.exists())
        assertTrue(session.setDisplaySizeForced(true))
        assertTrue(file.isFile)
        assertEquals(true, RecoveryJournalFile.read(file)?.displaySizeForced)

        allowWrite = false
        assertFalse(session.setPanelOff(true))
        assertFalse(session.snapshot().panelOff)

        allowWrite = true
        assertTrue(session.setDisplaySizeForced(false))
        assertFalse(file.exists())
    }

    @Test
    fun `RecoveryPaths isolates dev and profile packages and secondary users`() {
        assertEquals("maafw_recovery", RecoveryPaths.recoveryDir("com.aliothmoon.maafw").name)
        assertEquals("maafw_recovery_dev", RecoveryPaths.recoveryDir("com.aliothmoon.maafw.dev").name)
        assertEquals("maafw_recovery_m9a_dev", RecoveryPaths.recoveryDir("com.aliothmoon.maafw.m9a.dev").name)
        assertEquals("journal.json", RecoveryPaths.journalFile(0, "com.aliothmoon.maafw").name)
        assertEquals("journal_u10.json", RecoveryPaths.journalFile(10, "com.aliothmoon.maafw").name)
        assertEquals("maafw.recovery.com.aliothmoon.maafw.dev", RecoveryPaths.leaseSocketName(0, "com.aliothmoon.maafw.dev"))
        assertEquals("maafw.recovery.com.aliothmoon.maafw.u999", RecoveryPaths.leaseSocketName(999, "com.aliothmoon.maafw"))
    }

    @Test
    fun `currentBootId trims file contents and returns empty if missing`() {
        val bootFile = File(temp.root, "boot_id").apply { writeText("  uuid-123  \n") }
        assertEquals("uuid-123", RecoveryJournalFile.currentBootId(bootFile))
        assertEquals("", RecoveryJournalFile.currentBootId(File(temp.root, "missing")))
        assertNotNull(RecoveryPaths.fallbackLockFileFor(File(temp.root, "journal.json")))
    }

    @Test
    fun `touchDisableModeRestoreValue persists deletes and stays backward compatible`() {
        val file = File(temp.root, "recovery/journal.json")
        val session = RecoveryJournalSession(file, ownerPid = 55, bootId = "boot-a")

        assertTrue(session.setTouchDisableModeRestoreValue("1"))
        assertTrue(file.exists())
        val saved = RecoveryJournalFile.read(file)
        assertNotNull(saved)
        assertEquals("1", saved!!.touchDisableModeRestoreValue)

        assertTrue(session.setTouchDisableModeRestoreValue(null))
        assertFalse(file.exists())

        val legacyFile = File(temp.root, "recovery/legacy.json").apply {
            parentFile?.mkdirs()
            writeText("""{"version":1,"ownerPid":12,"bootId":"b1","displaySizeForced":true}""")
        }
        val legacy = RecoveryJournalFile.read(legacyFile)
        assertNotNull(legacy)
        assertTrue(legacy!!.displaySizeForced)
        assertNull(legacy.touchDisableModeRestoreValue)
    }
}
