package com.aliothmoon.maafw.privileged

import android.os.ParcelFileDescriptor
import moe.shizuku.server.IRemoteProcess
import moe.shizuku.server.IShizukuService
import rikka.shizuku.Shizuku

/**
 * Shizuku newProcess 前台拉起；IRemoteProcess 追踪到的是 launcher 父进程，
 * 服务子进程退出后它做完恢复就跟着退，经 alive 轮询秒级可见
 *
 * 不经 Shizuku manager App 中转，规避 OEM 杀后台断链与 MTK makeApplication 崩溃
 * Shizuku.newProcess 已 private（API 14 计划移除），直接走 IShizukuService AIDL
 */
object ShizukuSpawner : ProcessSpawner {

    // adb 模式下 Shizuku 自身就是 uid 2000，跳过 uid 0 修复命令且绝不误写完成标记；读不出时保守放行由 shell 侧 id -u 判定
    override fun mayRunAsRoot(): Boolean = runCatching { Shizuku.getUid() == 0 }.getOrDefault(true)

    // test -x：DAC 层不可执行直接 126 退出，不白等超时
    // stdio 断开防止管道写满卡住服务进程，日志全走 --log-file
    override fun wrapCommand(launcherPath: String, invocation: String): String =
        "test -x ${shellQuote(launcherPath)} || exit 126; exec $invocation </dev/null >/dev/null 2>&1"

    override fun spawn(command: String): SpawnHandle =
        RemoteProcessHandle(newProcess(command))

    override fun run(command: String): List<String> {
        val process = newProcess(command)
        try {
            val stream = process.inputStream
                ?: throw IllegalStateException("Shizuku remote process inputStream is null")
            val out = ParcelFileDescriptor.AutoCloseInputStream(stream)
                .bufferedReader().use { it.readLines() }
            runCatching { process.waitFor() }
            return out
        } finally {
            runCatching { process.destroy() }
        }
    }

    private fun newProcess(command: String): IRemoteProcess =
        requireServer().newProcess(arrayOf("sh", "-c", command), null, null)
            ?: throw IllegalStateException("Shizuku newProcess returned null")

    private fun requireServer(): IShizukuService {
        val binder = Shizuku.getBinder() ?: error("Shizuku binder unavailable")
        return IShizukuService.Stub.asInterface(binder)
    }

    private class RemoteProcessHandle(private val process: IRemoteProcess) : SpawnHandle {

        // server 侧异常（如 Shizuku 自身重启）判不了生死，按存活继续等
        override fun isAlive(): Boolean = runCatching { process.alive() }.getOrDefault(true)

        override fun exitCode(): Int? = runCatching { process.exitValue() }.getOrNull()
    }
}
