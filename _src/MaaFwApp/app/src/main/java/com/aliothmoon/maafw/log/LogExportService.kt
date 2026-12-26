package com.aliothmoon.maafw.log

import android.content.Context
import android.content.Intent
import android.net.Uri
import android.provider.DocumentsContract
import androidx.core.content.FileProvider
import com.aliothmoon.maafw.MaaDispatchers
import com.aliothmoon.maafw.constant.AppFiles
import com.aliothmoon.maafw.util.displayName
import java.io.Closeable
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.withContext
import timber.log.Timber
import java.io.BufferedOutputStream
import java.io.File
import java.io.FileOutputStream
import java.io.FilterOutputStream
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import java.util.zip.GZIPInputStream
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream

/**
 * 把日志打成 zip 交出去
 *
 * 反馈问题时最费劲的一步是「把日志弄出来」——设备上没有文件管理入口，adb 又不是人人都有。
 * 打一个包直接分享出去，这一步就没了
 *
 * 不删源：导完还留在设备上，用户可以再导一次
 */
class LogExportService(
    private val context: Context,
    /** 要收的几棵目录；zip 里的路径相对 [baseDir] */
    private val baseDir: () -> File,
    private val roots: () -> List<File>,
    /** agent 自己写在 PI 根下的日志 */
    private val piLogs: () -> LogExportCollector.PiLogs? = { null },
    /** 调试模式下额外附一份 `getprop`：ROM 差异是排障时最先要问的 */
    private val debugMode: () -> Boolean,
    /** 设备快照文本；采集在 [DeviceInfoCollector] */
    private val deviceInfo: () -> String,
    /** 当前保存着的 PI password 明文，打包时在文本日志里换成掩码，见 [SecretRedaction] */
    private val secrets: suspend () -> Collection<String> = { emptyList() },
    /** 压缩后的包体积预算 */
    private val maxZipBytes: Long = MAX_ZIP_BYTES,
    /** 限体积时当前 `maafw.log` 只取末尾这么多，agent 的日志取一半：框架只在任务开始时轮转，一个长任务就能写出几百 MB */
    private val logTailBytes: Long = LOG_TAIL_BYTES,
    /** 内部目录留存的非归档 PI 解包失败诊断，存在时随导出带出 */
    private val piUnpackDiagnostics: () -> String? = { null },
    /** 特权暂存目录的启动/回退日志与按需 SELinux avc 拒绝摘要 */
    private val remoteExtras: suspend () -> RemoteExportExtras = { RemoteExportExtras() },
    /** 外置目录不可写时的回退落点，默认内部 cacheDir（provider_paths.xml 已覆盖） */
    private val fallbackExportDir: () -> File = { File(context.cacheDir, LogCatalog.EXPORT_DIR) },
) {

    data class RemoteExportExtras(
        val runtimeLogs: Map<String, String> = emptyMap(),
        val avcDenied: String = "",
        /** 条目名 → 临时文件，打完包就删 */
        val runtimeLogFiles: Map<String, File> = emptyMap(),
    )

    /**
     * 返回 null = 打包失败；没有日志时也保留设备信息快照；外置不可写时回退到内部 cacheDir
     *
     * [sizeLimited] = false 不过体积预算也不裁日志，只给存到本机用：预算是为了发 GitHub issue 附件；7 天窗口照旧
     */
    suspend fun exportZip(sizeLimited: Boolean = true): File? = withContext(MaaDispatchers.IO) {
        val prepared = prepareOrNull(sizeLimited) ?: return@withContext null
        val zipName = suggestedFileName()
        val primaryDir = File(baseDir(), "$LOG_DIR_NAME/${LogCatalog.EXPORT_DIR}")
        val fallbackDir = fallbackExportDir()
        cleanupOldExports(primaryDir)
        cleanupOldExports(fallbackDir)
        prepared.use { writeZipToDir(primaryDir, zipName, it) ?: writeZipToDir(fallbackDir, zipName, it) }
    }

    suspend fun shareIntent(): Intent? = exportZip()?.let { zip ->
        runCatching { createShareIntent(zip) }
            .onFailure { Timber.w(it, "create share intent failed: %s", zip.absolutePath) }
            .getOrNull()
    }

    /** 写进用户经 SAF 选的位置；成功返回显示名。外置与内部缓存皆不可写时直写目标流 */
    suspend fun exportTo(target: Uri, sizeLimited: Boolean): String? = withContext(MaaDispatchers.IO) {
        val zip = exportZip(sizeLimited)
        if (zip != null) {
            return@withContext runCatching {
                context.contentResolver.openOutputStream(target)?.use { out ->
                    zip.inputStream().use { it.copyTo(out) }
                } ?: return@runCatching null
                context.contentResolver.displayName(target) ?: zip.name
            }.onFailure {
                Timber.w(it, "write to export target failed: %s", target)
                deletePartial(target)
            }
                .also {
                    // 已经写到用户选的位置，内部这份没用了；不限体积的包可能上百 MB，别留着占空间
                    zip.delete()
                }
                .getOrNull()
        }
        val prepared = prepareOrNull(sizeLimited) ?: return@withContext null
        val fallbackName = suggestedFileName()
        prepared.use {
            runCatching {
                context.contentResolver.openOutputStream(target)?.use { out ->
                    writeZipToStream(out, prepared.plan, prepared.secrets, prepared.limit, prepared.remoteExtras)
                } ?: return@runCatching null
                context.contentResolver.displayName(target) ?: fallbackName
            }.onFailure { error ->
                Timber.w(error, "direct write to export target failed: %s", target)
                deletePartial(target)
            }.getOrNull()
        }
    }

    /** 半截包打不开，留着会被当成导出成功 */
    private fun deletePartial(target: Uri) {
        runCatching { DocumentsContract.deleteDocument(context.contentResolver, target) }
            .onFailure { Timber.w(it, "delete partial export failed: %s", target) }
    }

    fun suggestedFileName(): String = "maafw_logs_${STAMP.format(Date())}.zip"

    private class PreparedExport(
        val plan: LogExportCollector.Plan,
        val secrets: List<String>,
        val limit: Long,
        val remoteExtras: RemoteExportExtras,
    ) : Closeable {
        override fun close() = remoteExtras.runtimeLogFiles.values.forEach { it.delete() }
    }

    private suspend fun prepareOrNull(sizeLimited: Boolean): PreparedExport? = try {
        prepareExport(sizeLimited)
    } catch (e: CancellationException) {
        throw e
    } catch (e: Exception) {
        Timber.w(e, "prepare log export failed")
        null
    }

    private suspend fun prepareExport(sizeLimited: Boolean): PreparedExport {
        val pi = piLogs()
        val files = LogExportCollector.collect(roots(), System.currentTimeMillis(), pi)
        if (files.isEmpty()) {
            Timber.w("no log files to export, packing device info only")
        }
        val extras = runCatching { remoteExtras() }
            .onFailure { Timber.w(it, "collect remote export extras failed") }
            .getOrDefault(RemoteExportExtras())
        return PreparedExport(
            plan = LogExportCollector.plan(files, pi?.root),
            secrets = SecretRedaction.redactable(secrets()),
            limit = if (sizeLimited) maxZipBytes else Long.MAX_VALUE,
            remoteExtras = extras,
        )
    }

    private fun cleanupOldExports(dir: File) {
        // 只留最新一份：旧包对用户没用，留着纯占空间
        runCatching { dir.listFiles()?.forEach { it.delete() } }
    }

    private fun writeZipToDir(dir: File, zipName: String, prepared: PreparedExport): File? {
        return try {
            if (!dir.exists() && !dir.mkdirs()) {
                Timber.w("export dir unavailable: %s", dir.absolutePath)
                return null
            }
            if (!dir.isDirectory) {
                Timber.w("export dir is not a directory: %s", dir.absolutePath)
                return null
            }
            val zip = File(dir, zipName)
            try {
                FileOutputStream(zip).use { out ->
                    writeZipToStream(out, prepared.plan, prepared.secrets, prepared.limit, prepared.remoteExtras)
                }
                zip
            } catch (e: Exception) {
                runCatching { zip.delete() }
                throw e
            }
        } catch (e: Exception) {
            Timber.w(e, "export logs failed in %s", dir.absolutePath)
            null
        }
    }

    private fun writeZipToStream(
        targetOut: OutputStream,
        plan: LogExportCollector.Plan,
        secrets: List<String>,
        limit: Long,
        remoteExtras: RemoteExportExtras,
    ) {
        val base = baseDir()
        // 量的是压缩后的字节
        val counter = CountingOutputStream(BufferedOutputStream(targetOut))
        ZipOutputStream(counter).use { out ->
            if (debugMode()) appendDeviceProperties(out)
            appendDeviceInfo(out)
            appendPiUnpackDiagnostics(out)
            appendRemoteExtras(out, remoteExtras, secrets)
            val skipped = mutableListOf<String>()
            val ratio = CompressionRatio()
            val packed = HashSet<File>()
            val trimmed = limit != Long.MAX_VALUE

            fun pack(files: List<File>, upTo: Long, tailBytes: Long, dropEvents: Boolean = false): List<File> =
                files.filter { file ->
                    if (file in packed) return@filter false
                    val tail = if (trimmed && isText(file)) tailBytes else Long.MAX_VALUE
                    // 写进去就退不出来，只能先估：文本按已写的压缩比，截图和 .gz 压不动按原大小
                    val estimate = if (isText(file)) ratio.estimate(minOf(file.length(), tail)) else file.length()
                    if (counter.count + estimate > upTo) return@filter false
                    packed += file
                    val noEvents = trimmed && dropEvents && file.name == LogCatalog.MAAFW_LOG
                    val entry = appendLogFile(out, file, base, secrets, skipped, tail, noEvents)
                    if (entry != null && isText(file)) ratio.record(entry.size, entry.compressedSize)
                    entry != null
                }
            fun half() = counter.count + (limit - counter.count) / 2

            // 框架把每条事件同时写进外壳与各 agent 的 maafw.log，后者九成是它；外壳那份进了包才能去
            val hasShellLog = pack(plan.required, Long.MAX_VALUE, logTailBytes).any { it.name == LogCatalog.MAAFW_LOG }
            pack(plan.texts, half(), logTailBytes / 2, dropEvents = hasShellLog)
            pack(plan.shellBackups, half(), logTailBytes)
            pack(plan.errorShots, half(), logTailBytes)
            pack(plan.optional, limit, logTailBytes / 2, dropEvents = hasShellLog)
            val dropped = plan.optional.filterNot { it in packed }
            if (dropped.isNotEmpty()) {
                Timber.i("export size budget reached, dropped %d older files", dropped.size)
                dropped.forEach { skipped += "${it.relativeTo(base).invariantSeparatorsPath}: $OVER_BUDGET" }
            }
            if (skipped.isNotEmpty()) {
                out.putNextEntry(ZipEntry(SKIPPED_ENTRY))
                out.write(skipped.joinToString("\n").toByteArray(Charsets.UTF_8))
                out.closeEntry()
            }
        }
    }

    /** 提权进程写的文件可能对 App 不可读，逐个跳过，不拖垮整包；返回 null 就是没写进去 */
    private fun appendLogFile(
        out: ZipOutputStream,
        file: File,
        base: File,
        secrets: List<String>,
        skipped: MutableList<String>,
        tailBytes: Long,
        dropEvents: Boolean,
    ): ZipEntry? {
        val name = file.relativeTo(base).invariantSeparatorsPath
        // .log.gz 里一样有明文，要打码只能解开再写，条目名随之去掉 .gz；坏掉的 gz 走下面的跳过，不原样带出去
        val gunzip = secrets.isNotEmpty() && isGzippedText(file)
        return try {
            val entry = ZipEntry(if (gunzip) name.dropLast(".gz".length) else name).apply { time = file.lastModified() }
            val cut = (file.length() - tailBytes).coerceAtLeast(0L)
            open(file, gunzip, cut).use { input ->
                out.putNextEntry(entry)
                if (dropEvents || (secrets.isNotEmpty() && (gunzip || isText(file)))) {
                    val events = copyLines(input, out, secrets, dropEvents)
                    if (events > 0) skipped += "$name: $events event lines $DUPLICATE_EVENTS"
                } else {
                    input.copyTo(out, BUFFER_SIZE)
                }
                out.closeEntry()
            }
            if (cut > 0) skipped += "$name: first $cut bytes $CUT_HEAD"
            entry
        } catch (e: IOException) {
            Timber.w(e, "Skip unreadable log file: %s", name)
            skipped += "$name: ${e.message ?: e::class.java.simpleName}"
            runCatching { out.closeEntry() }
            null
        }
    }

    private fun isText(file: File): Boolean = file.extension.lowercase() in TEXT_EXTENSIONS

    private fun isGzippedText(file: File): Boolean =
        file.extension.equals("gz", ignoreCase = true) &&
            file.nameWithoutExtension.substringAfterLast('.', "").lowercase() in TEXT_EXTENSIONS

    /** [cut] 之后从下一个整行读起；gzip 头在构造时就读，读坏了要把底下的文件流关掉 */
    private fun open(file: File, gunzip: Boolean, cut: Long): InputStream {
        val raw = file.inputStream()
        return try {
            when {
                gunzip -> GZIPInputStream(raw, BUFFER_SIZE)
                cut > 0 -> {
                    raw.channel.position(cut)
                    raw.buffered(BUFFER_SIZE).also { input ->
                        do { val byte = input.read() } while (byte != -1 && byte != '\n'.code)
                    }
                }
                else -> raw
            }
        } catch (e: IOException) {
            raw.close()
            throw e
        }
    }

    /**
     * 逐行打码，大文件不整份读进内存，换行统一成 LF；writer 只 flush 不 close，close 会把整个 zip 流关掉
     *
     * 返回去掉的事件行数
     */
    private fun copyLines(
        input: InputStream,
        out: ZipOutputStream,
        secrets: List<String>,
        dropEvents: Boolean = false,
    ): Int {
        val writer = out.bufferedWriter(Charsets.UTF_8)
        var events = 0
        input.bufferedReader(Charsets.UTF_8).forEachLine { line ->
            if (dropEvents && EVENT_MARK in line) {
                events++
                return@forEachLine
            }
            writer.write(if (secrets.isEmpty()) line else SecretRedaction.redact(line, secrets))
            writer.write("\n")
        }
        writer.flush()
        return events
    }

    /** 取不到就跳过：少一份设备属性不该让整个导出失败 */
    private fun appendDeviceProperties(out: ZipOutputStream) {
        runCatching {
            val process = Runtime.getRuntime().exec("getprop")
            out.putNextEntry(ZipEntry(PROPERTIES_ENTRY))
            process.inputStream.use { it.copyTo(out, BUFFER_SIZE) }
            out.closeEntry()
            process.waitFor()
        }.onFailure { Timber.w(it, "collect device properties failed") }
    }

    private fun appendDeviceInfo(out: ZipOutputStream) {
        runCatching {
            out.putNextEntry(ZipEntry(DEVICE_INFO_ENTRY))
            out.write(deviceInfo().toByteArray(Charsets.UTF_8))
            out.closeEntry()
        }.onFailure { Timber.w(it, "collect device info failed") }
    }

    private fun appendPiUnpackDiagnostics(out: ZipOutputStream) {
        val text = runCatching { piUnpackDiagnostics() }.getOrNull()?.takeIf { it.isNotBlank() } ?: return
        runCatching {
            out.putNextEntry(ZipEntry(PI_UNPACK_DIAG_ENTRY))
            out.write(text.toByteArray(Charsets.UTF_8))
            out.closeEntry()
        }.onFailure { Timber.w(it, "collect PI unpack diagnostics failed") }
    }

    private fun appendRemoteExtras(
        out: ZipOutputStream,
        extras: RemoteExportExtras,
        secrets: List<String>,
    ) {
        fun redactText(raw: String): String =
            if (secrets.isEmpty()) raw else SecretRedaction.redact(raw, secrets)
        for ((fileName, tail) in extras.runtimeLogs) {
            if (tail.isEmpty()) continue
            val safeName = File(fileName).name
            runCatching {
                out.putNextEntry(ZipEntry("${LogCatalog.EXPORT_REMOTE_DIR}/$safeName"))
                out.write(redactText(tail).toByteArray(Charsets.UTF_8))
                out.closeEntry()
            }.onFailure { Timber.w(it, "append remote runtime log failed: %s", safeName) }
        }
        for ((fileName, file) in extras.runtimeLogFiles) {
            val safeName = File(fileName).name
            runCatching {
                out.putNextEntry(ZipEntry("${LogCatalog.EXPORT_REMOTE_DIR}/$safeName"))
                file.inputStream().use { input ->
                    if (secrets.isEmpty()) input.copyTo(out, BUFFER_SIZE) else copyLines(input, out, secrets)
                }
                out.closeEntry()
            }.onFailure { Timber.w(it, "append remote log ring segment failed: %s", safeName) }
        }
        if (extras.avcDenied.isNotEmpty()) {
            runCatching {
                out.putNextEntry(ZipEntry("${LogCatalog.EXPORT_REMOTE_DIR}/${LogCatalog.AVC_DENIED_LOG}"))
                out.write(redactText(extras.avcDenied).toByteArray(Charsets.UTF_8))
                out.closeEntry()
            }.onFailure { Timber.w(it, "append avc_denied.log failed") }
        }
    }

    /** 走 FileProvider 而非 file://：API 24 起后者直接抛 FileUriExposedException */
    private fun createShareIntent(zip: File): Intent {
        val uri = FileProvider.getUriForFile(context, "${context.packageName}.fileprovider", zip)
        return Intent(Intent.ACTION_SEND).apply {
            type = MIME_ZIP
            putExtra(Intent.EXTRA_STREAM, uri)
            putExtra(Intent.EXTRA_SUBJECT, context.getString(com.aliothmoon.maafw.R.string.log_export_subject))
            flags = Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK
        }
    }

    private class CountingOutputStream(out: OutputStream) : FilterOutputStream(out) {
        var count = 0L
            private set

        override fun write(b: Int) {
            out.write(b)
            count++
        }

        override fun write(b: ByteArray, off: Int, len: Int) {
            out.write(b, off, len)
            count += len
        }
    }

    /** 小文件的条目头会把比例带偏，只记大的 */
    private class CompressionRatio {
        private var raw = 0L
        private var packed = 0L

        fun record(rawBytes: Long, packedBytes: Long) {
            if (rawBytes < MIN_RATIO_SAMPLE_BYTES) return
            raw += rawBytes
            packed += packedBytes
        }

        fun estimate(rawBytes: Long): Long {
            val ratio = if (raw > 0) packed.toDouble() / raw else DEFAULT_TEXT_RATIO
            return (rawBytes * ratio * RATIO_MARGIN).toLong()
        }
    }

    private companion object {
        /** GitHub issue 附件上限 25MB，按十进制的 25,000,000 算才不会超；再留一点给 zip 的中央目录 */
        const val MAX_ZIP_BYTES = 24_000_000L
        const val OVER_BUDGET = "over export size budget"
        const val DUPLICATE_EVENTS = "left out, duplicates of the shell maafw.log"
        const val CUT_HEAD = "left out, only the tail is packed"
        const val LOG_TAIL_BYTES = 128L * 1024 * 1024

        /** 框架 `EventDispatcher` 每条事件日志的标记 */
        const val EVENT_MARK = "!!!OnEventNotify!!!"
        const val MIN_RATIO_SAMPLE_BYTES = 64L * 1024

        /** 还没写过大文本日志时的保守估计；maafw.log 实测压到 5% 上下 */
        const val DEFAULT_TEXT_RATIO = 0.2
        const val RATIO_MARGIN = 1.25

        const val LOG_DIR_NAME = AppFiles.LOG_DIR
        const val PROPERTIES_ENTRY = LogCatalog.PROPERTIES_ENTRY
        const val DEVICE_INFO_ENTRY = LogCatalog.DEVICE_INFO_ENTRY
        const val SKIPPED_ENTRY = LogCatalog.SKIPPED_ENTRY
        const val PI_UNPACK_DIAG_ENTRY = LogCatalog.PI_UNPACK_DIAG_ENTRY
        const val MIME_ZIP = "application/zip"
        const val BUFFER_SIZE = 8 * 1024
        val TEXT_EXTENSIONS = setOf("log", "txt", "json", "jsonl")

        val STAMP = SimpleDateFormat("yyyyMMdd_HHmmss", Locale.US)
    }
}
