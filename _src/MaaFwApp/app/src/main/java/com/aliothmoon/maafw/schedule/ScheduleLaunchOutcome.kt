package com.aliothmoon.maafw.schedule

import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.domain.DiagnosticSeverity
import com.aliothmoon.maafw.i18n.UiText
import com.aliothmoon.maafw.i18n.uiTextOf
import com.aliothmoon.maafw.notification.ScheduleNotice
import com.aliothmoon.maafw.runner.BlockSource
import com.aliothmoon.maafw.runner.NotRunCause
import com.aliothmoon.maafw.runner.PrivilegedAccessPrecheck
import com.aliothmoon.maafw.runner.PrivilegedConnectHook
import com.aliothmoon.maafw.runner.RunLaunchResult
import com.aliothmoon.maafw.runner.RunRequestId
import com.aliothmoon.maafw.runner.isAppBlacklist

/** 一次定时发起的记账结果 */
data class ScheduleLaunchOutcome(
    val result: TriggerResult,
    val failureReason: TriggerFailureReason? = null,
    /** 写入触发日志时冻成当时语言；来自 Blocked/Rejected 的 reason 或 Invalid 的首条 Error */
    val detail: UiText? = null,
    /** null = 不发通知：起跑了、重投，或用户自己取消的 */
    val notice: ScheduleNotice? = null,
    /** 拦下这次的检查/归因 id（前置检查 id，或挂载物因后端断连失败时记为 [PrivilegedConnectHook.ID]），进 [TriggerLogEntry.blockedBy] */
    val blockedBy: String? = null,
)

/**
 * 把发起结局翻成落盘记账
 *
 * 抽成纯函数是因为它是这条链路上唯一有判断的一步，而 [ScheduleExecutionService] 是
 * Service，进不了 JVM 单测
 *
 * [RunLaunchResult.NeedsConfirmation] 不该出现：定时触发在 `RunLauncher` 里已经被降级成
 * `Blocked`。真出现了按 BLOCKED 记，不额外开一档——那属于编排层的 bug，日志里查 Timber
 */
fun RunLaunchResult.toScheduleOutcome(): ScheduleLaunchOutcome = when (this) {
    RunLaunchResult.Started ->
        ScheduleLaunchOutcome(TriggerResult.STARTED)

    // 闹钟被重投而已，不是这次触发的结果；调用方应当整条丢掉，不记账
    RunLaunchResult.DuplicateRequest ->
        ScheduleLaunchOutcome(TriggerResult.DUPLICATE)

    RunLaunchResult.ProjectNotReady ->
        failedOutcome(TriggerFailureReason.PROJECT_NOT_READY)

    RunLaunchResult.ConfigurationMissing ->
        failedOutcome(TriggerFailureReason.CONFIGURATION_MISSING)

    RunLaunchResult.NoExecutableTasks ->
        failedOutcome(TriggerFailureReason.NO_EXECUTABLE_TASKS)

    // 只留「配置有错」用户无从下手；带上首条 Error 指到具体 option，其余等改完下一次触发再露面
    is RunLaunchResult.Invalid ->
        ScheduleLaunchOutcome(
            TriggerResult.FAILED_START,
            TriggerFailureReason.INVALID_PLAN,
            diagnostics.firstOrNull { it.severity == DiagnosticSeverity.Error }?.let {
                uiTextOf(R.string.schedule_reason_invalid_plan_detail, it.source, it.message)
            },
            ScheduleNotice.FAILED,
        )

    // 定时走 Queue / Preempt，到这里已没有在跑的一轮：拒绝来自准备阶段（setup、建虚拟屏、卡死重启），是真失败
    is RunLaunchResult.Rejected ->
        ScheduleLaunchOutcome(TriggerResult.FAILED_START, TriggerFailureReason.REJECTED, reason, ScheduleNotice.FAILED)

    is RunLaunchResult.Blocked ->
        ScheduleLaunchOutcome(
            TriggerResult.FAILED_START,
            if (source.isAppBlacklist) TriggerFailureReason.BLACKLISTED else TriggerFailureReason.BLOCKED,
            reason,
            source.notice(),
            blockedBy = source.blockedBy(),
        )

    is RunLaunchResult.NeedsConfirmation ->
        ScheduleLaunchOutcome(TriggerResult.FAILED_START, TriggerFailureReason.BLOCKED, prompt, ScheduleNotice.FAILED)

    RunLaunchResult.QueueTimedOut ->
        failedOutcome(TriggerFailureReason.EXPIRED)
}

internal fun failedOutcome(reason: TriggerFailureReason) =
    ScheduleLaunchOutcome(TriggerResult.FAILED_START, reason, notice = ScheduleNotice.FAILED)

// 用户正用着名单里的应用：是本来就要的跳过，不算失败
private fun BlockSource.notice(): ScheduleNotice? = if (isAppBlacklist) ScheduleNotice.SKIPPED else when (this) {
    // 另一发正在投递：与已有一轮在跑同一回事
    BlockSource.Busy -> ScheduleNotice.SKIPPED
    is BlockSource.Hook -> when {
        cause == NotRunCause.Cancelled -> null
        cause == NotRunCause.BackendDown || id == PrivilegedConnectHook.ID -> ScheduleNotice.BACKEND_DOWN
        else -> ScheduleNotice.FAILED
    }
    is BlockSource.Precheck ->
        if (id == PrivilegedAccessPrecheck.ID) ScheduleNotice.BACKEND_DOWN else ScheduleNotice.FAILED
}

private fun BlockSource.blockedBy(): String? = when (this) {
    is BlockSource.Precheck -> id
    // 挂载物因后端断连失败（如解锁时 IPC_FAILED）记下 PrivilegedConnectHook.ID，
    // 让触发日志把「去修复」指向特权连接而不是误指成唤醒解锁设置
    is BlockSource.Hook -> if (cause == NotRunCause.BackendDown) PrivilegedConnectHook.ID else null
    BlockSource.Busy -> null
}

/** 原定时刻过去这么久还没开跑就作废：送达太晚，或排队等前一轮等到了这个点 */
const val TRIGGER_EXPIRE_AFTER_MS = 12 * 3_600_000L

fun triggerTimeLeftMs(scheduledTimeMs: Long, nowMs: Long): Long =
    scheduledTimeMs + TRIGGER_EXPIRE_AFTER_MS - nowMs

/** 策略 + 原定时刻唯一确定一次触发；系统重投同一个 PendingIntent 时算得出同一个 id */
fun scheduleRequestId(strategyId: String, scheduledTimeMs: Long): RunRequestId =
    RunRequestId("$strategyId@$scheduledTimeMs")

/** 框架侧的落点枚举翻成落盘的那一份；两边分开，schema 不跟着框架改 */
fun com.aliothmoon.maafw.runner.HookOutcome.toTriggerStepOutcome(): TriggerStepOutcome = when (this) {
    com.aliothmoon.maafw.runner.HookOutcome.ENGAGED -> TriggerStepOutcome.ENGAGED
    com.aliothmoon.maafw.runner.HookOutcome.SKIPPED -> TriggerStepOutcome.SKIPPED
    com.aliothmoon.maafw.runner.HookOutcome.FAILED -> TriggerStepOutcome.FAILED
}
