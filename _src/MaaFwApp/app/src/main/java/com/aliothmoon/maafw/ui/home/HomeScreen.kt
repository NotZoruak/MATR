package com.aliothmoon.maafw.ui.home

import com.aliothmoon.maafw.settings.search.SettingAnchors
import com.aliothmoon.maafw.ui.settings.search.SettingSearchTarget
import com.aliothmoon.maafw.ui.settings.search.anchorRevealToken
import androidx.annotation.StringRes
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.Build
import androidx.compose.material.icons.outlined.Link
import androidx.compose.material.icons.outlined.LinkOff
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.LocalContentColor
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.TopAppBarDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.draw.clip
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import com.aliothmoon.maafw.BuildConfig
import com.aliothmoon.maafw.MaaDispatchers
import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.domain.DiagnosticSeverity
import com.aliothmoon.maafw.domain.OverlayControlMode
import com.aliothmoon.maafw.domain.RemoteBackend
import com.aliothmoon.maafw.domain.ResolvedEnvironment
import com.aliothmoon.maafw.domain.RunMode
import com.aliothmoon.maafw.privileged.SystemPermission
import com.aliothmoon.maafw.project.ProjectState
import com.aliothmoon.maafw.privileged.PrivilegedServiceState
import com.aliothmoon.maafw.schedule.AutoStartHelper
import com.aliothmoon.maafw.schedule.AutoStartTarget
import com.aliothmoon.maafw.schedule.OemPowerHints
import com.aliothmoon.maafw.session.ServiceStatus
import com.aliothmoon.maafw.session.SessionIntent
import com.aliothmoon.maafw.session.StatusTone
import com.aliothmoon.maafw.ui.components.MaaPromptDialog
import kotlinx.coroutines.withContext
import com.aliothmoon.maafw.runner.screenSize
import com.aliothmoon.maafw.session.SessionUiState
import com.aliothmoon.maafw.i18n.asString
import com.aliothmoon.maafw.ui.i18n.diagnosticsSummaryUiText
import com.aliothmoon.maafw.theme.MaaDesignTokens
import com.aliothmoon.maafw.theme.MaaIcons
import com.aliothmoon.maafw.ui.components.MaaButton
import com.aliothmoon.maafw.ui.components.MaaOutlinedButton
import com.aliothmoon.maafw.ui.components.MaaSemanticOutlinedButton
import com.aliothmoon.maafw.ui.components.LocalCardRowBleed
import com.aliothmoon.maafw.ui.components.MaaCard
import com.aliothmoon.maafw.ui.components.cardRowClickable
import com.aliothmoon.maafw.ui.components.MaaDiagnosticList
import com.aliothmoon.maafw.ui.components.MaaInfoRow
import com.aliothmoon.maafw.ui.components.MaaLabeledControlRow
import com.aliothmoon.maafw.ui.components.MaaSingleChoiceFlow
import com.aliothmoon.maafw.ui.components.MaaSwitch
import com.aliothmoon.maafw.settings.SettingsIntent
import com.aliothmoon.maafw.settings.UpdatePanelState
import com.aliothmoon.maafw.ui.components.maaClickable

