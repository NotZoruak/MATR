package com.aliothmoon.maafw.remote.recovery

import android.os.Process
import com.aliothmoon.maafw.BuildConfig
import com.aliothmoon.maafw.remote.internal.ScreenManager
import com.aliothmoon.maafw.third.Ln
import java.io.File

enum class CrashRecoveryOutcome {
    NOTHING_TO_DO,
    LEASE_BUSY,
    STALE_OWNER,
    RECOVERED,
    PARTIAL,
}

object RecoveryCoordinator {
    private const val TAG = "RecoveryCoordinator"

    // 大于 RecoveryRunner 4s 硬期限，确保新实例启动能等完前一个一次性回收器
    internal const val SESSION_LEASE_TIMEOUT_MS = 4_500L
    internal const val CLEANUP_LEASE_TIMEOUT_MS = 2_000L

    private data class ActiveLeaseTarget(
        val journalFile: File,
        val ownerPid: Int,
        val socketName: String,
        val fallbackLock: File,
        val leaseAcquirer: RecoveryLeaseAcquirer,
    )

    private val sessionLock = Any()

    @Volatile
    private var sessionReady = false

    @Volatile
    private var activeTarget: ActiveLeaseTarget? = null

    fun ensureSessionReady(
        userId: Int,
        applicationId: String = BuildConfig.APPLICATION_ID,
        myPid: Int = Process.myPid(),
        currentBootId: String = RecoveryJournalFile.currentBootId(),
        journalFile: File = RecoveryPaths.journalFile(userId, applicationId),
        socketName: String = RecoveryPaths.leaseSocketName(userId, applicationId),
        leaseTimeoutMs: Long = SESSION_LEASE_TIMEOUT_MS,
        leaseAcquirer: RecoveryLeaseAcquirer = DefaultRecoveryLeaseAcquirer,
        actions: RecoveryActions = SystemRecoveryActions,
        legacyScreenRecover: () -> Unit = { ScreenManager.recoverLegacyFlagIfPresent(applicationId) },
    ): Boolean {
        if (sessionReady) return true
        synchronized(sessionLock) {
            if (sessionReady) return true
            val fallbackLock = RecoveryPaths.fallbackLockFileFor(journalFile)
            val lease = leaseAcquirer.acquire(socketName, fallbackLock, leaseTimeoutMs)
            if (lease == null) {
                Ln.w("$TAG: timed out acquiring session lease '$socketName', deferring journal activation")
                return false
            }
            try {
                val existing = RecoveryJournalFile.read(journalFile)
                val isPreviousOwner = existing != null && !existing.isEmpty && (
                    existing.ownerPid != myPid ||
                        (existing.bootId.isNotEmpty() && currentBootId.isNotEmpty() && existing.bootId != currentBootId)
                    )
                val residual = if (isPreviousOwner) {
                    Ln.i(
                        "$TAG: adopting recovery for previous ownerPid=${existing.ownerPid} " +
                            "boot=${existing.bootId} (myPid=$myPid)"
                    )
                    RecoveryExecutor.recover(existing, currentBootId, actions)
                        .takeUnless { it.isEmpty }
                } else {
                    null
                }
                runCatching { legacyScreenRecover() }
                    .onFailure { Ln.w("$TAG: legacy screen flag check failed: ${it.message}") }
                // 租约内激活并落盘，让迟到的旧回收器按 ownerPid 让位
                RecoveryJournalStore.activate(
                    file = journalFile,
                    ownerPid = myPid,
                    bootId = currentBootId,
                    initial = residual,
                )
                writeOwner(journalFile, myPid)
                activeTarget = ActiveLeaseTarget(journalFile, myPid, socketName, fallbackLock, leaseAcquirer)
                sessionReady = true
                return true
            } finally {
                runCatching { lease.close() }
            }
        }
    }

