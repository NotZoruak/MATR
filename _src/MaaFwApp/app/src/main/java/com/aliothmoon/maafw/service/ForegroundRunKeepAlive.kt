package com.aliothmoon.maafw.service

import android.content.Context
import com.aliothmoon.maafw.runner.RunKeepAlive

/**
 * [RunKeepAlive] 的设备实现：分段续租唤醒锁 + 保活前台服务
 *
 * [stop] 只释唤醒锁、不调 `stopService`：前台服务自己观察 RunnerState 决定停服，
 * 外部抢先停服会在 `startForeground` 之前撞死进程（见 [RunForegroundService]）
 */
class ForegroundRunKeepAlive(
    private val context: Context,
    private val wakeLock: RunWakeLock,
) : RunKeepAlive {
    override fun start() {
        wakeLock.acquire()
        RunForegroundService.start(context)
    }

    override fun stop() {
        wakeLock.release()
    }
}
