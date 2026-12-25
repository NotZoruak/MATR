package com.aliothmoon.maafw.project

import android.os.Build
import android.os.Environment
import android.os.Process
import android.os.StatFs
import android.system.ErrnoException
import android.system.Os
import android.system.OsConstants
import com.aliothmoon.maafw.BuildConfig
import com.aliothmoon.maafw.constant.AppFiles
import com.aliothmoon.maafw.constant.AppPaths
import com.aliothmoon.maafw.log.LogCatalog
import timber.log.Timber
import java.io.File
import java.io.FileOutputStream
import java.io.PrintWriter
import java.io.StringWriter
import java.time.Instant
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.Locale

/**
 * 轻量记录非归档 PI 解包失败时的存储、挂载、权限与 errno 现场
 *
 * 落盘到内部 [internalDir]（外置目录不可用时也能跨进程留存），并在下次成功安装后清除；
 * 仅用于本地日志导出，不进遥测
 */
class PiUnpackDiagnostics(
    private val internalDir: File,
    private val targetRoot: () -> File = { AppPaths.ROOT },
    private val clock: () -> Long = System::currentTimeMillis,
) {

    private val lock = Any()
    private val history = ArrayDeque<String>(MAX_RUNS)

    fun recordFailure(trigger: String, error: Throwable): String {
        val base = runCatching { targetRoot() }.getOrNull()
        val report = buildReport(trigger, error, base)
        val combined = synchronized(lock) {
            if (history.isEmpty()) history.addAll(loadPersistedRuns())
            while (history.size >= MAX_RUNS) history.removeFirst()
            history.addLast(report)
            history.joinToString(RUN_SEPARATOR)
        }
        persistAtomically(combined)
        Timber.w(
            "PI unpack storage/runtime failure recorded: trigger=%s, error=%s",
            trigger,
            describeError(error),
        )
        return report
    }

    /** 优先读内存态，冷重启后回退读内部持久化副本 */
    fun readReport(): String? {
        val inMemory = synchronized(lock) {
            if (history.isEmpty()) null else history.joinToString(RUN_SEPARATOR)
        }
        if (inMemory != null) return inMemory
        return runCatching {
            val file = reportFile()
            if (file.isFile) file.readText(Charsets.UTF_8).takeIf { it.isNotBlank() } else null
        }.getOrNull()
    }

    /** 解包成功后清理旧故障记录，避免陈旧失败混入后续导出 */
    fun clear() {
        synchronized(lock) { history.clear() }
        runCatching {
            reportFile().delete()
            tmpFile().delete()
        }.onFailure { Timber.w(it, "Failed to clear PI unpack diagnostics") }
    }

    private fun buildReport(trigger: String, error: Throwable, baseDir: File?): String {
        val destDir = baseDir?.let { File(it, AppFiles.PI_DIR) }
        val marker = baseDir?.let { File(it, PiInstaller.PI_MARKER_NAME) }
        val stamp = Instant.ofEpochMilli(clock())
            .atZone(ZoneId.systemDefault())
            .format(TIME_FMT)
        return buildString {
            appendLine("=== PI Unpack Failure ($trigger) ===")
            appendLine("time          : $stamp")
            appendLine("version       : ${BuildConfig.VERSION_NAME} (${BuildConfig.VERSION_CODE}) ${BuildConfig.BUILD_TYPE}")
            appendLine("device        : ${safeProp { "${Build.MANUFACTURER} ${Build.MODEL}" }}")
            appendLine("android       : ${safeProp { "Android ${Build.VERSION.RELEASE} (API ${Build.VERSION.SDK_INT})" }}")
            appendLine("process       : ${readProcessIdentity()}")
            appendLine("error         : ${describeError(error)}")
            appendLine("--- Storage ---")
            appendLine("externalState : ${safeProp { Environment.getExternalStorageState() }}")
            appendLine("rootFallback  : ${safeProp { AppPaths.rootFallback.toString() }}")
            appendLine("baseDir       : ${baseDir?.let(::describePath) ?: "null"}")
            appendLine("destDir       : ${destDir?.let(::describePath) ?: "null"}")
            appendLine("markerFile    : ${marker?.let(::describePath) ?: "null"}")
            appendLine("statFs(dest)  : ${destDir?.let(::readStatFs) ?: "unavailable"}")
            appendLine("statFs(int)   : ${readStatFs(internalDir)}")
            appendLine("--- Probes ---")
            if (destDir != null) {
                appendLine("write(dest)   : ${probeWrite(destDir)}")
            }
            if (baseDir != null && baseDir != destDir) {
                appendLine("write(base)   : ${probeWrite(baseDir)}")
            }
            appendLine("write(int)    : ${probeWrite(internalDir)}")
            val mounts = readRelevantMounts()
            if (mounts.isNotEmpty()) {
                appendLine("--- Storage Mounts (${mounts.size}) ---")
                mounts.forEach { appendLine("  $it") }
            }
            appendLine("--- StackTrace ---")
            append(stackTraceOf(error))
        }.trimEnd()
    }

    private fun loadPersistedRuns(): List<String> = runCatching {
        val file = reportFile()
        if (!file.isFile) return@runCatching emptyList()
        file.readText(Charsets.UTF_8)
            .split(RUN_SEPARATOR)
            .filter { it.isNotBlank() }
            .takeLast(MAX_RUNS)
    }.getOrDefault(emptyList())

    private fun persistAtomically(content: String) {
        runCatching {
            if (!internalDir.exists()) internalDir.mkdirs()
            val target = reportFile()
            val tmp = tmpFile()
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
        }.onFailure { Timber.w(it, "Failed to persist PI unpack diagnostics") }
    }

    private fun reportFile(): File = File(internalDir, LogCatalog.PI_UNPACK_DIAG_ENTRY)

    private fun tmpFile(): File = File(internalDir, "${LogCatalog.PI_UNPACK_DIAG_ENTRY}.tmp")

    private fun readProcessIdentity(): String = safeProp {
        "pid=${Process.myPid()} myUid=${Process.myUid()} uid=${Os.getuid()} euid=${Os.geteuid()} gid=${Os.getgid()} egid=${Os.getegid()}"
    }

    private fun describePath(file: File): String = buildString {
        append(file.absolutePath)
        append(" [exists=").append(file.exists())
        append(" dir=").append(file.isDirectory)
        append(" file=").append(file.isFile)
        append(" r=").append(file.canRead())
        append(" w=").append(file.canWrite())
        if (file.isFile) append(" len=").append(file.length())
        val stat = try {
            val st = Os.lstat(file.absolutePath)
            " mode=0${Integer.toOctalString(st.st_mode and 0xFFF)} uid=${st.st_uid} gid=${st.st_gid}"
        } catch (_: Throwable) {
            ""
        }
        append(stat).append(']')
    }

    private fun readStatFs(path: File): String = try {
        var target: File? = path
        while (target != null && !target.exists()) {
            target = target.parentFile
        }
        val resolved = target ?: return "no existing ancestor for ${path.path}"
        val sf = StatFs(resolved.absolutePath)
        String.format(
            Locale.US,
            "at=%s avail=%.1fMB (%dB) total=%.1fMB",
            resolved.absolutePath,
            sf.availableBytes / (1024.0 * 1024.0),
            sf.availableBytes,
            sf.totalBytes / (1024.0 * 1024.0),
        )
    } catch (t: Throwable) {
        "unavailable(${t.javaClass.simpleName})"
    }

    private fun probeWrite(dir: File): String {
        val probe = File(dir, PROBE_FILE_NAME)
        return try {
            if (!dir.exists() && !dir.mkdirs() && !dir.isDirectory) {
                return "FAIL mkdirs=false"
            }
            FileOutputStream(probe).use { out ->
                out.write(PROBE_BYTES)
                out.flush()
            }
            val size = probe.length()
            val deleted = probe.delete()
            "OK (${size}B, deleted=$deleted)"
        } catch (t: Throwable) {
            runCatching { probe.delete() }
            "FAIL ${describeError(t)}"
        }
    }

    private fun readRelevantMounts(): List<String> = try {
        val file = File("/proc/self/mounts")
        if (!file.isFile) return emptyList()
        file.useLines { lines ->
            lines.filter { MOUNT_FILTER.containsMatchIn(it) }
                .take(MAX_MOUNT_LINES)
                .toList()
        }
    } catch (_: Throwable) {
        emptyList()
    }

    private inline fun safeProp(block: () -> String): String = try {
        block()
    } catch (_: Throwable) {
        "unavailable"
    }

    companion object {
        private const val MAX_RUNS = 3
        private const val MAX_MOUNT_LINES = 20
        private const val PROBE_FILE_NAME = ".maafw_diag_probe"
        private const val RUN_SEPARATOR = "\n\n--- PI_UNPACK_RUN_BOUNDARY ---\n\n"
        private val PROBE_BYTES = "maafw-probe\n".toByteArray(Charsets.UTF_8)
        private val TIME_FMT = DateTimeFormatter.ofPattern("yyyy-MM-dd HH:mm:ss.SSS (Z)")
        private val MOUNT_FILTER = Regex(
            "(/storage|/sdcard|/mnt/user|/mnt/pass_through|/mnt/androidwritable|/data/media|Android/data|fuse)",
            RegexOption.IGNORE_CASE,
        )

        /** 展开异常链并提取底层 POSIX errno（如 ENOSPC / EACCES / EROFS） */
        fun describeError(t: Throwable): String = buildString {
            var cur: Throwable? = t
            var depth = 0
            while (cur != null && depth < 10) {
                if (depth > 0) append(" -> caused by: ")
                append(cur.javaClass.name)
                val msg = cur.message
                if (!msg.isNullOrBlank()) {
                    append(": ").append(msg)
                }
                val errno = extractErrno(cur)
                if (errno != null) {
                    append(" [errno=").append(errno.first)
                    if (errno.second != null) append('/').append(errno.second)
                    append(']')
                }
                cur = if (cur.cause === cur) null else cur.cause
                depth++
            }
        }

        private fun extractErrno(t: Throwable): Pair<Int, String?>? {
            val errno = try {
                if (t is ErrnoException) t.errno else return null
            } catch (_: Throwable) {
                return null
            }
            val name = try {
                OsConstants.errnoName(errno)
            } catch (_: Throwable) {
                null
            }
            return errno to name
        }

        private fun stackTraceOf(t: Throwable): String {
            val sw = StringWriter()
            t.printStackTrace(PrintWriter(sw))
            return sw.toString().trimEnd()
        }
    }
}
