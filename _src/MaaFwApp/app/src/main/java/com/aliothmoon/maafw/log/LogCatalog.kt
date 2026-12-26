package com.aliothmoon.maafw.log

import android.os.ParcelFileDescriptor
import com.aliothmoon.maafw.constant.AppFiles
import java.io.File
import java.io.FileNotFoundException

/**
 * 日志与诊断产物的目录/文件名集中登记
 *
 * 导出筛选、应用日志轮转、特权进程日志环、框架备份保留、运行会话日志、定时触发日志与解包诊断都从这里取名，
 * 避免各处各自硬编码同一份路径而漂移
 */
object LogCatalog {

    // 以下位于 <external>/log/ 根下
    const val APP_LOG = "app.log"
    const val MAAFW_LOG = "maafw.log"
    const val SCHEDULE_TRIGGER_LOG = "schedule-trigger.log"

    /** `app.log` 与 `app.<n>.log`；与 [appLogRotated] 是一对 */
    val APP_LOG_PATTERN = Regex("""app(\.\d+)?\.log""")

    fun appLogRotated(index: Int): String = "app.$index.log"

    // 以下为 <external>/log/ 或 <external>/debug/ 下的子目录名
    const val RUN_DIR = "run"
    const val FOCUS_DIR = AppFiles.FOCUS_DIR
    const val MANUAL_DIR = AppFiles.MANUAL_SCREENSHOT_DIR
    const val CRASH_DIR = AppFiles.CRASH_DIR
    const val PRIVILEGED_DEATH_DIR = AppFiles.PRIVILEGED_DEATH_DIR
    const val LOGCAT_DIR = AppFiles.LOGCAT_DIR
    const val ON_ERROR_DIR = "on_error"
    const val EXPORT_DIR = "export"

    // 导出 zip 根级附加条目与特权运行日志目录
    const val PROPERTIES_ENTRY = "properties.txt"
    const val DEVICE_INFO_ENTRY = "device_info.txt"
    const val SKIPPED_ENTRY = "export_skipped.txt"
    const val EXPORT_REMOTE_DIR = "remote"
    const val AVC_DENIED_LOG = "avc_denied.log"

    /** 非归档 PI 解包失败诊断，落内部 filesDir 并在日志导出时随 zip 带出 */
    const val PI_UNPACK_DIAG_ENTRY = "pi_unpack_diag.txt"

    const val REMOTE_LOG_RING_SLOTS = 8
    const val REMOTE_LOG_SEGMENT_BYTES = 4L * 1024 * 1024

    /** 特权进程原生日志环：8 × 4MB 固定槽，位于 `<external>/debug/logcat/remote/` */
    val REMOTE = Ring("remote", REMOTE_LOG_RING_SLOTS, REMOTE_LOG_SEGMENT_BYTES)

    /**
     * 按次或按轮堆文件的目录；导出只带近 [LogExportCollector.ROLLING_KEEP_DAYS] 天
     *
     * 加新滚动目录时同步往这里补一条，否则一年后的导出包会有上千个文件
     */
    val ROLLING_DIRS = listOf(
        RUN_DIR,
        FOCUS_DIR,
        MANUAL_DIR,
        LOGCAT_DIR,
        CRASH_DIR,
        PRIVILEGED_DEATH_DIR,
        ON_ERROR_DIR,
    )

    /** 日志环：按槽轮写，槽号不代表新旧 */
    class Ring(val name: String, val slots: Int, val segmentBytes: Long) {

        /** 相对外置 `<external>/debug` */
        val dir = "$LOGCAT_DIR/$name"

        private val slotRegex = Regex("""^${Regex.escape(name)}\.\d+\.log$""")

        fun slotNames(): List<String> = (0 until slots).map { "$name.$it.log" }

        fun slotFiles(dir: File): List<File> = slotNames().map { File(dir, it) }

        fun isSlot(fileName: String): Boolean = slotRegex.matches(fileName)

        /** [rel] 相对外置 `<external>/debug` */
        fun contains(rel: String): Boolean =
            rel.substringBeforeLast('/', "") == dir && isSlot(rel.substringAfterLast('/'))

        /** 空/未建槽排最前，最新槽排最后作续写槽 */
        fun oldestToNewest(dir: File): List<File> = slotFiles(dir).sortedWith(
            compareBy<File> { if (it.isFile && it.length() > 0L) it.lastModified() else 0L }.thenBy { it.name },
        )

        fun newestSlot(dir: File): File = oldestToNewest(dir).last()

        /** 旧→新追加打开；严禁 O_TRUNC，重连不抹崩前日志 */
        fun openAppend(dir: File): ArrayList<ParcelFileDescriptor> =
            openAppend(dir) { file, mode -> ParcelFileDescriptor.open(file, mode) }

        internal fun <T : AutoCloseable> openAppend(
            dir: File,
            opener: (File, Int) -> T,
        ): ArrayList<T> {
            dir.mkdirs()
            val mode = ParcelFileDescriptor.MODE_CREATE or ParcelFileDescriptor.MODE_WRITE_ONLY or
                ParcelFileDescriptor.MODE_APPEND
            val opened = ArrayList<T>(slots)
            try {
                oldestToNewest(dir).forEach { opened.add(openWithDeleteRetry(it, mode, opener)) }
                return opened
            } catch (t: Throwable) {
                opened.forEach { runCatching { it.close() } }
                throw t
            }
        }

        private fun <T> openWithDeleteRetry(file: File, mode: Int, opener: (File, Int) -> T): T = try {
            opener(file, mode)
        } catch (e: FileNotFoundException) {
            if (!e.isAccessDenied() || !file.exists() || !file.delete()) throw e
            opener(file, mode)
        }
    }
}

/** 只有旧属主无权写才该删重建，临时错误不能抹掉崩前日志 */
internal fun FileNotFoundException.isAccessDenied(): Boolean =
    message.orEmpty().let { "EACCES" in it || "EPERM" in it }