/**
 * 首页版面对齐 MaaMeow：概览（含更新区块）-> 资源 -> 运行模式 -> 权限 -> 服务入口 -> 诊断
 * 资源选择、运行模式与更新源/渠道从设置页迁来，避免与任务页重复；
 * 启动自检与自动下载开关仍在设置页
 */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun HomeScreen(
    state: SessionUiState,
    onIntent: (SessionIntent) -> Unit,
    update: UpdatePanelState,
    onSettingsIntent: (SettingsIntent) -> Unit,
    modifier: Modifier = Modifier,
) {
    // 取 app 标签（profile 的 app.label）而非 PI 的 name：后者是 PI 自己的标识符，不是对外呈现的名字
    val context = LocalContext.current
    val appLabel = remember(context) {
        context.applicationInfo.loadLabel(context.packageManager).toString()
    }
    // 标题钉在顶部不随内容滚动
    Column(modifier = modifier.fillMaxSize()) {
        TopAppBar(
            title = {
                Text(
                    text = appLabel,
                    style = MaterialTheme.typography.headlineMedium,
                    fontWeight = FontWeight.SemiBold,
                )
            },
            // AppRoot 的 Scaffold 已吃掉状态栏顶部 inset，这里不能再加一次
            windowInsets = WindowInsets(0, 0, 0, 0),
            colors = TopAppBarDefaults.topAppBarColors(
                containerColor = MaterialTheme.colorScheme.background,
                titleContentColor = MaterialTheme.colorScheme.onBackground,
                actionIconContentColor = MaterialTheme.colorScheme.primary,
            ),
        )
        Column(
            modifier = Modifier
                .weight(1f)
                .fillMaxWidth()
                .verticalScroll(rememberScrollState())
                .padding(
                    start = MaaDesignTokens.Spacing.lg,
                    end = MaaDesignTokens.Spacing.lg,
                    top = MaaDesignTokens.Spacing.sm,
                    bottom = MaaDesignTokens.Spacing.lg,
                ),
            verticalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.md),
        ) {
            OverviewCard(state, update, onSettingsIntent)
            SettingSearchTarget(SettingAnchors.RESOURCE) { ResourceCard(state, onIntent) }
            // 出不出卡得在锚点外判断：锚点的 Box 里空着也占一份 spacedBy 间距
            state.environment?.takeIf { it.controllerCandidates.size >= 2 }?.let { environment ->
                SettingSearchTarget(SettingAnchors.CONTROLLER) { ControllerCard(environment, state, onIntent) }
            }
            RunModeCard(state, onIntent)
            SettingSearchTarget(SettingAnchors.PERMISSIONS) { PermissionCard(state, onIntent) }
            ServiceActionButtons(state, onIntent)
            ProjectDiagnosticsCard(state)
        }
    }
}

@Composable
private fun OverviewCard(
    state: SessionUiState,
    update: UpdatePanelState,
    onSettingsIntent: (SettingsIntent) -> Unit,
) {
    // 分辨率展示用设备真实屏幕尺寸（Misc.getScreenSize），与前后台 / 虚拟屏偏好无关
    val context = LocalContext.current
    val screen = remember(context) { screenSize(context) }
    MaaCard(title = stringResource(R.string.home_overview)) {
        MaaInfoRow(
            stringResource(R.string.home_display_resolution),
            "${screen.width} × ${screen.height}",
        )
        MaaInfoRow(stringResource(R.string.settings_version), BuildConfig.VERSION_NAME)
        MaaLabeledControlRow(
            label = stringResource(R.string.home_service_status),
            labelStyle = MaterialTheme.typography.bodyMedium,
            labelColor = MaterialTheme.colorScheme.onSurface,
            trailing = { ServiceStatusIndicator(status = state.serviceStatus) },
        )
        UpdateSection(update, onSettingsIntent)
    }
}

/**
 * 状态点 + 文案 + 忙时转圈
 *
 * 语气到颜色的映射只此一处；`StatusTone.Warning` 在 M3 里没有对应槽位，
 * 用 tertiary 而不是自造颜色——深色主题下自造色多半会撞背景
 */
@Composable
private fun ServiceStatusIndicator(status: ServiceStatus) {
    val color = when (status.tone) {
        StatusTone.Primary -> MaterialTheme.colorScheme.primary
        StatusTone.Warning -> MaterialTheme.colorScheme.tertiary
        StatusTone.Error -> MaterialTheme.colorScheme.error
        StatusTone.Neutral -> MaterialTheme.colorScheme.onSurfaceVariant
    }
    Row(
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.xs),
    ) {
        Box(
            modifier = Modifier
                .size(MaaDesignTokens.IconSize.dotMd)
                .clip(CircleShape)
                .background(color),
        )
        Text(
            text = status.text.asString(),
            style = MaterialTheme.typography.bodyMedium,
            color = color,
        )
        if (status.busy) {
            CircularProgressIndicator(
                modifier = Modifier.size(MaaDesignTokens.IconSize.xs),
                strokeWidth = MaaDesignTokens.Border.marker,
                color = color,
            )
        }
    }
}


