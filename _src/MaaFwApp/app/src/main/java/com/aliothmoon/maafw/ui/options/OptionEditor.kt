package com.aliothmoon.maafw.ui.options

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.foundation.clickable
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.foundation.layout.*
import androidx.compose.material3.Text
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.role
import androidx.compose.ui.unit.Dp
import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.domain.OptionCaseState
import com.aliothmoon.maafw.domain.OptionEditorState
import com.aliothmoon.maafw.domain.OptionKind
import com.aliothmoon.maafw.domain.OptionValue
import com.aliothmoon.maafw.domain.standardSwitchCases
import com.aliothmoon.maafw.domain.validateInputCandidate
import com.aliothmoon.maafw.i18n.asString
import com.aliothmoon.maafw.theme.MaaDesignTokens
import com.aliothmoon.maafw.ui.settings.search.SettingSearchTarget
import com.aliothmoon.maafw.ui.components.MaaCard
import com.aliothmoon.maafw.ui.components.MaaChoiceChip
import com.aliothmoon.maafw.ui.components.MaaSwitch
import com.aliothmoon.maafw.ui.components.MaaMarkdown
import com.aliothmoon.maafw.ui.components.MaaPiIcon
import com.aliothmoon.maafw.ui.components.MaaExpandChevron
import com.aliothmoon.maafw.ui.components.MaaLabeledControlRow
import com.aliothmoon.maafw.ui.components.CardCollapse
import com.aliothmoon.maafw.ui.components.CardExpand
import com.aliothmoon.maafw.ui.components.cardRowClickable
import com.aliothmoon.maafw.ui.components.LocalCardRowBleed
import com.aliothmoon.maafw.ui.components.textFieldHeightCap

private val DAILY_REWARD_OPTIONS = setOf(
    "DT_领取日常奖励",
    "DT_领取月常奖励",
    "DT_领取主线奖励",
    "DT_领取活动奖励",
)

internal sealed interface OptionDisplayEntry {
    data class Single(val option: OptionEditorState) : OptionDisplayEntry
    data class DailyRewards(val options: List<OptionEditorState>) : OptionDisplayEntry
}

/**
 * 四个奖励类型在协议里分别是单 case 多选，界面层合并为一组直接可点的多选块，
 * 不再逐项显示「奖励类型 + 开启」。
 */
internal fun List<OptionEditorState>.optionDisplayEntries(): List<OptionDisplayEntry> {
    val rewards = filter {
        it.kind == OptionKind.Checkbox && it.cases.size == 1 && it.name in DAILY_REWARD_OPTIONS
    }
    if (rewards.isEmpty()) return map { OptionDisplayEntry.Single(it) }

    val rewardNames = rewards.mapTo(mutableSetOf()) { it.name }
    val firstReward = indexOfFirst { it.name in rewardNames }
    return buildList<OptionDisplayEntry> {
        for ((index, option) in this@optionDisplayEntries.withIndex()) {
            if (index == firstReward) add(OptionDisplayEntry.DailyRewards(rewards))
            if (option.name !in rewardNames) add(OptionDisplayEntry.Single(option))
        }
    }
}

/**
 * 按 OptionEditorState 树渲染；子 option 与父共用 task 级 value map
 * carded：顶层各包白卡；缩进/字号见 docs/design-system.md §5.1
 */
@Composable
fun OptionEditorList(
    options: List<OptionEditorState>,
    locked: Boolean,
    onSetOption: (String, OptionValue) -> Unit,
    modifier: Modifier = Modifier,
    carded: Boolean = true,
    /** 设置搜索的锚点；只给顶层选项，子选项要父选项选到某支才出现，定位不到 */
    searchAnchor: ((OptionEditorState) -> String)? = null,
) {
    Column(
        modifier = modifier.fillMaxWidth(),
        verticalArrangement = Arrangement.spacedBy(
            MaaDesignTokens.Spacing.xs,
        ),
    ) {
        options.activityDisplayOrder().optionDisplayEntries().forEach { entry ->
            when (entry) {
                is OptionDisplayEntry.DailyRewards -> {
                    val content: @Composable () -> Unit = {
                        DailyRewardChoices(entry.options, locked, onSetOption)
                    }
                    if (carded) {
                        MaaCard(contentPadding = PaddingValues(horizontal = 12.dp, vertical = 6.dp)) {
                            content()
                        }
                    } else {
                        Column(Modifier.fillMaxWidth()) { content() }
                    }
                }

                is OptionDisplayEntry.Single -> {
                    val option = entry.option
                    val sections = options.rosterSections(option)
                    if (sections.isNotEmpty() && sections.first() != option) return@forEach
                    val editor: @Composable () -> Unit = {
                        OptionWithHelp(option) {
                            when {
                                sections.isNotEmpty() -> Roster(option, locked, false, onSetOption, sections)
                                option.compactEditor() -> MatrOption(option, locked, false, onSetOption)
                                else -> OptionEditorItem(option, locked, onSetOption)
                            }
                        }
                        OptionChildren(option, locked, onSetOption)
                    }
                    val item: @Composable () -> Unit = {
                        if (carded) MaaCard(contentPadding = PaddingValues(horizontal = 12.dp, vertical = 6.dp)) {
                            editor()
                        } else {
                            // 搜索定位容器使用叠放布局，主选项和下级选项必须一起纵向排列。
                            Column(
                                modifier = Modifier.fillMaxWidth(),
                                verticalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.xs),
                            ) { editor() }
                        }
                    }
                    if (searchAnchor != null && option.depth == 0) {
                        SettingSearchTarget(searchAnchor(option)) { item() }
                    } else {
                        item()
                    }
                }
            }
        }
    }
}

