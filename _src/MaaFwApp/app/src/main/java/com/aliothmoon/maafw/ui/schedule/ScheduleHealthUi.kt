package com.aliothmoon.maafw.ui.schedule

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.Schedule
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.listSaver
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.domain.RemoteBackend
import com.aliothmoon.maafw.schedule.AutoStartHelper
import com.aliothmoon.maafw.schedule.AutoStartTarget
import com.aliothmoon.maafw.schedule.OemPowerHints
import com.aliothmoon.maafw.schedule.ScheduleHealthIssue
import com.aliothmoon.maafw.theme.MaaDesignTokens
import com.aliothmoon.maafw.ui.components.MaaCard
import com.aliothmoon.maafw.ui.components.MaaPromptDialog

@Composable
private fun ScheduleHealthIssue.title(backend: RemoteBackend): String = when (this) {
    // Root 没有「运行」一说，su 不在就是不可用
    ScheduleHealthIssue.BACKEND_DOWN -> stringResource(
        if (backend == RemoteBackend.SHIZUKU) {
            R.string.schedule_health_backend_not_running
        } else {
            R.string.schedule_health_backend_unavailable
        },
        backend.display,
    )
    ScheduleHealthIssue.BACKEND -> stringResource(R.string.schedule_health_backend, backend.display)
    ScheduleHealthIssue.BATTERY -> stringResource(R.string.schedule_health_battery)
    ScheduleHealthIssue.EXACT_ALARM -> stringResource(R.string.schedule_exact_alarm_blocked)
    ScheduleHealthIssue.NOTIFICATION -> stringResource(R.string.schedule_health_notification)
    ScheduleHealthIssue.OVERLAY -> stringResource(R.string.schedule_health_overlay)
    ScheduleHealthIssue.WAKE_CREDENTIAL -> stringResource(R.string.schedule_health_wake_credential)
    ScheduleHealthIssue.WAKE_DAEMON -> stringResource(R.string.schedule_health_wake_daemon)
}

@Composable
private fun ScheduleHealthIssue.description(): String = when (this) {
    ScheduleHealthIssue.BACKEND_DOWN -> stringResource(R.string.schedule_health_backend_down_desc)
    ScheduleHealthIssue.BACKEND -> stringResource(R.string.schedule_health_backend_desc)
    ScheduleHealthIssue.BATTERY -> stringResource(R.string.schedule_health_battery_desc)
    ScheduleHealthIssue.EXACT_ALARM -> stringResource(R.string.schedule_exact_alarm_hint)
    ScheduleHealthIssue.NOTIFICATION -> stringResource(R.string.schedule_health_notification_desc)
    ScheduleHealthIssue.OVERLAY -> stringResource(R.string.schedule_health_overlay_desc)
    ScheduleHealthIssue.WAKE_CREDENTIAL -> stringResource(R.string.schedule_health_wake_credential_desc)
    ScheduleHealthIssue.WAKE_DAEMON -> stringResource(R.string.schedule_health_wake_daemon_desc)
}

/** 系统白名单之外，国产 ROM 各有一套省电开关；只挂在电池那一项后面 */
@Composable
private fun oemPowerHint(): String? = OemPowerHints.current()?.let { stringResource(it.stringRes) }

/** 调用方保证 [issues] 非空 */
@Composable
fun ScheduleHealthCard(
    issues: List<ScheduleHealthIssue>,
    backend: RemoteBackend,
    onFix: (ScheduleHealthIssue) -> Unit,
    modifier: Modifier = Modifier,
) {
    MaaCard(modifier = modifier, title = stringResource(R.string.schedule_health_title)) {
        Column(verticalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.sm)) {
            issues.forEach { issue ->
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.sm),
                ) {
                    Column(
                        modifier = Modifier.weight(1f),
                        verticalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.xxs),
                    ) {
                        Text(text = issue.title(backend), style = MaterialTheme.typography.bodyMedium)
                        Text(
                            text = issue.description(),
                            style = MaterialTheme.typography.bodySmall,
                            color = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                        if (issue == ScheduleHealthIssue.BATTERY) {
                            oemPowerHint()?.let {
                                Text(
                                    text = it,
                                    style = MaterialTheme.typography.bodySmall,
                                    color = MaterialTheme.colorScheme.tertiary,
                                )
                            }
                        }
                    }
                    TextButton(onClick = { onFix(issue) }) {
                        Text(
                            stringResource(
                                if (issue == ScheduleHealthIssue.WAKE_DAEMON) {
                                    R.string.schedule_health_view
                                } else {
                                    R.string.schedule_health_fix
                                },
                            ),
                        )
                    }
                }
            }
        }
    }
}

