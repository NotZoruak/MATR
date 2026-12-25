package com.aliothmoon.maafw.remote

import com.aliothmoon.maafw.BuildConfig
import com.aliothmoon.maafw.domain.RemoteBackend
import java.io.File

/**
 * 特权侧轻量运行期暂存目录与启动诊断日志命名单一真源
 *
 * 与 /data/local/tmp/maafw_recovery 严格隔离，仅用于存放启动期调试日志、特权日志环回退文件与守护进程日志
 */
object RemoteRuntimePaths {
    private const val BASE_APPLICATION_ID = "com.aliothmoon.maafw"

    const val SHIZUKU_LAUNCH_LOG_NAME = "shizuku_launch_debug.log"
    const val ROOT_LAUNCH_LOG_NAME = "root_launch_debug.log"

    val RUNTIME_LOG_NAMES: List<String> = listOf(
        SHIZUKU_LAUNCH_LOG_NAME,
        ROOT_LAUNCH_LOG_NAME,
    )

    fun launchLogName(backend: RemoteBackend): String = when (backend) {
        RemoteBackend.SHIZUKU -> SHIZUKU_LAUNCH_LOG_NAME
        RemoteBackend.ROOT -> ROOT_LAUNCH_LOG_NAME
    }

    /** 分身与多用户各用各的：拉起时会清旧启动日志、截断回退环，共用就是互相删 */
    @JvmStatic
    fun runtimeDirFor(applicationId: String, userId: Int): String {
        val dirName = if (applicationId == BASE_APPLICATION_ID) {
            "maafw_runtime"
        } else {
            val suffix = applicationId.removePrefix("$BASE_APPLICATION_ID.").replace('.', '_')
            "maafw_runtime_$suffix"
        }
        return "/data/local/tmp/$dirName" + if (userId > 0) "_u$userId" else ""
    }

    @JvmStatic
    fun runtimeDir(userId: Int): String = runtimeDirFor(BuildConfig.APPLICATION_ID, userId)

    fun bootLogFile(fileName: String, applicationId: String, userId: Int): File =
        File(runtimeDirFor(applicationId, userId), File(fileName).name)
}