private val LocalOptionDepth = androidx.compose.runtime.compositionLocalOf { 0 }
private val LocalOptionHelp = androidx.compose.runtime.compositionLocalOf<(@Composable () -> Unit)?> { null }

// 标题占用剩余空间，文字按实际宽度排版，让问号紧跟文字并为右侧控件留位。
@Composable
internal fun OptionTitle(modifier: Modifier = Modifier, label: @Composable () -> Unit) {
    Row(modifier, verticalAlignment = Alignment.CenterVertically) {
        Box(Modifier.weight(1f, fill = false)) {
            androidx.compose.material3.ProvideTextStyle(optionLabelStyle(LocalOptionDepth.current)) { label() }
        }
        LocalOptionHelp.current?.invoke()
    }
}

@Composable
internal fun OptionWithHelp(option: OptionEditorState, overlay: Boolean = false, content: @Composable () -> Unit) {
    val description = option.description?.takeIf { it.isNotBlank() }
    var open by remember(option.name, description) { mutableStateOf(false) }
    val help: @Composable () -> Unit = {
        Box(Modifier.size(32.dp).semantics { contentDescription = option.label + "说明" }
            .clickable { open = !open }, contentAlignment = Alignment.Center) {
            androidx.compose.material3.Surface(shape = androidx.compose.foundation.shape.CircleShape,
                color = MaterialTheme.colorScheme.primaryContainer,
                contentColor = MaterialTheme.colorScheme.onPrimaryContainer) {
                Box(Modifier.size(20.dp), contentAlignment = Alignment.Center) {
                    Text("?", style = MaterialTheme.typography.labelLarge)
                }
            }
        }
    }
    androidx.compose.runtime.CompositionLocalProvider(
        LocalOptionDepth provides option.depth,
        LocalOptionHelp provides if (description == null) null else help,
    ) {
        Column(Modifier.fillMaxWidth()) { content() }
    }
    if (open && description != null) {
        val panel: @Composable () -> Unit = {
            androidx.compose.material3.Surface(Modifier.fillMaxWidth().clickable { open = false },
                shape = MaterialTheme.shapes.large, color = MaterialTheme.colorScheme.surfaceContainerHigh) {
                Column(Modifier.heightIn(max = 360.dp).verticalScroll(rememberScrollState()).padding(20.dp),
                    verticalArrangement = Arrangement.spacedBy(10.dp)) {
                    Text(option.label, style = MaterialTheme.typography.titleMedium)
                    MaaMarkdown(text = description)
                }
            }
        }
        // 悬浮窗复用当前窗口，避免在服务上下文创建应用对话框。
        if (overlay) panel() else androidx.compose.ui.window.Dialog(onDismissRequest = { open = false }) { panel() }
    }
}

@Composable
private fun OptionEditorItem(
    option: OptionEditorState,
    locked: Boolean,
    onSetOption: (String, OptionValue) -> Unit,
) {
    Column(
        modifier = Modifier.fillMaxWidth(),
        verticalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.xs),
    ) {
        when (option.kind) {
            OptionKind.Select -> SelectEditor(option, locked, onSetOption)
            OptionKind.Switch -> SwitchEditor(option, locked, onSetOption)
            OptionKind.Checkbox -> CheckboxEditor(option, locked, onSetOption)
            OptionKind.Input -> InputEditor(option, locked, onSetOption)
        }
    }
}

@Composable
private fun OptionChildren(
    option: OptionEditorState,
    locked: Boolean,
    onSetOption: (String, OptionValue) -> Unit,
) {
    val children = option.activeCases.flatMap { it.children }
    if (children.isNotEmpty() && !option.hasInlineRoster()) {
        OptionEditorList(
            options = children,
            carded = false,
            locked = locked,
            onSetOption = onSetOption,
            modifier = Modifier.padding(start = MaaDesignTokens.Spacing.sm),
        )
    }
}

