package com.aliothmoon.maafw.remote.recovery

import java.util.concurrent.CountDownLatch
import java.util.concurrent.Semaphore
import java.util.concurrent.TimeUnit
import kotlin.concurrent.thread
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File

class RecoveryCoordinatorTest {

    @get:Rule
    val temp = TemporaryFolder()

    private val immediateLease = RecoveryLeaseAcquirer { _, _, _ -> RecoveryLease {} }
    private val busyLease = RecoveryLeaseAcquirer { _, _, _ -> null }

    private class RecordingActions(
        var displayOk: Boolean = true,
        var panelOk: Boolean = true,
        var xmsfOk: Boolean = true,
    ) : RecoveryActions {
        val calls = mutableListOf<String>()

        override fun clearForcedDisplaySize(): Boolean {
            calls += "display"
            return displayOk
        }

        override fun restorePanelIfAwake(): Boolean {
            calls += "panel"
            return panelOk
        }

        override fun restoreXmsf(): Boolean {
            calls += "xmsf"
            return xmsfOk
        }

        override fun restoreTouchDisableMode(value: String): Boolean {
            calls += "touch_disable_mode:$value"
            return true
        }
    }

    @Before
    fun setUp() = RecoveryCoordinator.resetForTest()

    @After
    fun tearDown() = RecoveryCoordinator.resetForTest()

    @Test
    fun `crash recovery skips when ownerPid belongs to a newer service`() {
        val file = File(temp.root, "journal.json")
        RecoveryJournalFile.writeAtomic(
            file,
            RecoveryJournal(ownerPid = 200, bootId = "b1", displaySizeForced = true),
        )
        val actions = RecordingActions()

        val outcome = RecoveryCoordinator.runCrashRecovery(
            journalFile = file,
            socketName = "sock",
            deadPid = 100,
            currentBootId = "b1",
            leaseAcquirer = immediateLease,
            actions = actions,
        )

        assertEquals(CrashRecoveryOutcome.STALE_OWNER, outcome)
        assertTrue(actions.calls.isEmpty())
        assertTrue(file.isFile)
    }

    @Test
    fun `crash recovery recovers matching deadPid and removes journal`() {
        val file = File(temp.root, "journal.json")
        RecoveryJournalFile.writeAtomic(
            file,
            RecoveryJournal(ownerPid = 100, bootId = "b1", displaySizeForced = true, xmsfCut = true),
        )
        val actions = RecordingActions()

        val outcome = RecoveryCoordinator.runCrashRecovery(
            journalFile = file,
            socketName = "sock",
            deadPid = 100,
            currentBootId = "b1",
            leaseAcquirer = immediateLease,
            actions = actions,
        )

        assertEquals(CrashRecoveryOutcome.RECOVERED, outcome)
        assertEquals(listOf("display", "xmsf"), actions.calls)
        assertFalse(file.exists())
    }

    @Test
    fun `crash recovery reports LEASE_BUSY when lease is contended`() {
        val file = File(temp.root, "journal.json")
        RecoveryJournalFile.writeAtomic(
            file,
            RecoveryJournal(ownerPid = 100, bootId = "b1", displaySizeForced = true),
        )

        val outcome = RecoveryCoordinator.runCrashRecovery(
            journalFile = file,
            socketName = "sock",
            deadPid = 100,
            currentBootId = "b1",
            leaseAcquirer = busyLease,
            actions = RecordingActions(),
        )

        assertEquals(CrashRecoveryOutcome.LEASE_BUSY, outcome)
        assertTrue(file.isFile)
    }

