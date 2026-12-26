package com.aliothmoon.maafw.runner

import com.aliothmoon.maafw.MaaDispatchers
import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.i18n.UiText
import com.aliothmoon.maafw.i18n.uiTextFormatted
import com.aliothmoon.maafw.i18n.uiTextOf
import com.aliothmoon.maafw.log.ProcessExitRecorder
import com.aliothmoon.maafw.log.TargetExitCause
import com.aliothmoon.maafw.log.TargetExitReport
import com.aliothmoon.maafw.notification.NotificationCenter
import com.aliothmoon.maafw.privileged.PrivilegedServicePort
import com.aliothmoon.maafw.privileged.WatchdogState
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.dropWhile
import kotlinx.coroutines.flow.filter
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import timber.log.Timber
import java.time.Instant
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.Locale

/**
 * 目标应用在虚拟屏上掉了，把它写进本轮的运行日志
 *
 * 特权进程侧的 `AppWatchdog` 一直在记 `Ln.w`，但那份日志用户看不到；跑飞的那一刻
 * 运行日志里没有任何线索，只剩识别一路超时
 *
 * 两种结局分开报：进程被杀与窗口离屏，用户要做的事完全不同。进程退出时先查 `ApplicationExitInfo`：
 * 若确认为本特权进程主动调用的 `forceStopPackage`（如 PI 正常 `StopApp`），直接忽略不弹误报；
 * 否则记运行日志（附退出死因与按 ROM 分步的保活建议）并按原因发「运行中提醒」通知，但不中止整轮
 *
 * 挂 [Anchor.AfterAccepted]：看门狗是 `startRun` 里跟着虚拟屏一起起来的，
 * 投递之前它还没有目标可盯
 */
class WatchdogNoticeHook(
    private val watchdogState: StateFlow<WatchdogState>,
    private val servicePort: PrivilegedServicePort,
    private val journal: RunJournal,
    private val scope: CoroutineScope,
    /** 进程被杀时查系统退出记录并写进应用日志；同时用来识别 PI 自己的正常 StopApp */
    private val exitRecorder: ProcessExitRecorder,
    private val notifications: NotificationCenter,
    private val keepAliveHintRes: () -> Int = { TargetExitOemHints.hintResOrGeneric() },
    private val zone: ZoneId = ZoneId.systemDefault(),
) : RunEnvHook {

    override val id: String = "watchdog-notice"
    override val anchor: Anchor = Anchor.AfterAccepted
    override val order: Int = HookOrder.WATCHDOG_NOTICE

    /** 报个信而已，挂不上不该拦住任务 */
    override val gating: Boolean = false

    override suspend fun engage(ctx: RunContext): EngageResult {
        val job = scope.launch {
            watchdogState
                // 上一轮留下的坏状态还没被 2s 轮询刷掉，别拿它当本轮的事
                .dropWhile { it.isLost }
                .distinctUntilChanged()
                .filter { it.isLost }
                .collect { state ->
                    val packageName = targetPackage()
                    if (state == WatchdogState.APP_DIED) {
                        handleTargetDied(ctx.executionId, packageName)
                    } else {
                        val notice = describe(state, packageName)
                        journal.note(ctx.executionId, RunNote.Warning, notice)
                        notifications.onRunAlert(notice)
                    }
                }
        }
        return EngageResult.Engaged { job.cancel() }
    }

    private suspend fun handleTargetDied(executionId: String, packageName: String?) {
        val report = if (packageName != null) exitRecorder.recordTarget(packageName) else TargetExitReport.Unavailable
        if (report is TargetExitReport.SelfForceStopped) {
            Timber.i("Watchdog APP_DIED ignored: target %s force-stopped by privileged service", packageName)
            return
        }
        val cause = (report as? TargetExitReport.Explained)?.cause
        journal.note(executionId, RunNote.Warning, describe(WatchdogState.APP_DIED, packageName))
        if (cause != null) {
            journal.note(executionId, RunNote.Warning, describeExitCause(cause))
        }
        if (TargetExitOemHints.shouldShowKeepAliveHint(cause)) {
            journal.note(executionId, RunNote.Warning, uiTextOf(keepAliveHintRes()))
        }
        notifications.onRunAlert(uiTextOf(TargetExitOemHints.notificationResFor(cause)))
    }

    private fun describe(state: WatchdogState, packageName: String?) = uiTextOf(
        when (state) {
            WatchdogState.APP_DIED -> R.string.run_log_app_process_gone
            else -> R.string.run_log_app_left_display
        },
        packageName?.let(::uiTextFormatted) ?: uiTextOf(R.string.run_log_app_unknown),
    )

    private fun describeExitCause(cause: TargetExitCause): UiText {
        val time = EXIT_TIME.format(Instant.ofEpochMilli(cause.timestamp).atZone(zone))
        return uiTextOf(cause.kind.messageRes, uiTextFormatted(time), uiTextFormatted(cause.tag))
    }

    /** 包名只有特权进程知道：外壳不维护包名表，`start_app` 的目标来自 pipeline */
    private suspend fun targetPackage(): String? = withContext(MaaDispatchers.IO) {
        runCatching { servicePort.serviceOrNull()?.watchdogTargetPackage() }
            .getOrNull()
            ?.takeIf { it.isNotBlank() }
    }

    private companion object {
        val EXIT_TIME: DateTimeFormatter = DateTimeFormatter.ofPattern("HH:mm:ss", Locale.ROOT)
    }
}
