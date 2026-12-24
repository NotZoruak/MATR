package com.aliothmoon.maafw.remote

import android.util.Log
import com.aliothmoon.maafw.ILogcatService
import com.aliothmoon.maafw.constant.AppFiles
import com.aliothmoon.maafw.remote.internal.LogcatNoiseFilter
import com.aliothmoon.maafw.remote.internal.RollingLogFile
import com.aliothmoon.maafw.root.ProcessExit
import java.io.File
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import java.util.concurrent.ConcurrentHashMap

/**
 * 跑在独立特权进程（:logcat / :root_logcat）里的 logcat 抓取实现
 *
 * shell/root 身份自带 log 组权限，直接 `logcat -T 200 --pid=<pid>` 管道落盘；
 * 回放 200 条：抓取是异步起的，首次还要等绑定，回放太短会漏掉开抓之前那次失败的现场；
 * 看门狗按 /proc 探活，目标进程消失即停掉它的 logcat（对齐 MaaMeow）
 */
class LogcatCaptureServiceImpl : ILogcatService.Stub() {

    companion object {
        private const val TAG = "LogcatCapture"

        /** 单次 logcat 抓取上限，分两段滚动，只留最新 */
        private const val MAX_CAPTURE_BYTES = 16L * 1024 * 1024
    }

    private val watchTargets = ConcurrentHashMap<Int, Process>()

    init {
        Thread {
            while (true) {
                Thread.sleep(5000)
                watchTargets.forEach { (pid, process) ->
                    if (!File("/proc/$pid").exists()) {
                        Log.i(TAG, "PID $pid gone, stopping its logcat")
                        process.destroyForcibly()
                        watchTargets.remove(pid)
                    }
                }
            }
        }.apply { name = "logcat-watchdog"; isDaemon = true }.start()
    }

    override fun destroy() {
        // logcat --pid 盯着的进程死后不再有输出，等不来 SIGPIPE，不收就成了孤儿
        ProcessExit.exit("destroy requested") { watchTargets.values.forEach { it.destroyForcibly() } }
    }

    override fun startCapture(appPid: Int, servicePid: Int, userDir: String) {
        val debugDir = File(userDir, AppFiles.DEBUG_DIR).apply { mkdirs() }
        val timestamp = SimpleDateFormat("yyyy-MM-dd_HH-mm-ss", Locale.US).format(Date())

        if (!watchTargets.containsKey(servicePid)) {
            val coreDir = File(debugDir, AppFiles.LOGCAT_CORE_DIR).apply { mkdirs() }
            val coreLog = File(coreDir, "logcat_$timestamp.log")
            Log.i(TAG, "Capturing core PID $servicePid -> ${coreLog.absolutePath}")
            watchTargets[servicePid] = pipeLogcat(servicePid, coreLog)
        }

        if (!watchTargets.containsKey(appPid)) {
            val appDir = File(debugDir, AppFiles.LOGCAT_APP_DIR).apply { mkdirs() }
            val appLog = File(appDir, "logcat_$timestamp.log")
            Log.i(TAG, "Capturing app PID $appPid -> ${appLog.absolutePath}")
            watchTargets[appPid] = pipeLogcat(appPid, appLog)
        }
    }

    private fun pipeLogcat(pid: Int, outFile: File): Process {
        val process = ProcessBuilder("logcat", "-T", "200", "--pid=$pid")
            .redirectErrorStream(true)
            .start()

        Thread {
            try {
                val filter = LogcatNoiseFilter()
                RollingLogFile(outFile, MAX_CAPTURE_BYTES / 2).use { output ->
                    process.inputStream.bufferedReader().use { reader ->
                        while (true) {
                            val line = reader.readLine() ?: break
                            if (filter.accept(line)) output.writeLine(line)
                            // 管道读空就落盘，崩溃前最后几行不能压在缓冲里
                            if (!reader.ready()) output.flush()
                        }
                    }
                }
            } catch (e: Exception) {
                Log.e(TAG, "pipeLogcat pid=$pid failed: ${e.message}")
            }
        }.apply { name = "logcat-reader-$pid" }.start()

        return process
    }
}
