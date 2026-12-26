package com.aliothmoon.maafw.schedule

import com.aliothmoon.maafw.MaaDispatchers
import com.aliothmoon.maafw.constant.AppPaths
import com.aliothmoon.maafw.log.LogCatalog
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import timber.log.Timber
import java.io.File

/**
 * 一次触发的落盘记录，一次一行 JSON
 *
 * 与 `ExecutionResult` 不同，这个必须落盘：闹钟触发时 app 多半没在前台，用户回头查
 * 「昨晚那条到底响没响」只能靠它。文件在外部私有目录，adb pull 拿得到
 *
 * [result] / [failureReason] 仍是稳定枚举；[detail] 是写入那一刻解析好的成品文本
 * （当时语言冻进文件）。`UiText` 本身不落盘——resId 跨版本会变
 */
@Serializable
data class TriggerLogEntry(
    val strategyId: String,
    val strategyName: String,
    /** 闹钟原定时刻 */
    val scheduledAt: Long,
    /** 实际被叫醒的时刻；与上一项的差值就是 Doze 与厂商省电策略的延迟 */
    val actualAt: Long,
    val result: TriggerResult,
    /** 仅 [TriggerResult.FAILED_START] 有值；老记录为 null */
    val failureReason: TriggerFailureReason? = null,
    /** 写入时由 UiText 解析冻住；老记录为 null，展示回落到 [failureReason] */
    val detail: String? = null,
    /** 拦下这次的前置检查 id（`RunPrecheck.id`）或挂载物后端断连归因 id；老记录为 null */
    val blockedBy: String? = null,
    /**
     * 发起过程里每个环境挂载物的落点，按 engage 顺序
     *
     * 只到投递为止——收尾发生在整轮结束之后，那时这条早写完了。
     * 存 hookId 而不是把动作枚举进协议：挂载物可扩展，枚举一次就得改一次 schema
     */
    val steps: List<TriggerStep> = emptyList(),
) {
    /** 派生稳定标识（不入盘）：定位/删除用，避免给序列化类加随机 id 导致旧记录每次解码变值 */
    val stableId: String get() = "$strategyId|$scheduledAt|$actualAt|$result"
}

/** 一步：挂载物 id + 它这一轮的落点 */
@Serializable
data class TriggerStep(
    val hookId: String,
    val outcome: TriggerStepOutcome,
)

@Serializable
enum class TriggerStepOutcome { ENGAGED, SKIPPED, FAILED }

/**
 * 触发日志的读写；单文件追加，超量后从头截断
 *
 * 不做按次分文件（MaaMeow 那样一次触发一个文件）：这里一次触发只有一条记录，
 * 分文件只会在 `/log` 下堆出上千个几十字节的小文件
 */
class ScheduleTriggerLog {

    private val json = Json { ignoreUnknownKeys = true }

    /** 串行化追加、截断与删除，避免并发重写同名临时文件或交错截断 */
    private val mutex = Mutex()

    suspend fun append(entry: TriggerLogEntry) = withContext(MaaDispatchers.IO) {
        mutex.withLock {
            runCatching {
                val file = logFile()
                file.appendText(json.encodeToString(entry) + "\n")
                if (file.length() > MAX_BYTES) trim(file)
            }.onFailure { Timber.w(it, "Failed to write trigger log") }
        }
        Unit
    }

    suspend fun readAll(): List<TriggerLogEntry> = withContext(MaaDispatchers.IO) {
        mutex.withLock {
            val file = logFile()
            if (!file.exists()) return@withLock emptyList()
            runCatching {
                file.readLines()
                    .filter { it.isNotBlank() }
                    .mapNotNull { line -> runCatching { json.decodeFromString<TriggerLogEntry>(line) }.getOrNull() }
                    .asReversed()
            }.getOrElse {
                Timber.w(it, "Failed to read trigger log")
                emptyList()
            }
        }
    }

    suspend fun delete(stableId: String) = withContext(MaaDispatchers.IO) {
        mutex.withLock {
            runCatching {
                val file = logFile()
                if (!file.exists()) return@runCatching
                val kept = file.readLines()
                    .filter { it.isNotBlank() }
                    .mapNotNull { runCatching { json.decodeFromString<TriggerLogEntry>(it) }.getOrNull() }
                    .filter { it.stableId != stableId }
                if (kept.isEmpty()) {
                    file.delete()
                } else {
                    writeAtomically(file, kept.joinToString("\n", postfix = "\n") { json.encodeToString(it) })
                }
            }.onFailure { Timber.w(it, "Failed to delete trigger log entry") }
        }
        Unit
    }

    suspend fun clear() = withContext(MaaDispatchers.IO) {
        mutex.withLock {
            runCatching {
                val file = logFile()
                file.delete()
                tmpFile(file).delete()
            }
        }
        Unit
    }

    private fun logFile(): File = File(AppPaths.LOG_DIR.apply { mkdirs() }, LogCatalog.SCHEDULE_TRIGGER_LOG)

    private fun tmpFile(target: File): File = File(target.parentFile, "${target.name}.tmp")

    /** 保留最近 [KEEP_LINES] 行；经临时文件原子替换，写一半出错不截断原文件 */
    private fun trim(file: File) {
        runCatching {
            val kept = file.readLines().takeLast(KEEP_LINES)
            writeAtomically(file, kept.joinToString("\n", postfix = "\n"))
        }.onFailure { Timber.w(it, "Failed to trim trigger log") }
    }

    private fun writeAtomically(target: File, content: String) {
        val tmp = tmpFile(target)
        try {
            tmp.writeText(content, Charsets.UTF_8)
            if (!tmp.renameTo(target)) {
                target.writeText(content, Charsets.UTF_8)
                tmp.delete()
            }
        } catch (t: Throwable) {
            runCatching { tmp.delete() }
            throw t
        }
    }

    internal companion object {
        const val MAX_BYTES = 256 * 1024L
        const val KEEP_LINES = 500
    }
}
