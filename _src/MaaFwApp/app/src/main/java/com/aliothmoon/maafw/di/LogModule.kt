package com.aliothmoon.maafw.di

import android.content.Context
import android.os.Process
import com.aliothmoon.maafw.BuildConfig
import com.aliothmoon.maafw.MaaDispatchers
import com.aliothmoon.maafw.RemoteService
import com.aliothmoon.maafw.config.UserConfigurationStore
import com.aliothmoon.maafw.config.passwordPlaintexts
import com.aliothmoon.maafw.constant.AppFiles
import com.aliothmoon.maafw.constant.AppPaths
import com.aliothmoon.maafw.log.AppLogWriter
import com.aliothmoon.maafw.log.DeviceInfoCollector
import com.aliothmoon.maafw.log.DeviceInfoText
import com.aliothmoon.maafw.log.LogCatalog
import com.aliothmoon.maafw.log.LogExportCollector
import com.aliothmoon.maafw.log.LogExportService
import com.aliothmoon.maafw.log.PrivilegedDeathForensics
import com.aliothmoon.maafw.log.ProcessExitRecorder
import com.aliothmoon.maafw.log.ProcessForensics
import com.aliothmoon.maafw.privileged.PrivilegedServicePort
import com.aliothmoon.maafw.privileged.RemoteServiceManager
import com.aliothmoon.maafw.project.PiUnpackDiagnostics
import com.aliothmoon.maafw.remote.RemoteRuntimePaths
import com.aliothmoon.maafw.root.ScheduleWakePlan
import com.aliothmoon.maafw.root.userIdOf
import com.aliothmoon.maafw.settings.AppSettingsManager
import com.aliothmoon.maafw.settings.LabSettingsManager
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.async
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.withTimeoutOrNull
import org.koin.android.ext.koin.androidContext
import org.koin.dsl.module
import timber.log.Timber
import java.io.File

private const val REMOTE_EXTRA_TIMEOUT_MS = 5_000L
private const val RUNTIME_LOG_TAIL_BYTES = 65_536
private const val REMOTE_RING_TIMEOUT_MS = 15_000L
private const val REMOTE_RING_PULL_DIR = "remote_ring"
private const val RING_CHUNK_BYTES = 65_536

val logModule = module {
    single { AppLogWriter(isDebugMode = get<AppSettingsManager>().debugMode::value) }
    single {
        ProcessExitRecorder(androidContext(), get<PrivilegedServicePort>(), crashDir = { File(AppPaths.LOG_DIR, AppFiles.CRASH_DIR) })
    }
    single {
        ProcessForensics(
            servicePort = get(),
            recorder = get(),
            forensics = PrivilegedDeathForensics(PrivilegedDeathForensics.PrefsStore(androidContext())),
            dir = { File(AppPaths.LOG_DIR, AppFiles.PRIVILEGED_DEATH_DIR) },
            crashDir = { File(AppPaths.LOG_DIR, AppFiles.CRASH_DIR) },
            processPrefix = "${BuildConfig.APPLICATION_ID}:",
        )
    }
    single {
        val context = androidContext()
        val configurationStore = get<UserConfigurationStore>()
        val servicePort = get<PrivilegedServicePort>()
        val remoteExtraScope = CoroutineScope(SupervisorJob() + MaaDispatchers.IO)
        LogExportService(
            context = context,
            baseDir = { AppPaths.ROOT },
            roots = { listOf(AppPaths.LOG_DIR, AppPaths.DEBUG_DIR) },
            piLogs = {
                LogExportCollector.PiLogs(File(AppPaths.ROOT, AppFiles.PI_DIR), BuildConfig.MAFW_PI_LOG_INCLUDE.toList())
            },
            debugMode = get<AppSettingsManager>().debugMode::value,
            deviceInfo = {
                DeviceInfoText.render(
                    DeviceInfoCollector.collect(
                        context = context,
                        storageDir = AppPaths.ROOT,
                        labFlags = get<LabSettingsManager>().formatForDiagnostics(),
                    ),
                )
            },
            secrets = { configurationStore.data.first().passwordPlaintexts() },
            piUnpackDiagnostics = { get<PiUnpackDiagnostics>().readReport() },
            remoteExtras = { collectRemoteExtras(context, servicePort, remoteExtraScope) },
        )
    }
}