@Composable
private fun PermissionCard(state: SessionUiState, onIntent: (SessionIntent) -> Unit) {
    var expanded by remember { mutableStateOf(false) }
    val access = state.remoteAccess
    // 特权进程在线时这几项都能就地代授，按钮文案跟着换：点下去不跳系统页
    val requestText = stringResource(
        if (state.privilegedServiceConnected) {
            R.string.permission_quick_grant
        } else {
            R.string.permission_request
        },
    )
    val context = LocalContext.current
    val oemPowerHint = remember { OemPowerHints.current() }
    var showOemPowerDialog by remember { mutableStateOf(false) }
    var oemAutoStart by remember { mutableStateOf<AutoStartTarget.Oem?>(null) }
    LaunchedEffect(showOemPowerDialog) {
        if (showOemPowerDialog && oemAutoStart == null) {
            oemAutoStart = withContext(MaaDispatchers.IO) {
                AutoStartHelper.resolveTarget(context) as? AutoStartTarget.Oem
            }
        }
    }
    MaaCard(title = stringResource(R.string.permission_section)) {
        PermissionRow(
            label = access.configuredBackend.display,
            granted = state.remoteAccessGranted,
            loading = state.remoteAccessGranting,
            onRequest = { onIntent(SessionIntent.RequestRemoteAccess) },
        )

        ExpandToggle(expanded = expanded, onToggle = { expanded = !expanded })

        AnimatedVisibility(visible = expanded) {
            // 行间不再另加间距：每行已经定高 32dp，再叠 8dp 会把五行拉得比卡片其余部分都松
            Column {
                PermissionRow(
                    label = stringResource(R.string.permission_overlay),
                    granted = state.systemPermissions.overlay,
                    requestText = requestText,
                    onRequest = {
                        onIntent(SessionIntent.RequestSystemPermission(SystemPermission.Overlay))
                    },
                )
                PermissionRow(
                    label = stringResource(R.string.permission_storage),
                    granted = state.systemPermissions.storage,
                    requestText = requestText,
                    onRequest = {
                        onIntent(SessionIntent.RequestSystemPermission(SystemPermission.Storage))
                    },
                )
                PermissionRow(
                    label = stringResource(R.string.permission_battery),
                    granted = state.systemPermissions.batteryWhitelist,
                    grantedText = stringResource(R.string.permission_battery_added),
                    requestText = requestText,
                    extraActionText = oemPowerHint?.let { stringResource(R.string.home_permission_oem_settings) },
                    onExtraAction = oemPowerHint?.let { { showOemPowerDialog = true } },
                    onRequest = {
                        onIntent(
                            SessionIntent.RequestSystemPermission(SystemPermission.BatteryWhitelist),
                        )
                    },
                )
                PermissionRow(
                    label = stringResource(R.string.permission_accessibility),
                    granted = state.systemPermissions.accessibility,
                    requestText = requestText,
                    onRequest = {
                        onIntent(SessionIntent.RequestSystemPermission(SystemPermission.Accessibility))
                    },
                )
                PermissionRow(
                    label = stringResource(R.string.permission_notification),
                    granted = state.systemPermissions.notification,
                    requestText = requestText,
                    onRequest = {
                        onIntent(SessionIntent.RequestSystemPermission(SystemPermission.Notification))
                    },
                )
                Text(
                    text = stringResource(R.string.permission_keepalive_hint),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                    modifier = Modifier.padding(top = MaaDesignTokens.Spacing.sm),
                )
            }
        }
    }

    if (showOemPowerDialog && oemPowerHint != null) {
        MaaPromptDialog(
            title = stringResource(R.string.home_permission_oem_dialog_title),
            message = stringResource(oemPowerHint.stringRes),
            icon = Icons.Outlined.Build,
            confirmText = stringResource(R.string.home_permission_oem_app_details),
            onConfirm = {
                AutoStartHelper.open(context, AutoStartTarget.AppDetails)
                showOemPowerDialog = false
            },
            neutralText = oemAutoStart?.let { stringResource(R.string.home_permission_oem_autostart) },
            onNeutralClick = {
                oemAutoStart?.let { AutoStartHelper.open(context, it) }
                showOemPowerDialog = false
            },
            dismissText = stringResource(R.string.common_close),
            onDismissRequest = { showOemPowerDialog = false },
            dismissOnOutsideClick = true,
        )
    }
}

