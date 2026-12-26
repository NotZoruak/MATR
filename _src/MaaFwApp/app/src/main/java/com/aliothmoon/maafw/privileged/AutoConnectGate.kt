package com.aliothmoon.maafw.privileged

import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

/**
 * 「授权到手就连特权进程」的闸门，Root 启动时那次 su 也归它管
 *
 * 巡检 Job 一天能把进程冷启动几次，它只碰规则与账本，跟着连就是半夜白白拉起特权进程。
 * 只开不关：开过之后的断开与重连不归这里管
 */
class AutoConnectGate {

    private val _isOpen = MutableStateFlow(false)
    val isOpen: StateFlow<Boolean> = _isOpen.asStateFlow()

    @Volatile
    private var startedByPatrol = false

    /** 巡检 Job 的服务一创建就调，早于等设置读盘的 [onAppReady]；热进程里闸门已开，调了不起作用 */
    fun markPatrolStart() {
        startedByPatrol = true
    }

    /** 进程启动走到该连的那一步 */
    fun onAppReady() {
        if (!startedByPatrol) open()
    }

    /** 回到前台或定时到点，真要用特权进程了 */
    fun open() {
        _isOpen.value = true
    }
}
