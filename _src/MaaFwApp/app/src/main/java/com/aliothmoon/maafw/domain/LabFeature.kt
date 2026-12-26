package com.aliothmoon.maafw.domain

import androidx.annotation.StringRes
import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.util.RomDetector

/**
 * 实验室特性声明；[id] 发布后不可改（同时是持久化键与特权进程同步键）
 * [applicable] 为 false 时在界面置灰、不生效、也不下发给特权进程
 */
class LabFeature(
    val id: String,
    @param:StringRes val titleRes: Int,
    @param:StringRes val descriptionRes: Int,
    val syncToRemote: Boolean = false,
    private val applicable: () -> Boolean = { true },
) {
    init {
        require(ID_PATTERN.matches(id)) { "LabFeature id must match ^[a-z0-9_]+$: $id" }
    }

    fun isApplicable(): Boolean = applicable()

    companion object {
        private val ID_PATTERN = Regex("^[a-z0-9_]+$")
    }
}

object LabFeatures {
    // 提权进程按 id 查 RemoteLabFlags，用 const 免得触发 all 的初始化
    const val HYPEROS_DIM_KEEP_ALIVE = "hyperos_dim_keep_alive"
    const val MAGICOS_SKIP_PROXIMITY_WND = "magicos_skip_proximity_wnd"
    const val SHUTDOWN_ON_TASK_END = "shutdown_on_task_end"
    const val SCHEDULE_WAKE_DAEMON = "schedule_wake_daemon"

    val all: List<LabFeature> = listOf(
        LabFeature(
            id = HYPEROS_DIM_KEEP_ALIVE,
            titleRes = R.string.lab_hyperos_dim_keep_alive_title,
            descriptionRes = R.string.lab_hyperos_dim_keep_alive_desc,
            syncToRemote = true,
            applicable = { RomDetector.current.isXiaomi },
        ),
        LabFeature(
            id = MAGICOS_SKIP_PROXIMITY_WND,
            titleRes = R.string.lab_magicos_skip_proximity_wnd_title,
            descriptionRes = R.string.lab_magicos_skip_proximity_wnd_desc,
            syncToRemote = true,
            applicable = { RomDetector.current.isMagicOrEmui },
        ),
        LabFeature(
            id = SHUTDOWN_ON_TASK_END,
            titleRes = R.string.lab_shutdown_on_task_end_title,
            descriptionRes = R.string.lab_shutdown_on_task_end_desc,
        ),
        LabFeature(
            id = SCHEDULE_WAKE_DAEMON,
            titleRes = R.string.lab_schedule_wake_daemon_title,
            descriptionRes = R.string.lab_schedule_wake_daemon_desc,
        ),
    )
}