@Composable
private fun PermissionRow(
    label: String,
    granted: Boolean,
    onRequest: () -> Unit,
    loading: Boolean = false,
    grantedText: String = stringResource(R.string.permission_granted),
    requestText: String = stringResource(R.string.permission_request),
    extraActionText: String? = null,
    onExtraAction: (() -> Unit)? = null,
) {
    MaaLabeledControlRow(
        modifier = Modifier.height(MaaDesignTokens.RowHeight.compact),
        label = label,
        labelStyle = MaterialTheme.typography.bodyMedium,
        trailing = {
            Row(
                horizontalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.xxs),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                if (extraActionText != null && onExtraAction != null) {
                    TextButton(
                        onClick = onExtraAction,
                        modifier = Modifier.height(MaaDesignTokens.RowHeight.compact),
                        contentPadding = PaddingValues(horizontal = MaaDesignTokens.Spacing.sm),
                    ) {
                        Text(extraActionText)
                    }
                }
                TextButton(
                    onClick = onRequest,
                    enabled = !granted && !loading,
                    modifier = Modifier.height(MaaDesignTokens.RowHeight.compact),
                    contentPadding = PaddingValues(horizontal = MaaDesignTokens.Spacing.sm),
                    // 已授权是状态而不是「不可用」，禁用态仍按主色显示
                    colors = ButtonDefaults.textButtonColors(
                        disabledContentColor = MaterialTheme.colorScheme.primary,
                    ),
                ) {
                    if (loading) {
                        CircularProgressIndicator(
                            modifier = Modifier.size(MaaDesignTokens.IconSize.md),
                            strokeWidth = MaaDesignTokens.Border.marker,
                        )
                    } else {
                        Text(if (granted) grantedText else requestText)
                    }
                }
            }
        },
    )
}

@Composable
private fun ExpandToggle(
    expanded: Boolean,
    onToggle: () -> Unit,
    @StringRes expandLabel: Int = R.string.permission_expand,
    @StringRes collapseLabel: Int = R.string.permission_collapse,
) {
    val tint = MaterialTheme.colorScheme.onSurfaceVariant
    Row(
        modifier = Modifier
            .fillMaxWidth()
            .cardRowClickable(LocalCardRowBleed.current, onClick = onToggle)
            .padding(vertical = MaaDesignTokens.Spacing.xs),
        horizontalArrangement = Arrangement.Center,
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Text(
            text = stringResource(if (expanded) collapseLabel else expandLabel),
            style = MaterialTheme.typography.bodySmall,
            color = tint,
        )
        Icon(
            imageVector = if (expanded) MaaIcons.ChevronUp else MaaIcons.ChevronDown,
            contentDescription = null,
            tint = tint,
            modifier = Modifier.size(MaaDesignTokens.IconSize.sm),
        )
    }
}

/** 服务入口；启动/停止特权服务的开关还没做（见 TODO） */
@Composable
private fun ServiceActionButtons(state: SessionUiState, onIntent: (SessionIntent) -> Unit) {
    Column(verticalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.md)) {
        val connected = state.privilegedServiceConnected
        // 连接中图标位换转圈；颜色跟 LocalContentColor 才能吃到禁用态透明度
        val connecting = state.privilegedService == PrivilegedServiceState.Connecting
        // 对齐 MaaMeow：描边跟内容同语义色，不用默认灰描边；断开是破坏性动作压一档透明度
        val semantic = if (connected) MaterialTheme.colorScheme.error else MaterialTheme.colorScheme.primary
        MaaSemanticOutlinedButton(
            onClick = { onIntent(SessionIntent.TogglePrivilegedService) },
            // 连接中不给点：这时候再发一次 bind 只会把状态搅乱
            enabled = !connecting,
            semantic = semantic,
            contentAlpha = if (connected) 0.82f else 1f,
            borderAlpha = if (connected) 0.45f else 0.55f,
            modifier = Modifier
                .fillMaxWidth()
                .height(MaaDesignTokens.ButtonHeight.prominent),
        ) {
            if (connecting) {
                CircularProgressIndicator(
                    modifier = Modifier.size(MaaDesignTokens.IconSize.md),
                    strokeWidth = MaaDesignTokens.Border.marker,
                    color = LocalContentColor.current,
                )
            } else {
                Icon(
                    imageVector = if (connected) Icons.Outlined.LinkOff else Icons.Outlined.Link,
                    contentDescription = null,
                    modifier = Modifier.size(MaaDesignTokens.IconSize.md),
                )
            }
            Box(Modifier.size(MaaDesignTokens.Spacing.sm))
            Text(
                stringResource(
                    if (connected) R.string.home_service_disconnect else R.string.home_service_connect,
                ),
                style = MaterialTheme.typography.bodyLarge,
                fontWeight = FontWeight.Medium,
            )
        }
        if (state.remoteAccess.configuredBackend == RemoteBackend.SHIZUKU) {
            MaaSemanticOutlinedButton(
                onClick = { onIntent(SessionIntent.OpenShizuku) },
                semantic = MaterialTheme.colorScheme.secondary,
                contentAlpha = 1f,
                borderAlpha = 0.55f,
                modifier = Modifier
                    .fillMaxWidth()
                    .height(MaaDesignTokens.ButtonHeight.prominent),
            ) {
                Icon(
                    imageVector = Icons.Outlined.Build,
                    contentDescription = null,
                    modifier = Modifier.size(MaaDesignTokens.IconSize.md),
                )
                Box(Modifier.size(MaaDesignTokens.Spacing.sm))
                Text(
                    stringResource(R.string.permission_open_shizuku),
                    style = MaterialTheme.typography.bodyLarge,
                    fontWeight = FontWeight.Medium,
                )
            }
        }
    }
}