@Composable
private fun optionLabelStyle(depth: Int) =
    if (depth == 0) MaterialTheme.typography.bodyLarge else MaterialTheme.typography.bodyMedium

private fun optionIconSize(depth: Int): Dp =
    if (depth <= 2) MaaDesignTokens.IconSize.sm else MaaDesignTokens.IconSize.xs

@Composable
private fun OptionLabelRow(option: OptionEditorState) {
    Row(
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.xs),
    ) {
        MaaPiIcon(option.icon, optionIconSize(option.depth), null)
        OptionTitle {
            Text(option.label)
        }
    }
}

@Composable
private fun SelectEditor(
    option: OptionEditorState,
    locked: Boolean,
    onSetOption: (String, OptionValue) -> Unit,
) {
    Column(verticalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.xs)) {
        OptionLabelRow(option)
        ChoiceChipFlow(option, locked, onSetOption)
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun ChoiceChipFlow(
    option: OptionEditorState,
    locked: Boolean,
    onSetOption: (String, OptionValue) -> Unit,
) {
    FlowRow(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.xs),
        verticalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.xs),
    ) {
        option.cases.forEach { case ->
            MaaChoiceChip(
                label = case.label,
                selected = case.active,
                enabled = !locked,
                leading = case.icon?.let { { MaaPiIcon(it, MaaDesignTokens.IconSize.xs, null) } },
                onClick = { onSetOption(option.name, OptionValue.SingleCase(case.name)) },
            )
        }
    }
}

@Composable
private fun OptionSwitch(
    option: OptionEditorState,
    cases: Pair<OptionCaseState, OptionCaseState>,
    locked: Boolean,
    onSetOption: (String, OptionValue) -> Unit,
) {
    val (onCase, offCase) = cases
    MaaSwitch(
        checked = option.activeCases.firstOrNull()?.name == onCase.name,
        onCheckedChange = { checked ->
            onSetOption(
                option.name,
                OptionValue.SingleCase(if (checked) onCase.name else offCase.name),
            )
        },
        enabled = !locked,
    )
}

// 掉落名单仍由开关控制，展开后在同一行显示选择器。
private fun OptionEditorState.hasInlineRoster(): Boolean =
    name == "刀剑掉落播报" && activeCases.any { it.children.isNotEmpty() }

@Composable
private fun SwitchEditor(
    option: OptionEditorState,
    locked: Boolean,
    onSetOption: (String, OptionValue) -> Unit,
) {
    val cases = option.standardSwitchCases()
    if (cases == null) {
        SelectEditor(option, locked, onSetOption)
        return
    }
    Row(Modifier.fillMaxWidth().heightIn(min = 48.dp), verticalAlignment = Alignment.CenterVertically) {
        option.icon?.let { MaaPiIcon(it, optionIconSize(option.depth), null) }
        if (option.hasInlineRoster()) {
            val entries = option.activeCases.flatMap { it.children }
            Column(Modifier.weight(1f).padding(end = 8.dp)) {
                Roster(entries.first(), locked, false, onSetOption, entries, option.label)
            }
        } else {
            OptionTitle(Modifier.weight(1f)) { Text(option.label) }
        }
        OptionSwitch(option, cases, locked, onSetOption)
    }
}

@Composable
private fun CheckboxEditor(
    option: OptionEditorState,
    locked: Boolean,
    onSetOption: (String, OptionValue) -> Unit,
) {
    Column(verticalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.xs)) {
        OptionLabelRow(option)
        CheckboxCases(option, locked, onSetOption)
    }
}

/**
 * 四个奖励类型各自仍写入原来的独立选项，界面合并为同一组 MaaChoiceChip 多选按钮。
 */
@OptIn(ExperimentalLayoutApi::class)
@Composable
internal fun DailyRewardChoices(
    options: List<OptionEditorState>,
    locked: Boolean,
    onSetOption: (String, OptionValue) -> Unit,
) {
    FlowRow(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.xs),
        verticalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.xs),
    ) {
        options.forEach { option ->
            val case = option.cases.single()
            val activeNames = option.activeCases.map { it.name }
            val enabled = !locked && option.canToggle(case) &&
                (!case.active || activeNames.size > option.minCount)
            MaaChoiceChip(
                label = option.label,
                selected = case.active,
                enabled = enabled,
                role = Role.Checkbox,
                onClick = {
                    val updated = if (case.active) activeNames - case.name else activeNames + case.name
                    onSetOption(option.name, OptionValue.MultipleCases(updated))
                },
            )
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun CheckboxCases(
    option: OptionEditorState,
    locked: Boolean,
    onSetOption: (String, OptionValue) -> Unit,
) {
    Column(verticalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.xs)) {
        FlowRow(
            modifier = Modifier.fillMaxWidth(),
            horizontalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.xs),
            verticalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.xs),
        ) {
            val activeNames = option.activeCases.map { it.name }
            option.cases.forEach { case ->
                MaaChoiceChip(
                    label = case.label,
                    selected = case.active,
                    enabled = !locked && option.canToggle(case),
                    leading = case.icon?.let { { MaaPiIcon(it, MaaDesignTokens.IconSize.xs, null) } },
                    onClick = {
                        val updated = if (case.active) activeNames - case.name else activeNames + case.name
                        // emptyList() 合法，与 Unset 区分
                        onSetOption(option.name, OptionValue.MultipleCases(updated))
                    },
                )
            }
        }
        option.countRule?.let { rule ->
            Text(
                text = rule.asString(),
                style = MaterialTheme.typography.bodySmall,
                color = if (option.belowMinCount) {
                    MaterialTheme.colorScheme.error
                } else {
                    MaterialTheme.colorScheme.onSurfaceVariant
                },
            )
        }
    }
}

