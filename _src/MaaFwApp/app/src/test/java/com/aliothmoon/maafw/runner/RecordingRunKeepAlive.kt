package com.aliothmoon.maafw.runner

/** 记录保活被拉起与释放几次；单测里替掉前台服务与唤醒锁 */
class RecordingRunKeepAlive : RunKeepAlive {
    var startCount: Int = 0
        private set
    var stopCount: Int = 0
        private set

    override fun start() {
        startCount++
    }

    override fun stop() {
        stopCount++
    }
}