    @Test
    fun `ensureSessionReady adopts previous owner dirty journal and runs legacy check`() {
        val file = File(temp.root, "journal.json")
        RecoveryJournalFile.writeAtomic(
            file,
            RecoveryJournal(ownerPid = 100, bootId = "b1", displaySizeForced = true, panelOff = true),
        )
        val actions = RecordingActions(displayOk = true, panelOk = false)
        var legacyChecked = false

        val ok = RecoveryCoordinator.ensureSessionReady(
            userId = 0,
            myPid = 200,
            currentBootId = "b1",
            journalFile = file,
            socketName = "sock",
            leaseAcquirer = immediateLease,
            actions = actions,
            legacyScreenRecover = { legacyChecked = true },
        )

        assertTrue(ok)
        assertTrue(legacyChecked)
        assertEquals(listOf("display", "panel"), actions.calls)
        val adopted = RecoveryJournalFile.read(file)!!
        assertEquals(200, adopted.ownerPid)
        assertFalse(adopted.displaySizeForced)
        assertTrue(adopted.panelOff)
    }

    @Test
    fun `runEmergencyCleanupUnderLease skips duplicate cleanup if newer pid took over`() {
        val file = File(temp.root, "journal.json")
        RecoveryCoordinator.ensureSessionReady(
            userId = 0,
            myPid = 100,
            currentBootId = "b1",
            journalFile = file,
            socketName = "sock",
            leaseAcquirer = immediateLease,
            actions = RecordingActions(),
            legacyScreenRecover = {},
        )
        RecoveryJournalStore.setDisplaySizeForced(true)
        // 模拟新实例已接管磁盘日志
        RecoveryJournalFile.writeAtomic(
            file,
            RecoveryJournal(ownerPid = 200, bootId = "b1", displaySizeForced = true),
        )

        var cleaned = false
        RecoveryCoordinator.runEmergencyCleanupUnderLease { cleaned = true }

        assertFalse(cleaned)
        assertFalse(RecoveryJournalStore.isActive())
    }

    private fun ready(
        file: File,
        pid: Int,
        actions: RecoveryActions = RecordingActions(),
        lease: RecoveryLeaseAcquirer = immediateLease,
        bootId: String = "b1",
    ): Boolean = RecoveryCoordinator.ensureSessionReady(
        userId = 0,
        myPid = pid,
        currentBootId = bootId,
        journalFile = file,
        socketName = "sock",
        leaseAcquirer = lease,
        actions = actions,
        legacyScreenRecover = {},
    )

    @Test
    fun `lease serializes crash recovery and new session startup`() {
        val file = File(temp.root, "journal.json")
        RecoveryJournalFile.writeAtomic(file, RecoveryJournal(ownerPid = 100, bootId = "b1", displaySizeForced = true))
        val lock = Semaphore(1)
        val lease = RecoveryLeaseAcquirer { _, _, _ ->
            lock.acquire()
            RecoveryLease { lock.release() }
        }
        val entered = CountDownLatch(1)
        val finish = CountDownLatch(1)
        val slowActions = object : RecoveryActions by RecordingActions() {
            override fun clearForcedDisplaySize(): Boolean {
                entered.countDown()
                return finish.await(5, TimeUnit.SECONDS)
            }
        }
        val crash = thread {
            RecoveryCoordinator.runCrashRecovery(
                journalFile = file,
                socketName = "sock",
                deadPid = 100,
                currentBootId = "b1",
                leaseAcquirer = lease,
                actions = slowActions,
            )
        }
        assertTrue(entered.await(5, TimeUnit.SECONDS))

        val sessionActions = RecordingActions()
        val sessionDone = CountDownLatch(1)
        val session = thread {
            ready(file, pid = 200, actions = sessionActions, lease = lease)
            sessionDone.countDown()
        }
        assertFalse(sessionDone.await(100, TimeUnit.MILLISECONDS))

        finish.countDown()
        crash.join(5_000)
        session.join(5_000)
        assertEquals(0L, sessionDone.count)
        assertTrue(sessionActions.calls.isEmpty())
    }

