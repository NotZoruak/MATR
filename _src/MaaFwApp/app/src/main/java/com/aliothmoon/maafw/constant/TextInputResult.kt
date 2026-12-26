package com.aliothmoon.maafw.constant

/** 用整型而不是枚举过 binder：app 升级但旧特权进程仍存活时，两边的枚举布局可能对不上 */
object TextInputResult {
    const val OK = 0

    const val SERVICE_UNAVAILABLE = 1

    /** Android 11 以下无障碍拿不到非主屏的窗口 */
    const val UNSUPPORTED_DISPLAY = 2

    const val NO_FOCUSED_INPUT = 3

    const val FOREIGN_PACKAGE = 4

    const val ACTION_FAILED = 5

    /** 当前没有活跃且支持独立焦点的后台虚拟屏 */
    const val NO_DISPLAY = 6

    /** 字符已映射成按键但按键注入失败 */
    const val KEY_INJECT_FAILED = 7

    /** 文本超过 16 KiB 上限 */
    const val TEXT_TOO_LONG = 8

    /** 特权侧尚未注册无障碍文本输入回调 */
    const val NO_SINK = 9

    /** App 与特权进程通信失败或未连接 */
    const val IPC_FAILED = 10
}
