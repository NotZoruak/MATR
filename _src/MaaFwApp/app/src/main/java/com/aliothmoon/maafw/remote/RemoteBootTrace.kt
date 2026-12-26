package com.aliothmoon.maafw.remote

import com.aliothmoon.maafw.third.Ln

/** 启动阶段埋点；用 WARN 是因为没开调试模式时日志环只收 W 以上 */
object RemoteBootTrace {

    fun mark(stage: String, msg: String = "") {
        val ts = System.currentTimeMillis()
        if (msg.isEmpty()) {
            Ln.w("[BOOT] $ts $stage")
        } else {
            Ln.w("[BOOT] $ts $stage $msg")
        }
    }
}