@Composable
private fun InputEditor(
    option: OptionEditorState,
    locked: Boolean,
    onSetOption: (String, OptionValue) -> Unit,
) {
    if (option.name == "运行设置" && option.inputs.size > 1) {
        CollapsibleRuntimeInputEditor(option, locked, onSetOption)
        return
    }
    Column(verticalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.sm)) {
        if (option.name != "其它客户端包名") OptionLabelRow(option)
        InputFields(option, locked, onSetOption)
    }
}

@Composable
private fun CollapsibleRuntimeInputEditor(
    option: OptionEditorState,
    locked: Boolean,
    onSetOption: (String, OptionValue) -> Unit,
) {
    var expanded by rememberSaveable { mutableStateOf(false) }
    val summary = option.inputs.joinToString(" · ") { field ->
        "${field.label.substringBefore('（')}=${field.value}"
    }
    Column(modifier = Modifier.fillMaxWidth()) {
        MaaLabeledControlRow(
            label = option.label,
            modifier = Modifier
                .cardRowClickable(LocalCardRowBleed.current) { expanded = !expanded }
                .semantics { role = Role.Button }
                .padding(vertical = MaaDesignTokens.Spacing.sm),
            labelStyle = optionLabelStyle(option.depth),
            leading = { MaaPiIcon(option.icon, optionIconSize(option.depth), null) },
            trailing = {
                Row(
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.sm),
                ) {
                    Text(
                        text = summary,
                        style = MaterialTheme.typography.bodySmall,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                        modifier = Modifier.widthIn(max = 240.dp),
                    )
                    MaaExpandChevron(expanded)
                }
            },
        )
        AnimatedVisibility(
            visible = expanded,
            enter = CardExpand,
            exit = CardCollapse,
        ) {
            Column(
                modifier = Modifier.padding(bottom = MaaDesignTokens.Spacing.sm),
                verticalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.sm),
            ) {
                InputFields(option, locked, onSetOption)
            }
        }
    }
}

@Composable
private fun InputFields(
    option: OptionEditorState,
    locked: Boolean,
    onSetOption: (String, OptionValue) -> Unit,
) {
    Column(verticalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.sm)) {
        if (option.name == "FC_选择预设") {
            FormationEditor(option, locked, onSetOption)
            return@Column
        }
        option.inputs.forEach { field ->
            // 仅合法候选立即提交；UI 先拒，Builder 再验
            var text by remember(option.name, field.name, field.value) { mutableStateOf(field.value) }
            val valid = validateInputCandidate(field.pipelineType, field.verify, text)
            val supporting: String? = if (valid) {
                field.description
            } else {
                field.patternMessage ?: stringResource(R.string.option_input_invalid)
            }
            OutlinedTextField(
                value = text,
                onValueChange = { candidate ->
                    text = candidate
                    if (validateInputCandidate(field.pipelineType, field.verify, candidate)) {
                        val values = option.inputs.associate {
                            it.name to (if (it.name == field.name) candidate else it.value)
                        }
                        onSetOption(option.name, OptionValue.Inputs(values))
                    }
                },
                label = when {
                    option.name == "其它客户端包名" -> { { Text("客户端包名") } }
                    option.inputs.size > 1 -> { { Text(field.label) } }
                    else -> null
                },
                // 同 ScheduleEditScreen：既无错误也无描述时必须传 null，
                // 否则空槽照样占一行高，一列输入框之间会撑出空带
                supportingText = supporting?.let { message -> { Text(message) } },
                isError = !valid,
                enabled = !locked,
                singleLine = true,
                visualTransformation = field.visualTransformation(),
                keyboardOptions = KeyboardOptions(keyboardType = field.keyboardType()),
                modifier = Modifier.fillMaxWidth().textFieldHeightCap(),
            )
        }
    }
}