/** 存枚举名：改名或删项后旧名直接丢掉，不至于恢复时崩 */
private val VisitedSaver = listSaver<Set<ScheduleHealthIssue>, String>(
    save = { visited -> visited.map { it.name } },
    restore = { names ->
        names.mapNotNullTo(mutableSetOf()) { name -> ScheduleHealthIssue.entries.firstOrNull { it.name == name } }
    },
)

/**
 * 保存后的逐项引导：一次只摆一项，点「去设置」就翻到下一项
 *
 * 去了系统页不一定授成，但同一项回来再弹一遍只会让人原地打转；没授成的仍留在健康卡上。
 * [pending] 跟着环境现算，授好的项自己消失；全部走完或用户点「稍后」即收起
 */
@Composable
fun ScheduleSetupWizard(
    pending: List<ScheduleHealthIssue>,
    backend: RemoteBackend,
    onFix: (ScheduleHealthIssue) -> Unit,
    onDismiss: () -> Unit,
) {
    // VM 的引导标记活得比组合长：重建或页面移出组合后 visited 清空，走过的项就会再绕一圈
    var visited by rememberSaveable(stateSaver = VisitedSaver) {
        mutableStateOf(emptySet<ScheduleHealthIssue>())
    }
    val current = pending.firstOrNull { it !in visited }
    // 逐项走完、或者全都授好了：收起并摘掉 VM 的标记，免得日后哪项权限掉了它又凭空弹出来
    LaunchedEffect(current == null) {
        if (current == null) {
            visited = emptySet()
            onDismiss()
        }
    }
    current ?: return
    val oemHint = oemPowerHint().takeIf { current == ScheduleHealthIssue.BATTERY }
    MaaPromptDialog(
        title = current.title(backend),
        message = listOfNotNull(current.description(), oemHint).joinToString("\n\n"),
        icon = Icons.Outlined.Schedule,
        confirmText = stringResource(R.string.schedule_go_to_settings),
        onConfirm = {
            visited = visited + current
            onFix(current)
        },
        dismissText = stringResource(R.string.common_later),
        onDismissRequest = {
            visited = emptySet()
            onDismiss()
        },
        dismissOnOutsideClick = true,
    )
}

/**
 * 国产 ROM 的自启动询问：系统查不到它开没开，只在刚保存规则、权限引导走完后问一句
 *
 * 「不再提醒」给已经配好的用户一个永久出口，否则每存一次规则都要挨一遍
 */
@Composable
fun ScheduleAutoStartPrompt(
    target: AutoStartTarget,
    onDismiss: (neverRemind: Boolean) -> Unit,
) {
    val context = LocalContext.current
    MaaPromptDialog(
        title = stringResource(R.string.schedule_auto_start_title),
        message = stringResource(
            if (target is AutoStartTarget.AppDetails) {
                R.string.schedule_auto_start_message_fallback
            } else {
                R.string.schedule_auto_start_message
            },
        ),
        icon = Icons.Outlined.Schedule,
        confirmText = stringResource(R.string.schedule_go_to_settings),
        onConfirm = {
            AutoStartHelper.open(context, target)
            onDismiss(false)
        },
        neutralText = stringResource(R.string.schedule_auto_start_dont_remind),
        onNeutralClick = { onDismiss(true) },
        dismissText = stringResource(R.string.common_later),
        onDismissRequest = { onDismiss(false) },
        dismissOnOutsideClick = true,
    )
}

/**
 * OriginOS / ColorOS / MagicOS 定时唤醒守护进程提示：可当场开启或选择不再提醒
 */
@Composable
fun ScheduleWakeDaemonPrompt(
    onEnable: () -> Unit,
    onDontRemind: () -> Unit,
    onDismiss: () -> Unit,
) {
    MaaPromptDialog(
        title = stringResource(R.string.lab_schedule_wake_daemon_title),
        message = stringResource(R.string.schedule_wake_daemon_dialog_message),
        icon = Icons.Outlined.Schedule,
        confirmText = stringResource(R.string.schedule_wake_daemon_enable),
        onConfirm = {
            onEnable()
            onDismiss()
        },
        neutralText = stringResource(R.string.schedule_auto_start_dont_remind),
        onNeutralClick = {
            onDontRemind()
            onDismiss()
        },
        dismissText = stringResource(R.string.common_later),
        onDismissRequest = onDismiss,
        dismissOnOutsideClick = true,
    )
}