    @Test
    fun `lease timeout defers session without overwriting journal and retry succeeds`() {
        val file = File(temp.root, "journal.json")
        RecoveryJournalFile.writeAtomic(file, RecoveryJournal(ownerPid = 100, bootId = "b1", displaySizeForced = true))

        val first = RecordingActions()
        assertFalse(ready(file, pid = 200, actions = first, lease = busyLease))
        assertFalse(RecoveryJournalStore.isActive())
        assertTrue(first.calls.isEmpty())
        assertEquals(100, RecoveryJournalFile.read(file)?.ownerPid)

        val retry = RecordingActions()
        assertTrue(ready(file, pid = 200, actions = retry))
        assertTrue(RecoveryJournalStore.isActive())
        assertEquals(listOf("display"), retry.calls)
        assertFalse(file.exists())
    }

    @Test
    fun `same pid across reboot is still a previous owner`() {
        val file = File(temp.root, "journal.json")
        RecoveryJournalFile.writeAtomic(file, RecoveryJournal(ownerPid = 200, bootId = "old", displaySizeForced = true))
        val actions = RecordingActions()

        assertTrue(ready(file, pid = 200, actions = actions, bootId = "new"))

        assertEquals(listOf("display"), actions.calls)
        assertFalse(file.exists())
    }

    @Test
    fun `cleanup deactivates journal and skips when lease is busy`() {
        val file = File(temp.root, "journal.json")
        var available = true
        ready(file, pid = 100, lease = { _, _, _ -> if (available) RecoveryLease {} else null })
        RecoveryJournalStore.setDisplaySizeForced(true)

        available = false
        var cleaned = false
        RecoveryCoordinator.runEmergencyCleanupUnderLease { cleaned = true }

        assertFalse(cleaned)
        assertFalse(RecoveryJournalStore.isActive())
        assertTrue(file.isFile)
    }

    @Test
    fun `cleanup skips when a newer session already cleaned and removed the journal`() {
        val file = File(temp.root, "journal.json")
        ready(file, pid = 100)
        RecoveryJournalStore.setPanelOff(true)

        // 新会话领养后把副作用撤干净，日志随之删掉，只留下归属
        RecoveryJournalFile.delete(file)
        RecoveryPaths.ownerFileFor(file).writeText("200")

        var cleaned = false
        RecoveryCoordinator.runEmergencyCleanupUnderLease { cleaned = true }

        assertFalse(cleaned)
        assertFalse(RecoveryJournalStore.isActive())
    }

    @Test
    fun `cleanup still runs when the journal directory was wiped from outside`() {
        val file = File(temp.newFolder("recovery"), "journal.json")
        ready(file, pid = 100)
        RecoveryJournalStore.setDisplaySizeForced(true)

        file.parentFile!!.deleteRecursively()

        var cleaned = false
        RecoveryCoordinator.runEmergencyCleanupUnderLease { cleaned = true }

        assertTrue(cleaned)
    }

    @Test
    fun `a new session records itself as owner even when the journal is empty`() {
        val file = File(temp.root, "journal.json")
        RecoveryJournalFile.writeAtomic(file, RecoveryJournal(ownerPid = 100, bootId = "b1", displaySizeForced = true))

        ready(file, pid = 200)

        assertFalse(file.exists())
        assertEquals("200", RecoveryPaths.ownerFileFor(file).readText())
    }

    @Test
    fun `crash recovery finding no journal leaves the path alone`() {
        val file = File(temp.root, "journal.json")
        // 拿到租约之后、读日志之前还没有文件；读完那一刻新会话才第一次落盘
        val outcome = RecoveryCoordinator.runCrashRecovery(
            journalFile = file,
            socketName = "sock",
            deadPid = 100,
            currentBootId = "b1",
            leaseAcquirer = { _, _, _ ->
                RecoveryLease {
                    RecoveryJournalFile.writeAtomic(file, RecoveryJournal(ownerPid = 200, bootId = "b1", panelOff = true))
                }
            },
            actions = RecordingActions(),
        )

        assertEquals(CrashRecoveryOutcome.NOTHING_TO_DO, outcome)
        assertEquals(200, RecoveryJournalFile.read(file)?.ownerPid)
    }
}
