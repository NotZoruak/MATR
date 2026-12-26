package com.aliothmoon.maafw.remote.recovery

import com.aliothmoon.maafw.third.Ln
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import java.io.File
import java.io.FileOutputStream
import java.nio.charset.StandardCharsets
import java.nio.file.AtomicMoveNotSupportedException
import java.nio.file.Files
import java.nio.file.StandardCopyOption
import java.util.concurrent.atomic.AtomicLong

/**
 * 特权进程副作用恢复日志（覆盖强制分辨率、硬件熄屏、xmsf 断网与 MagicOS/EMUI 防误触四项副作用）
 *
 * 原子落盘并携带 (ownerPid, bootId) 围栏，供 launcher 在子进程异常退出时拉起一次性回收器
 */
@Serializable
data class RecoveryJournal(
    val version: Int = CURRENT_VERSION,
    val ownerPid: Int = 0,
    val bootId: String = "",
    val displaySizeForced: Boolean = false,
    val panelOff: Boolean = false,
    val xmsfCut: Boolean = false,
    val touchDisableModeRestoreValue: String? = null,
) {
    val isEmpty: Boolean
        get() = !displaySizeForced && !panelOff && !xmsfCut && touchDisableModeRestoreValue == null

    companion object {
        const val CURRENT_VERSION = 1
    }
}

object RecoveryJournalFile {
    private const val TAG = "RecoveryJournal"
    private val tmpSeq = AtomicLong(0L)

    private val json = Json {
        ignoreUnknownKeys = true
        encodeDefaults = true
        prettyPrint = false
    }

    fun read(file: File): RecoveryJournal? {
        if (!file.exists()) return null
        return runCatching {
            val text = file.readText(StandardCharsets.UTF_8)
            json.decodeFromString(RecoveryJournal.serializer(), text)
        }.onFailure {
            Ln.w("$TAG: failed to read ${file.absolutePath}: ${it.message}")
        }.getOrNull()
    }

    fun writeAtomic(file: File, journal: RecoveryJournal): Boolean {
        if (journal.isEmpty) {
            return delete(file)
        }
        val parent = file.parentFile
        if (parent != null && !parent.exists() && !parent.mkdirs() && !parent.exists()) {
            Ln.w("$TAG: mkdirs failed for ${parent.absolutePath}")
            return false
        }
        val tmp = File(parent, "${file.name}.tmp.${tmpSeq.incrementAndGet()}")
        return try {
            val bytes = json.encodeToString(RecoveryJournal.serializer(), journal)
                .toByteArray(StandardCharsets.UTF_8)
            FileOutputStream(tmp).use { out ->
                out.write(bytes)
                out.flush()
                runCatching { out.fd.sync() }
            }
            moveAtomically(tmp, file)
            true
        } catch (e: Throwable) {
            Ln.w("$TAG: writeAtomic failed for ${file.absolutePath}: ${e.message}")
            runCatching { tmp.delete() }
            false
        }
    }

    fun delete(file: File): Boolean = runCatching {
        Files.deleteIfExists(file.toPath())
        true
    }.onFailure {
        Ln.w("$TAG: delete failed for ${file.absolutePath}: ${it.message}")
    }.getOrDefault(false)

    fun currentBootId(bootIdFile: File = File("/proc/sys/kernel/random/boot_id")): String =
        runCatching {
            if (bootIdFile.isFile) bootIdFile.readText(StandardCharsets.UTF_8).trim() else ""
        }.getOrDefault("")

    private fun moveAtomically(src: File, dst: File) {
        try {
            Files.move(
                src.toPath(),
                dst.toPath(),
                StandardCopyOption.REPLACE_EXISTING,
                StandardCopyOption.ATOMIC_MOVE,
            )
        } catch (_: AtomicMoveNotSupportedException) {
            Files.move(src.toPath(), dst.toPath(), StandardCopyOption.REPLACE_EXISTING)
        }
    }
}

class RecoveryJournalSession(
    private val file: File,
    private val ownerPid: Int,
    private val bootId: String,
    initial: RecoveryJournal? = null,
    private val writer: (File, RecoveryJournal) -> Boolean = RecoveryJournalFile::writeAtomic,
) {
    private var state: RecoveryJournal = adoptInitial(initial)

    init {
        if (!state.isEmpty) {
            writer(file, state)
        } else {
            RecoveryJournalFile.delete(file)
        }
    }

    @Synchronized
    fun snapshot(): RecoveryJournal = state

    @Synchronized
    fun setDisplaySizeForced(forced: Boolean): Boolean =
        update { if (displaySizeForced == forced) this else copy(displaySizeForced = forced) }

    @Synchronized
    fun setPanelOff(off: Boolean): Boolean =
        update { if (panelOff == off) this else copy(panelOff = off) }

    @Synchronized
    fun setXmsfCut(cut: Boolean): Boolean =
        update { if (xmsfCut == cut) this else copy(xmsfCut = cut) }

    @Synchronized
    fun setTouchDisableModeRestoreValue(value: String?): Boolean =
        update { if (touchDisableModeRestoreValue == value) this else copy(touchDisableModeRestoreValue = value) }

    private fun update(transform: RecoveryJournal.() -> RecoveryJournal): Boolean {
        val next = state.transform()
        if (next == state) return true
        if (!writer(file, next)) return false
        state = next
        return true
    }

    private fun adoptInitial(initial: RecoveryJournal?): RecoveryJournal {
        if (initial == null || initial.isEmpty) {
            return RecoveryJournal(ownerPid = ownerPid, bootId = bootId)
        }
        return initial.copy(
            version = RecoveryJournal.CURRENT_VERSION,
            ownerPid = ownerPid,
            bootId = bootId,
        )
    }
}

/** 未激活时为 no-op，隔离 RecoveryRunner 与单测直接调用 */
object RecoveryJournalStore {
    @Volatile
    private var session: RecoveryJournalSession? = null

    fun activate(
        file: File,
        ownerPid: Int,
        bootId: String,
        initial: RecoveryJournal? = null,
        writer: (File, RecoveryJournal) -> Boolean = RecoveryJournalFile::writeAtomic,
    ): RecoveryJournalSession {
        val created = RecoveryJournalSession(file, ownerPid, bootId, initial, writer)
        session = created
        return created
    }

    fun deactivate() {
        session = null
    }

    fun isActive(): Boolean = session != null

    fun snapshot(): RecoveryJournal? = session?.snapshot()

    fun setDisplaySizeForced(forced: Boolean): Boolean =
        session?.setDisplaySizeForced(forced) ?: true

    fun setPanelOff(off: Boolean): Boolean =
        session?.setPanelOff(off) ?: true

    fun setXmsfCut(cut: Boolean): Boolean =
        session?.setXmsfCut(cut) ?: true

    fun setTouchDisableModeRestoreValue(value: String?): Boolean =
        session?.setTouchDisableModeRestoreValue(value) ?: true
}
