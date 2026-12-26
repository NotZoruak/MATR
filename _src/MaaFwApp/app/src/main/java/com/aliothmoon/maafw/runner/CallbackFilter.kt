package com.aliothmoon.maafw.runner

/**
 * 特权进程转发前的白名单：识别回调一秒几十条，全过 binder 会把 app 从后台反复叫醒，还没有人读
 *
 * 新增读某类回调的地方要同步加进来
 */
object CallbackFilter {

    private val CONSUMED_PREFIXES = listOf(
        "Resource.Loading.",
        "Controller.Action.",
        "Tasker.Task.",
        "Node.PipelineNode.",
    )

    fun isConsumed(message: String, detailsJson: String): Boolean =
        message.isEmpty() ||
            CONSUMED_PREFIXES.any(message::startsWith) ||
            FocusParser.parse(message, detailsJson) != null
}
