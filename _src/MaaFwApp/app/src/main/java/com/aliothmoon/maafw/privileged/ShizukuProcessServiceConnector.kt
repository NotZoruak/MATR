package com.aliothmoon.maafw.privileged

import com.aliothmoon.maafw.domain.RemoteBackend
import com.aliothmoon.maafw.remote.RemoteRuntimePaths
import com.aliothmoon.maafw.remote.RemoteServiceImpl

/** Shizuku 唯一路径：newProcess 拉起自研 starter，见 [ShizukuSpawner] */
object ShizukuProcessServiceConnector : ProcessServiceConnectorBackend(ShizukuSpawner) {

    override val backend = RemoteBackend.SHIZUKU
    override val eventPrefix = "SHIZUKU"
    override val processNameSuffix = "shizuku_service"
    override val serviceClass: Class<*> = RemoteServiceImpl::class.java
    override val logFileName = RemoteRuntimePaths.SHIZUKU_LAUNCH_LOG_NAME
    override val enableCrashRecovery = true

    // 进程侧失败由 alive 轮询秒级暴露，超时只兜"进程活着但不回投"；实测全链 <1s，留 10 倍余量
    override val spawnTimeoutMs: Long = 10_000L
}
