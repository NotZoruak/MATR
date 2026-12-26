package com.aliothmoon.maafw.notification

import com.aliothmoon.maafw.runner.RunLogKind

/** 外推事件类型：供邮件等富文本渠道按结局选择状态标签配色与文案 */
enum class NotificationKind {
    TASK_COMPLETE,
    TASK_COMPLETE_WITH_ERRORS,
    TASK_ERROR,
}

/** 推送附带的已渲染运行日志行；文本渠道拼纯文本，邮件渠道按 [kind] 着色 */
data class NotificationLogLine(
    val formattedTime: String,
    val kind: RunLogKind,
    val content: String,
)
