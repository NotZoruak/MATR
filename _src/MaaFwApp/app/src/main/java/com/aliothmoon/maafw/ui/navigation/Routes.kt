package com.aliothmoon.maafw.ui.navigation

/**
 * 二级页面路由
 *
 * 主 tab（Home/Tasks/Honmaru/Schedule/Settings）由 AppRoot 的 HorizontalPager 承载，
 * 不进 NavHost；NavHost 只承载推入式子页面，主 tab 路由仅作空占位
 */
object Routes {
    const val HOME = "home"
    const val TASKS = "tasks"
    const val HONMARU = "honmaru"
    const val SCHEDULE = "schedule"
    const val SETTINGS = "settings"

    /** 主 tab 路由集合，用来判断当前是否停在主界面 */
    val mainTabs: Set<String> = setOf(HOME, TASKS, HONMARU, SCHEDULE, SETTINGS)

    /** 定时编辑；strategyId 取 "new" 表示新建，省略也按新建处理 */
    const val SCHEDULE_EDIT_NEW = "schedule_edit?strategyId=new"
    const val SCHEDULE_EDIT = "schedule_edit?strategyId={strategyId}"
    const val SCHEDULE_EDIT_ARG = "strategyId"
    fun scheduleEdit(strategyId: String) = "schedule_edit?strategyId=$strategyId"

    /** 定时触发日志 */
    const val SCHEDULE_TRIGGER_LOG = "schedule_trigger_log"

    /** 唤醒解锁：定时到点时的解锁方式（无密码 / 录制手势 / PIN） */
    const val SCHEDULE_WAKE_UNLOCK = "schedule_wake_unlock"

    /** 应用黑名单：后台模式的定时触发撞上这些应用在用就跳过 */
    const val SCHEDULE_APP_BLACKLIST = "schedule_app_blacklist"

    /** 历史运行日志列表 */
    const val RUN_LOG_ARCHIVE = "run_log_archive"

    /** 某一份历史日志的正文；file 是 `RunSessionLogFile.fileName` */
    const val RUN_LOG_DETAIL = "run_log_detail/{file}"
    const val RUN_LOG_DETAIL_ARG = "file"
    fun runLogDetail(fileName: String) = "run_log_detail/$fileName"

    /** 通知设置：系统事件通知档位 + 外部推送渠道 */
    const val NOTIFICATION_SETTINGS = "notification_settings"

    /** 运行通知样式：显示内容、进度条颜色、图标；从通知设置页的「运行通知」一节进 */
    const val LIVE_STYLE = "live_style"

    /** 自定义背景：选图裁剪与不透明度、遮罩、模糊 */
    const val WALLPAPER = "wallpaper"

    /** 错误日志（app 自身的警告与错误） */
    const val APP_LOG = "app_log"

    /** 某一份错误日志的正文；file 是 `AppLogFileInfo.name` */
    const val APP_LOG_DETAIL = "app_log_detail/{file}"
    const val APP_LOG_DETAIL_ARG = "file"
    fun appLogDetail(fileName: String) = "app_log_detail/$fileName"

    /** 实验室：实验性功能与机型兼容性修复开关 */
    const val LAB = "lab"
}
