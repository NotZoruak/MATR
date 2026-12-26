package com.aliothmoon.maafw.log

import android.os.Build
import android.os.SystemClock
import android.util.Log
import com.aliothmoon.maafw.BuildConfig
import com.aliothmoon.maafw.MaaDispatchers
import com.aliothmoon.maafw.constant.AppPaths
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch
import java.io.File
import java.time.ZonedDateTime
import java.time.format.DateTimeFormatter

class AppLogWriter(
    private val isDebugMode: () -> Boolean = { false },
) {

    private val scope = CoroutineScope(SupervisorJob() + MaaDispatchers.IO.limitedParallelism(1))
    private val initLock = Any()
    private val timestampFormat = DateTimeFormatter.ofPattern("yyyy-MM-dd HH:mm:ss.SSS (Z)")

    @Volatile
    private var initialized = false

    @Volatile
    private var lastAttemptMs = 0L

    fun setup() {
        ensureInitialized(force = true)
    }

    fun ensureInitialized(force: Boolean = false): Boolean {
        if (initialized) return true
        val now = runCatching { SystemClock.elapsedRealtime() }.getOrElse { System.currentTimeMillis() }
        if (!force && lastAttemptMs > 0L && now - lastAttemptMs < RETRY_INTERVAL_MS) return false
        synchronized(initLock) {
            if (initialized) return true
            lastAttemptMs = now
            val minPrio = if (isDebugMode()) Log.VERBOSE else Log.WARN
            val ok = runCatching {
                val dir = AppPaths.LOG_DIR.apply { mkdirs() }
                NativeLogLib.initPath(
                    dir.absolutePath,
                    BASE_NAME,
                    EXT,
                    MAX_FILE_BYTES,
                    MAX_FILES,
                    minPrio,
                )
            }.getOrDefault(false)
            if (ok) {
                initialized = true
                NativeLogLib.writeRaw(buildAppInfoHeader())
            }
            return ok
        }
    }

    fun setDebugMode(enabled: Boolean) {
        ensureInitialized()
        NativeLogLib.setMinPriority(if (enabled) Log.VERBOSE else Log.WARN)
    }

    fun writeDirect(priority: Int, tag: String?, message: String) {
        NativeLogLib.writeEntry(NativeLogLib.LOG_ID_MAIN, priority, tag ?: "MaaFw", message)
    }

    fun listFiles(): List<File> = runCatching {
        AppPaths.LOG_DIR.listFiles()?.filter { it.isFile && FILE_PATTERN.matches(it.name) }
            ?.sortedByDescending { it.lastModified() }.orEmpty()
    }.getOrElse {
        Log.w(TAG, "Failed to list app logs", it)
        emptyList()
    }

    fun purge(): Job = scope.launch {
        if (NativeLogLib.clearPathFiles()) {
            NativeLogLib.writeRaw(buildAppInfoHeader())
            return@launch
        }
        runCatching { listFiles().forEach { it.delete() } }.onFailure {
            Log.w(TAG, "Failed to clear app logs", it)
        }
    }

    private fun buildAppInfoHeader(): String = buildString {
        append("\n").append("=".repeat(60)).append("\n")
        append("Startup time : ").append(ZonedDateTime.now().format(timestampFormat)).append("\n")
        append("Version      : ").append(BuildConfig.VERSION_NAME)
            .append(" (").append(BuildConfig.VERSION_CODE).append(") ")
            .append(BuildConfig.BUILD_TYPE).append("\n")
        append("MaaFwApp     : ").append(BuildConfig.MAFW_APP_VERSION).append("\n")
        append("Framework    : ").append(BuildConfig.MAFW_FRAMEWORK_VERSION.ifEmpty { "unknown" }).append("\n")
        append("Inference    : ").append(BuildConfig.MAFW_INFERENCE_BACKEND).append("\n")
        append("Device       : ").append(Build.MANUFACTURER).append(" ").append(Build.MODEL).append("\n")
        append("OS           : Android ").append(Build.VERSION.RELEASE)
            .append(" (API ").append(Build.VERSION.SDK_INT).append(")\n")
        append("ABI          : ").append(Build.SUPPORTED_ABIS.joinToString()).append("\n")
        append("=".repeat(60)).append("\n\n")
    }

    private companion object {
        const val TAG = "AppLogWriter"
        const val BASE_NAME = "app"
        const val EXT = "log"
        const val MAX_FILE_BYTES = 4L * 1024 * 1024
        const val MAX_FILES = 5
        const val RETRY_INTERVAL_MS = 3_000L

        /** `app.log` 与 `app.<n>.log`；与 [LogCatalog.appLogRotated] 是一对 */
        val FILE_PATTERN = LogCatalog.APP_LOG_PATTERN
    }
}
