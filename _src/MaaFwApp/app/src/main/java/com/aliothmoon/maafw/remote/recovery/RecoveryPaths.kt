package com.aliothmoon.maafw.remote.recovery

import com.aliothmoon.maafw.BuildConfig
import java.io.File

/** 独立于代理运行目录，避免清缓存或重解时误删崩溃恢复日志 */
object RecoveryPaths {
    private const val BASE_APPLICATION_ID = "com.aliothmoon.maafw"
    private const val SOCKET_PREFIX = "maafw.recovery."
    private const val LEGACY_SCREEN_FLAG_PREFIX = "maa_screen_flag_"

    fun recoveryDir(applicationId: String = BuildConfig.APPLICATION_ID): File {
        val dirName = if (applicationId == BASE_APPLICATION_ID) {
            "maafw_recovery"
        } else {
            val suffix = applicationId.removePrefix("$BASE_APPLICATION_ID.").replace('.', '_')
            "maafw_recovery_$suffix"
        }
        return File("/data/local/tmp", dirName)
    }

    fun journalFile(
        userId: Int,
        applicationId: String = BuildConfig.APPLICATION_ID,
    ): File {
        val name = if (userId <= 0) "journal.json" else "journal_u$userId.json"
        return File(recoveryDir(applicationId), name)
    }

    fun leaseSocketName(
        userId: Int,
        applicationId: String = BuildConfig.APPLICATION_ID,
    ): String = if (userId <= 0) {
        "$SOCKET_PREFIX$applicationId"
    } else {
        "$SOCKET_PREFIX$applicationId.u$userId"
    }

    fun fallbackLockFileFor(journalFile: File): File =
        File(journalFile.parentFile ?: File("."), "${journalFile.nameWithoutExtension}.lock")

    /** 记着日志归哪个进程；日志本身空了就删，单看它在不在分不清「被接管清干净」和「文件丢了」 */
    fun ownerFileFor(journalFile: File): File =
        File(journalFile.parentFile ?: File("."), "${journalFile.nameWithoutExtension}.owner")

    fun legacyScreenFlagFile(applicationId: String = BuildConfig.APPLICATION_ID): File =
        File("/data/local/tmp", "$LEGACY_SCREEN_FLAG_PREFIX$applicationId")
}