/** 项目加载失败或有诊断时才出现；正常态不占版面 */
@Composable
private fun ProjectDiagnosticsCard(state: SessionUiState) {
    val project = state.projectState
    val diagnostics = state.visibleDiagnostics
    if (project is ProjectState.Ready && diagnostics.isEmpty()) return
    MaaCard(title = stringResource(R.string.home_project)) {
        when (project) {
            is ProjectState.Loading -> Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.md),
            ) {
                CircularProgressIndicator(modifier = Modifier.padding(MaaDesignTokens.Spacing.xs))
                Text(
                    stringResource(R.string.home_project_loading),
                    style = MaterialTheme.typography.bodyMedium
                )
            }

            is ProjectState.Error -> {
                Text(
                    text = stringResource(R.string.home_project_load_failed),
                    style = MaterialTheme.typography.bodyLarge,
                    color = MaterialTheme.colorScheme.error,
                )
                MaaDiagnosticList(project.diagnostics.take(5))
            }

            is ProjectState.Ready -> {
                var expanded by remember { mutableStateOf(false) }
                val errors = diagnostics.count { it.severity == DiagnosticSeverity.Error }
                Text(
                    text = diagnosticsSummaryUiText(diagnostics.size, errors).asString(),
                    style = MaterialTheme.typography.bodySmall,
                    color = if (errors > 0) {
                        MaterialTheme.colorScheme.error
                    } else {
                        MaterialTheme.colorScheme.onSurfaceVariant
                    },
                )
                // 摘要只有条数，哪条出了问题得点开看；默认收起，免得几十条把首页撑长
                ExpandToggle(
                    expanded = expanded,
                    onToggle = { expanded = !expanded },
                    expandLabel = R.string.home_diagnostics_expand,
                    collapseLabel = R.string.home_diagnostics_collapse,
                )
                AnimatedVisibility(visible = expanded) {
                    MaaDiagnosticList(diagnostics, showSeverity = true)
                }
            }
        }
    }
}

@Composable
private fun RunModeCard(state: SessionUiState, onIntent: (SessionIntent) -> Unit) {
    // 单行：左 "运行模式"，右 当前模式名 + 开关（对齐 MaaMeow）
    if (BuildConfig.MAFW_FOREGROUND_ALLOWED) {
        SettingSearchTarget(SettingAnchors.RUN_MODE) { RunModeSwitchCard(state, onIntent) }
    }
    // 这两张卡只有前台用得上；后台模式在自己建的虚拟屏上跑，主屏尺寸与控制层都不相干
    if (state.runMode == RunMode.FOREGROUND) {
        SettingSearchTarget(SettingAnchors.FOREGROUND_RESOLUTION) { ForegroundResolutionCard(onIntent) }
        SettingSearchTarget(SettingAnchors.OVERLAY_MODE) { OverlayModeCard(state, onIntent) }
    }
}

@Composable
private fun RunModeSwitchCard(state: SessionUiState, onIntent: (SessionIntent) -> Unit) {
    MaaCard {
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.SpaceBetween,
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Text(
                text = stringResource(R.string.settings_run_mode),
                style = MaterialTheme.typography.titleMedium,
            )
            Row(
                verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.sm),
            ) {
                Text(
                    text = stringResource(
                        if (state.runMode == RunMode.BACKGROUND) R.string.settings_run_mode_background
                        else R.string.settings_run_mode_foreground
                    ),
                    style = MaterialTheme.typography.bodyMedium,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
                MaaSwitch(
                    checked = state.runMode == RunMode.BACKGROUND,
                    enabled = !state.configurationLocked,
                    onCheckedChange = { background ->
                        onIntent(
                            SessionIntent.SetRunMode(
                                if (background) RunMode.BACKGROUND else RunMode.FOREGROUND
                            )
                        )
                    },
                )
            }
        }
    }
}

