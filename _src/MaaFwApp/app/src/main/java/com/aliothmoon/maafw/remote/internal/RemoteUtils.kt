package com.aliothmoon.maafw.remote.internal

import android.content.pm.IPackageManager
import android.os.IDeviceIdleController
import android.os.Process
import com.aliothmoon.maafw.third.FakeContext
import com.aliothmoon.maafw.third.Ln
import com.android.internal.app.IAppOpsService
import rikka.shizuku.SystemServiceHelper
import java.io.File
import java.util.concurrent.TimeUnit

object RemoteUtils {
    private const val TAG = "RemoteUtils"

    val packageManager: IPackageManager by lazy {
        val binder = SystemServiceHelper.getSystemService("package")
        IPackageManager.Stub.asInterface(binder)
    }

    val appOpsService: IAppOpsService by lazy {
        val binder = SystemServiceHelper.getSystemService("appops")
        IAppOpsService.Stub.asInterface(binder)
    }

    val deviceIdleController: IDeviceIdleController by lazy {
        val binder = SystemServiceHelper.getSystemService("deviceidle")
        IDeviceIdleController.Stub.asInterface(binder)
    }

    fun getAppUid(packageName: String): Int = runCatching {
        FakeContext.get().packageManager.getApplicationInfo(packageName, 0).uid
    }.getOrElse {
        Ln.w("$TAG: getAppUid failed for $packageName: ${it.message}")
        -1
    }

    fun shellExec(command: String, timeoutMs: Long = SHELL_TIMEOUT_MS): Int {
        val devNull = File("/dev/null")
        val process = ProcessBuilder("sh", "-c", command)
            .redirectInput(devNull)
            .redirectOutput(devNull)
            .redirectError(devNull)
            .start()
        if (!process.waitFor(timeoutMs, TimeUnit.MILLISECONDS)) {
            process.destroyForcibly()
            Ln.w("$TAG: $command timed out after ${timeoutMs}ms")
            return -1
        }
        val exitCode = process.exitValue()
        Ln.i("$TAG: $command -> exitCode=$exitCode")
        return exitCode
    }

    // 一次授权最多串行两条，两倍须小于 App 侧 15s 卡死判定
    private const val SHELL_TIMEOUT_MS = 5_000L
}