    fun runEmergencyCleanupUnderLease(cleanup: () -> Unit) {
        val target = activeTarget
        if (target == null) {
            cleanup()
            return
        }
        val lease = target.leaseAcquirer.acquire(
            target.socketName,
            target.fallbackLock,
            CLEANUP_LEASE_TIMEOUT_MS,
        )
        if (lease == null) {
            Ln.w("$TAG: cleanup could not acquire lease '${target.socketName}', deactivating journal")
            RecoveryJournalStore.deactivate()
            return
        }
        try {
            val disk = RecoveryJournalFile.read(target.journalFile)
            val mySnapshot = RecoveryJournalStore.snapshot()
            val takenOver = disk != null && disk.ownerPid != 0 && disk.ownerPid != target.ownerPid
            // 日志被外部删掉（清空 /data/local/tmp）而归属还是自己：内存里记着的副作用照样要撤
            val alreadyCleanedExternally = disk == null && mySnapshot != null && !mySnapshot.isEmpty &&
                readOwner(target.journalFile).let { it != null && it != target.ownerPid }
            if (takenOver || alreadyCleanedExternally) {
                Ln.i(
                    "$TAG: journal already taken over or cleaned (myPid=${target.ownerPid}, " +
                        "diskOwner=${disk?.ownerPid}), skipping duplicate cleanup"
                )
                RecoveryJournalStore.deactivate()
                return
            }
            cleanup()
        } finally {
            RecoveryJournalStore.deactivate()
            runCatching { lease.close() }
        }
    }

    @JvmStatic
    fun runCrashRecovery(
        journalFile: File,
        socketName: String,
        deadPid: Int,
        currentBootId: String = RecoveryJournalFile.currentBootId(),
        leaseTimeoutMs: Long = RecoveryLeaseAcquirer.DEFAULT_TIMEOUT_MS,
        leaseAcquirer: RecoveryLeaseAcquirer = DefaultRecoveryLeaseAcquirer,
        actions: RecoveryActions = SystemRecoveryActions,
    ): CrashRecoveryOutcome {
        val fallbackLock = RecoveryPaths.fallbackLockFileFor(journalFile)
        val lease = leaseAcquirer.acquire(socketName, fallbackLock, leaseTimeoutMs)
        if (lease == null) {
            Ln.w("$TAG: lease '$socketName' busy for deadPid=$deadPid, skipping crash recovery")
            return CrashRecoveryOutcome.LEASE_BUSY
        }
        try {
            // 读不到就别再删：更新日志不持租约，这一刻新会话可能正好第一次落盘
            val journal = RecoveryJournalFile.read(journalFile) ?: return CrashRecoveryOutcome.NOTHING_TO_DO
            if (journal.isEmpty) {
                RecoveryJournalFile.delete(journalFile)
                return CrashRecoveryOutcome.NOTHING_TO_DO
            }
            val sameOwnerPid = journal.ownerPid == deadPid
            val sameBoot = journal.bootId.isEmpty() || currentBootId.isEmpty() || journal.bootId == currentBootId
            if (deadPid > 0 && journal.ownerPid != 0 && (!sameOwnerPid || !sameBoot)) {
                Ln.i(
                    "$TAG: skip stale crash recovery (deadPid=$deadPid, " +
                        "active ownerPid=${journal.ownerPid}, sameBoot=$sameBoot)"
                )
                return CrashRecoveryOutcome.STALE_OWNER
            }
            val remaining = RecoveryExecutor.recover(journal, currentBootId, actions)
            return if (remaining.isEmpty) {
                RecoveryJournalFile.delete(journalFile)
                CrashRecoveryOutcome.RECOVERED
            } else {
                RecoveryJournalFile.writeAtomic(journalFile, remaining)
                CrashRecoveryOutcome.PARTIAL
            }
        } finally {
            runCatching { lease.close() }
        }
    }

    private fun writeOwner(journalFile: File, pid: Int) {
        runCatching {
            val file = RecoveryPaths.ownerFileFor(journalFile)
            file.parentFile?.mkdirs()
            file.writeText(pid.toString())
        }.onFailure { Ln.w("$TAG: write journal owner failed: ${it.message}") }
    }

    private fun readOwner(journalFile: File): Int? =
        runCatching { RecoveryPaths.ownerFileFor(journalFile).readText().trim().toIntOrNull() }.getOrNull()

    internal fun resetForTest() {
        synchronized(sessionLock) {
            sessionReady = false
            activeTarget = null
            RecoveryJournalStore.deactivate()
        }
    }
}