@Composable
private fun ForegroundResolutionCard(onIntent: (SessionIntent) -> Unit) {
    MaaCard(title = stringResource(R.string.foreground_resolution_title)) {
        Text(
            text = stringResource(R.string.foreground_resolution_hint),
            style = MaterialTheme.typography.bodySmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
        Row(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.sm),
        ) {
            MaaButton(
                onClick = { onIntent(SessionIntent.ApplyForegroundResolution) },
                modifier = Modifier.weight(1f),
            ) {
                Text(stringResource(R.string.foreground_resolution_apply), maxLines = 1)
            }
            MaaOutlinedButton(
                onClick = { onIntent(SessionIntent.ResetForegroundResolution) },
                modifier = Modifier.weight(1f),
            ) {
                Text(stringResource(R.string.foreground_resolution_reset), maxLines = 1)
            }
        }
    }
}

@Composable
private fun OverlayModeCard(state: SessionUiState, onIntent: (SessionIntent) -> Unit) {
    MaaCard(title = stringResource(R.string.settings_overlay_mode)) {
        MaaSingleChoiceFlow(
            options = listOf(
                OverlayControlMode.FLOAT_BALL to stringResource(R.string.settings_overlay_mode_ball),
                OverlayControlMode.ACCESSIBILITY to stringResource(R.string.settings_overlay_mode_accessibility),
            ),
            selected = state.overlayControlMode,
            enabled = !state.configurationLocked,
            onSelect = { onIntent(SessionIntent.SetOverlayControlMode(it)) },
        )
        Text(
            text = when (state.overlayControlMode) {
                OverlayControlMode.FLOAT_BALL -> stringResource(R.string.settings_overlay_mode_hint_ball)
                OverlayControlMode.ACCESSIBILITY ->
                    stringResource(R.string.settings_overlay_mode_hint_accessibility)
            },
            style = MaterialTheme.typography.bodySmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
        // 点了先过校验（后端 + 主屏比例），过了也只给一句「还没做好」
        MaaOutlinedButton(
            onClick = { onIntent(SessionIntent.ShowOverlay) },
            modifier = Modifier.fillMaxWidth(),
        ) {
            Text(stringResource(R.string.settings_overlay_show))
        }
    }
}

/**
 * controller 选择：PI 声明了不止一个 Adb controller 才出（如本地客户端与云游戏各一个），调用方判断；
 * 形态与 [ResourceCard] 一致
 */
@Composable
private fun ControllerCard(
    environment: ResolvedEnvironment,
    state: SessionUiState,
    onIntent: (SessionIntent) -> Unit,
) {
    MaaCard(
        title = stringResource(R.string.settings_controller),
        collapsible = true,
        initiallyExpanded = false,
        summary = environment.controller.label,
        // 默认收起：搜索落到这张卡时得先展开，否则只闪一下标题
        revealToken = anchorRevealToken(SettingAnchors.CONTROLLER),
    ) {
        MaaSingleChoiceFlow(
            options = environment.controllerCandidates.map { it.name to it.label },
            selected = environment.controller.name,
            enabled = !state.configurationLocked,
            onSelect = { onIntent(SessionIntent.SelectController(it)) },
        )
    }
}

/**
 * 资源选择：MaaSingleChoiceFlow（描边胶囊，与悬浮窗/主题等单选项一致）
 */
@Composable
private fun ResourceCard(state: SessionUiState, onIntent: (SessionIntent) -> Unit) {
    MaaCard(
        title = stringResource(R.string.settings_resource),
        collapsible = true,
        initiallyExpanded = false,
        summary = state.environment?.resource?.label,
        revealToken = anchorRevealToken(SettingAnchors.RESOURCE),
    ) {
        val environment = state.environment
        val candidates = environment?.resourceCandidates.orEmpty()
        if (candidates.isEmpty()) {
            Text(
                text = stringResource(R.string.settings_no_resources),
                style = MaterialTheme.typography.bodyMedium,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        } else {
            MaaSingleChoiceFlow(
                options = candidates.map { it.name to it.label },
                selected = environment?.resource?.name ?: "",
                enabled = !state.configurationLocked,
                onSelect = { onIntent(SessionIntent.SelectResource(it)) },
            )
        }
    }
}