private suspend fun collectRemoteExtras(
    context: Context,
    servicePort: PrivilegedServicePort,
    scope: CoroutineScope,
): LogExportService.RemoteExportExtras {
    val srv = servicePort.serviceOrNull()
    val daemonLogs = ScheduleWakePlan.logFileNames(userIdOf(Process.myUid()))
    val runtimeDeferred = scope.async {
        if (srv == null) {
            return@async RemoteServiceManager.readRuntimeLogTailsFallback(
                LogCatalog.REMOTE.slotNames() + daemonLogs,
                RUNTIME_LOG_TAIL_BYTES,
            )
        }
        buildMap {
            for (fileName in RemoteRuntimePaths.RUNTIME_LOG_NAMES + daemonLogs) {
                val tail = runCatching { srv.readRuntimeLogTail(fileName, RUNTIME_LOG_TAIL_BYTES) }.getOrDefault("")
                if (tail.isNotEmpty()) put(fileName, tail)
            }
        }
    }
    // 回退环一槽 4MB，只取尾巴的话中间全是断的
    val ringDeferred = srv?.let {
        scope.async { pullRemoteLogRing(it, File(context.cacheDir, REMOTE_RING_PULL_DIR)) }
    }
    val avcDeferred = if (srv != null) {
        scope.async {
            val remotePid = runCatching { srv.pid() }.getOrDefault(0)
            val myPid = runCatching { Process.myPid() }.getOrDefault(0)
            val pids = intArrayOf(myPid, remotePid).filter { it > 0 }.toIntArray()
            runCatching { srv.dumpAvcDenied(context.packageName, pids) }.getOrDefault("")
        }
    } else {
        null
    }
    val runtimeLogs = withTimeoutOrNull(REMOTE_EXTRA_TIMEOUT_MS) { runtimeDeferred.await() } ?: run {
        Timber.w("collect runtime logs timed out after %dms", REMOTE_EXTRA_TIMEOUT_MS)
        emptyMap()
    }
    val ringFiles = ringDeferred?.let {
        withTimeoutOrNull(REMOTE_RING_TIMEOUT_MS) { it.await() } ?: run {
            Timber.w("pull remote log ring timed out after %dms", REMOTE_RING_TIMEOUT_MS)
            it.cancel()
            null
        }
    }.orEmpty()
    val avcDenied = if (avcDeferred != null) {
        withTimeoutOrNull(REMOTE_EXTRA_TIMEOUT_MS) { avcDeferred.await() } ?: run {
            Timber.w("collect avc snapshot timed out after %dms", REMOTE_EXTRA_TIMEOUT_MS)
            ""
        }
    } else {
        ""
    }
    return LogExportService.RemoteExportExtras(runtimeLogs = runtimeLogs, avcDenied = avcDenied, runtimeLogFiles = ringFiles)
}

internal suspend fun pullRemoteLogRing(service: RemoteService, dir: File): Map<String, File> {
    dir.deleteRecursively()
    val pulled = LinkedHashMap<String, File>()
    for (name in LogCatalog.REMOTE.slotNames()) {
        currentCoroutineContext().ensureActive()
        var chunk = runCatching { service.readRuntimeLogChunk(name, 0L, RING_CHUNK_BYTES) }.getOrNull() ?: continue
        if (chunk.isEmpty()) continue
        dir.mkdirs()
        val file = File(dir, name)
        file.outputStream().use { out ->
            var offset = 0L
            // 正写着的槽会边读边长，封顶免得追着写
            while (chunk.isNotEmpty() && offset <= LogCatalog.REMOTE.segmentBytes) {
                out.write(chunk)
                offset += chunk.size
                currentCoroutineContext().ensureActive()
                chunk = runCatching { service.readRuntimeLogChunk(name, offset, RING_CHUNK_BYTES) }.getOrNull() ?: break
            }
        }
        pulled[name] = file
    }
    return pulled
}
