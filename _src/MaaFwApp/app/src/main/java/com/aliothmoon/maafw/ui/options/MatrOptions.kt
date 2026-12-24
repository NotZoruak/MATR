@file:OptIn(androidx.compose.material3.ExperimentalMaterial3Api::class, androidx.compose.foundation.layout.ExperimentalLayoutApi::class)

package com.aliothmoon.maafw.ui.options

import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.verticalScroll
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.font.FontWeight
import com.aliothmoon.maafw.theme.MaaDesignTokens
import com.aliothmoon.maafw.theme.MaaIcons
import com.aliothmoon.maafw.ui.components.MaaChoiceChip
import androidx.compose.ui.unit.dp
import com.aliothmoon.maafw.domain.*
import kotlinx.serialization.encodeToString
import kotlinx.serialization.json.Json
import java.time.LocalDate

// 仅合并显示列表，活动专属配置仍按原有路径读写。
internal fun List<OptionEditorState>.activityDisplayOrder(): List<OptionEditorState> {
    val selector = firstOrNull { it.name == "安卓选择活动" } ?: return this
    val fields = (selector.activeCases.flatMap { it.children } + filter { it.name.startsWith("A_") })
        .sortedBy {
            when {
                it.name.endsWith("_目标PT") -> -1
                it.kind == OptionKind.Checkbox -> 2
                it.kind == OptionKind.Switch -> 1
                else -> 0
            }
        }.toMutableList()
    val formation = fields.firstOrNull { it.name == "A_首次出阵前执行自定编队" }
    val team = fields.firstOrNull { it.name.endsWith("_选择部队") }
    if (formation != null && team != null) {
        fields.remove(formation)
        fields.add(fields.indexOf(team), formation)
    }
    return filterNot { it.name.startsWith("A_") }.flatMap { item ->
        if (item != selector) listOf(item)
        else listOf(item.copy(cases = item.cases.map { it.copy(children = emptyList()) })) +
            fields.map { it.copy(depth = selector.depth) }
    }
}

@Composable
private fun selectedSegmentColors() = SegmentedButtonDefaults.colors(
    activeContainerColor = MaterialTheme.colorScheme.primary,
    activeContentColor = MaterialTheme.colorScheme.onPrimary,
    activeBorderColor = MaterialTheme.colorScheme.primary,
)

@Composable
private fun selectedChipColors() = FilterChipDefaults.filterChipColors(
    selectedContainerColor = MaterialTheme.colorScheme.primary,
    selectedLabelColor = MaterialTheme.colorScheme.onPrimary,
)

private typealias Update = (String, OptionValue) -> Unit

// 单选按语义和标签宽度分流。候选多不会自动开启搜索。
internal fun OptionEditorState.compactEditor(): Boolean = when (kind) {
    OptionKind.Select -> cases.isNotEmpty()
    OptionKind.Checkbox -> cases.size > 1 || isRoster()
    OptionKind.Input -> name in setOf("TT_目标刀剑", "RB_换队配置") ||
        inputs.singleOrNull()?.name in setOf("start_date", "end_date", "count")
    else -> false
}

internal fun List<OptionEditorState>.rosterSections(option: OptionEditorState): List<OptionEditorState> {
    val prefix = option.name.substringBefore("：")
    if (prefix != "许可名单" && prefix != "掉落播报") return emptyList()
    return filter { it.name.startsWith("$prefix：") && it.kind == OptionKind.Checkbox }
}

private fun OptionEditorState.isRoster() =
    name.startsWith("许可名单：") || name.startsWith("掉落播报：") || name == "TT_目标刀剑"

private const val DAILY_MAIL_CATEGORIES_OPTION = "DT_邮件类别"

@Composable
internal fun MatrOption(o: OptionEditorState, locked: Boolean, overlay: Boolean, update: Update) {
    val input = o.inputs.firstOrNull()
    fun save(text: String) {
        if (input != null && !locked && validateInputCandidate(input.pipelineType, input.verify, text))
            update(o.name, OptionValue.Inputs(mapOf(input.name to text)))
    }
    when {
        o.isRoster() -> Roster(o, locked, overlay, update)
        o.kind == OptionKind.Checkbox -> Checks(o, locked, overlay, update)
        o.kind == OptionKind.Select -> Single(o, locked, overlay, update)
        input == null -> OptionTitle { Text(o.label) }
        o.name == "RB_换队配置" -> Sequence(o.label, input.value, locked, ::save)
        input.name == "count" -> Counter(o.label, input, locked, ::save)
        else -> DateControl(o.label, input.value, locked, overlay, ::save)
    }
}

@Composable
internal fun Selector(label: String, value: String, locked: Boolean, overlay: Boolean,
                     content: @Composable (() -> Unit) -> Unit) {
    var open by remember(label, locked) { mutableStateOf(false) }
    BoxWithConstraints(
        Modifier.fillMaxWidth().clickable(enabled = !locked, role = Role.Button) { open = !open }
            .heightIn(min = 48.dp).padding(vertical = 4.dp),
        contentAlignment = Alignment.CenterStart,
    ) {
        val scale = LocalDensity.current.fontScale
        val colors = MaterialTheme.colorScheme
        val compact = maxWidth / scale < 230.dp
        val valueWidth = if (compact) maxWidth else maxWidth * 0.58f
        val selectedValue: @Composable () -> Unit = {
            Surface(
                modifier = Modifier.widthIn(max = valueWidth),
                shape = androidx.compose.foundation.shape.RoundedCornerShape(10.dp),
                color = if (open) colors.primaryContainer else colors.surfaceContainerHigh,
                contentColor = when {
                    locked -> colors.onSurfaceVariant
                    open -> colors.onPrimaryContainer
                    else -> colors.onSurface
                },
            ) {
                Row(
                    Modifier.heightIn(min = 34.dp).padding(start = 12.dp, end = 8.dp, top = 6.dp, bottom = 6.dp),
                    verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = Arrangement.spacedBy(6.dp),
                ) {
                    Text(value, Modifier.weight(1f, fill = false),
                        style = MaterialTheme.typography.bodyMedium, fontWeight = FontWeight.Medium)
                    Icon(
                        imageVector = if (open) MaaIcons.ChevronUp else MaaIcons.ChevronDown,
                        contentDescription = null,
                        modifier = Modifier.size(16.dp),
                        tint = if (open) colors.onPrimaryContainer else colors.onSurfaceVariant,
                    )
                }
            }
        }
        // 窄窗或大字号下给当前值独立一行，避免挤压标题和说明按钮。
        if (compact) {
            Column(Modifier.fillMaxWidth(), verticalArrangement = Arrangement.spacedBy(4.dp)) {
                OptionTitle { Text(label) }
                selectedValue()
            }
        } else {
            Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically,
                horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                OptionTitle(Modifier.weight(1f)) { Text(label) }
                selectedValue()
            }
        }
    }
    if (!open || locked) return
    // 悬浮窗在原窗口内展开，避免额外申请窗口令牌。
    if (overlay) content { open = false }
    else ModalBottomSheet(onDismissRequest = { open = false },
        sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true)) {
        Column(Modifier.fillMaxWidth().padding(horizontal = 20.dp).imePadding().verticalScroll(androidx.compose.foundation.rememberScrollState()).padding(bottom = 14.dp)) {
            Text(label, style = MaterialTheme.typography.titleMedium)
            content { open = false }
        }
    }
}

@Composable
private fun Single(o: OptionEditorState, locked: Boolean, overlay: Boolean, update: Update) {
    val active = o.activeCases.firstOrNull()
    fun choose(id: String) = update(o.name, OptionValue.SingleCase(id))
    if (o.name == "TT_固定位置") {
        OptionTitle { Text(o.label) }
        o.cases.chunked(3).forEach { group ->
            Row(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
                group.forEach { item ->
                    FilterChip(item.active, { choose(item.name) }, { Text(item.label) }, Modifier.weight(1f), colors = selectedChipColors(), enabled = !locked)
                }
            }
        }
        return
    }
    val client = o.name == "客户端类型"
    val time = o.name.endsWith("_时间设置")
    if (!o.searchable && o.cases.size in 2..3 && (client || time || o.cases.all { it.label.length <= 3 })) {
        OptionTitle { Text(o.label) }
        SingleChoiceSegmentedButtonRow(Modifier.fillMaxWidth()) {
            o.cases.forEachIndexed { index, item ->
                SegmentedButton(selected = item.active, enabled = !locked,
                    onClick = { choose(item.name) }, shape = SegmentedButtonDefaults.itemShape(index, o.cases.size),
                    colors = selectedSegmentColors()) {
                    Text(when {
                        client && item.name == "其它" -> "其他客户端"
                        time -> if (item.name == "Auto") "自动" else "手动"
                        else -> item.label
                    })
                }
            }
        }
        return
    }
    Selector(o.label, active?.label ?: "请选择", locked, overlay) { close ->
        if (o.name == "U_层数选择") {
            var floor by remember { mutableStateOf(active?.name?.toIntOrNull()?.toString().orEmpty()) }
            val valid = (floor.toIntOrNull() ?: 0) in 1..99 && o.cases.any { it.name == floor }
            Row(verticalAlignment = Alignment.CenterVertically) {
                OutlinedTextField(floor, { if (it.length <= 2 && it.all(Char::isDigit)) floor = it },
                    Modifier.weight(1f), label = { Text("目标层数 1 至 99") },
                    keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number), singleLine = true)
                TextButton({ choose(floor); close() }, enabled = valid) { Text("确定") }
                TextButton({ choose(o.cases.first().name); close() }) { Text("不启用") }
            }
        }
        var query by remember { mutableStateOf("") }
        if (o.searchable && o.name !in setOf("部队一", "部队二", "部队三", "部队四", "部队五")) {
            OutlinedTextField(query, { query = it }, Modifier.fillMaxWidth(), singleLine = true,
                label = { Text("搜索") }, trailingIcon = {
                    if (query.isNotEmpty()) TextButton({ query = "" }) { Text("清除") }
                })
        }
        val candidates = o.cases.filter { it.label.contains(query.trim(), ignoreCase = true) }
        if (candidates.isEmpty()) Text("没有匹配项")
        BoxWithConstraints(Modifier.fillMaxWidth()) {
            val columns = when {
                candidates.all { it.label.length <= 4 } -> (maxWidth / 84.dp).toInt().coerceIn(1, 5)
                candidates.all { it.label.length <= 7 } -> (maxWidth / 128.dp).toInt().coerceIn(1, 3)
                else -> 1
            }
            val state = key(query, columns, o.name) {
                rememberLazyListState(candidates.indexOfFirst { it.active }.coerceAtLeast(0) / columns)
            }
            LazyColumn(Modifier.heightIn(max = if (overlay) 210.dp else 360.dp), state = state) {
                items(candidates.chunked(columns)) { row ->
                    Row(Modifier.fillMaxWidth()) {
                        row.forEach { item ->
                            Row(Modifier.weight(1f).clickable { choose(item.name); close() }.heightIn(min = 48.dp),
                                verticalAlignment = Alignment.CenterVertically) {
                                RadioButton(item.active, null, Modifier.padding(6.dp))
                                Text(item.label, style = MaterialTheme.typography.bodyMedium)
                            }
                        }
                        repeat(columns - row.size) { Spacer(Modifier.weight(1f)) }
                    }
                }
            }
        }
    }
}

@Composable
private fun Checks(o: OptionEditorState, locked: Boolean, overlay: Boolean, update: Update) {
    val groups = when (o.name) {
        "FB_刀剑筛选" -> listOf("刀种" to o.cases.take(8), "形态" to o.cases.drop(8).take(2), "状态与装备" to o.cases.drop(10))
        "筛选条件" -> listOf("刀种" to o.cases.take(7), "伤势" to o.cases.drop(7))
        else -> listOf("" to o.cases)
    }
    val selected = o.activeCases.map { it.name }
    val useChoiceChip = o.name == DAILY_MAIL_CATEGORIES_OPTION
    if (!useChoiceChip) OptionTitle { Text(o.label) }
    groups.forEach { (title, entries) ->
        if (title.isNotBlank()) Text(title, color = MaterialTheme.colorScheme.primary, style = MaterialTheme.typography.labelMedium)
        FlowRow(
            horizontalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.xs),
            verticalArrangement = Arrangement.spacedBy(MaaDesignTokens.Spacing.xs),
        ) {
            entries.forEach { item ->
                val short = item.label.removePrefix("位置").removePrefix("修复工坊").removePrefix("部队记录")
                val enabled = !locked && o.canToggle(item) && (!item.active || selected.size > o.minCount)
                val onToggle = {
                    val next = if (item.active) selected - item.name else selected + item.name
                    update(o.name, OptionValue.MultipleCases(next))
                }
                if (useChoiceChip) {
                    MaaChoiceChip(
                        label = short,
                        selected = item.active,
                        enabled = enabled,
                        role = Role.Checkbox,
                        onClick = onToggle,
                    )
                } else {
                    FilterChip(item.active, onToggle,
                        { Text(short, style = if (overlay) MaterialTheme.typography.labelSmall else MaterialTheme.typography.labelLarge) },
                        colors = selectedChipColors(), enabled = enabled)
                }
            }
        }
    }
}

@Composable
internal fun Roster(o: OptionEditorState, locked: Boolean, overlay: Boolean, update: Update,
                    sections: List<OptionEditorState> = listOf(o), titleOverride: String? = null) {
    val tactical = o.name == "TT_目标刀剑"
    val original = if (tactical) runCatching {
        Json.decodeFromString<List<String>>(o.inputs.first { it.name == "swords" }.value)
    }.getOrDefault(emptyList()) else sections.flatMap { section -> section.activeCases.map { it.name } }
    val groups = remember(sections) {
        if (tactical) o.inputs.firstOrNull { it.name == "catalog" }?.let {
            Json.decodeFromString<Map<String, List<String>>>(it.default)
        }.orEmpty() else sections.associate { section -> section.label to section.cases.map { it.name } }
    }
    val all = (groups.values.flatten() + original).distinct()
    val title = titleOverride ?: when {
        tactical -> o.label
        o.name.startsWith("许可名单：") -> "刀解/合成/习合许可名单"
        else -> o.name.substringBefore("：")
    }
    Selector(title, "已选 ${original.size} 把", locked, overlay) { close ->
        var chosen by remember(original) { mutableStateOf(original.toSet()) }
        var query by remember { mutableStateOf("") }
        var selectedOnly by remember { mutableStateOf(false) }
        var group by remember { mutableStateOf("") }
        val visible = (groups[group] ?: all).filter {
            (!selectedOnly || it in chosen) && it.contains(query.trim(), ignoreCase = true)
        }
        OutlinedTextField(query, { query = it }, Modifier.fillMaxWidth(), singleLine = true,
            label = { Text("搜索刀剑名") }, trailingIcon = {
                if (query.isNotEmpty()) TextButton({ query = "" }) { Text("清除") }
            })
        if (groups.isNotEmpty()) {
            Row(Modifier.horizontalScroll(androidx.compose.foundation.rememberScrollState())) {
                (listOf("") + groups.keys).forEach { type ->
                    FilterChip(group == type, { group = type }, { Text(type.ifEmpty { "全部" }) }, colors = selectedChipColors())
                }
            }
        }
        Row(Modifier.horizontalScroll(androidx.compose.foundation.rememberScrollState())) {
            FilterChip(selectedOnly, { selectedOnly = !selectedOnly }, { Text("仅已选") }, colors = selectedChipColors())
            TextButton({ chosen = chosen + visible }) { Text("全选当前") }
            TextButton({ chosen = chosen - visible.toSet() }) { Text("清空当前") }
        }
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text("已选 ${chosen.size}", Modifier.weight(1f))
            TextButton({ close() }) { Text("取消") }
            Button({
                val names = all.filter { it in chosen }
                if (tactical) {
                    update(o.name, OptionValue.Inputs(mapOf("swords" to Json.encodeToString(names))))
                } else {
                    sections.forEach { section ->
                        val selected = section.cases.map { it.name }.filter { it in chosen }
                        if (selected != section.activeCases.map { it.name })
                            update(section.name, OptionValue.MultipleCases(selected))
                    }
                }
                close()
            }, enabled = chosen.size >= o.minCount && chosen.size <= (o.maxCount ?: Int.MAX_VALUE)) { Text("确定") }
        }
        if (visible.isEmpty()) Text("没有匹配项")
        key(group, query, selectedOnly) {
            LazyColumn(Modifier.heightIn(max = if (overlay) 200.dp else 320.dp)) {
                items(visible, key = { it }) { name ->
                    Row(Modifier.fillMaxWidth().clickable {
                        chosen = if (name in chosen) chosen - name else chosen + name
                    }.heightIn(min = 44.dp), verticalAlignment = Alignment.CenterVertically) {
                        Checkbox(name in chosen, null, Modifier.padding(end = 10.dp))
                        Text(name)
                    }
                }
            }
        }
    }
}

@Composable
private fun Sequence(label: String, value: String, locked: Boolean, save: (String) -> Unit) {
    val sequence = value.takeIf { it.length == 9 && it.all { n -> n in '1'..'5' } } ?: "111111111"
    var index by remember { mutableIntStateOf(0) }
    OptionTitle { Text(label) }
    Row(Modifier.fillMaxWidth().horizontalScroll(androidx.compose.foundation.rememberScrollState()),
        horizontalArrangement = Arrangement.spacedBy(4.dp)) {
        sequence.forEachIndexed { i, number ->
            FilterChip(index == i, { index = i }, { Text(number.toString()) }, colors = selectedChipColors(), enabled = !locked)
        }
    }
    Text("第 ${index + 1} 位使用的部队", style = MaterialTheme.typography.labelMedium)
    SingleChoiceSegmentedButtonRow(Modifier.fillMaxWidth()) {
        for (n in 1..5) SegmentedButton(shape = SegmentedButtonDefaults.itemShape(n - 1, 5),
            selected = sequence[index].digitToInt() == n, enabled = !locked, colors = selectedSegmentColors(),
            onClick = { save(sequence.replaceRange(index, index + 1, n.toString())) }) { Text(n.toString()) }
    }
}

@Composable
private fun Counter(label: String, field: InputFieldState, locked: Boolean, save: (String) -> Unit) {
    var text by remember(field.value) { mutableStateOf(field.value) }
    val number = text.toIntOrNull()
    Row(verticalAlignment = Alignment.CenterVertically) {
        OptionTitle(Modifier.weight(1f)) { Text(label) }
        TextButton({ save(((number ?: 1) - 1).toString()) }, enabled = !locked && (number ?: 0) > 1) { Text("−") }
        val colors = MaterialTheme.colorScheme
        val border = if (number == null || number < 1) colors.error else colors.onSurfaceVariant
        BasicTextField(text, {
            if (it.isEmpty() || it.toIntOrNull() != null) {
                text = it
                if (it.isNotEmpty()) save(it)
            }
        }, Modifier.width(72.dp).heightIn(min = 40.dp).border(1.dp, border, MaterialTheme.shapes.small),
            enabled = !locked, singleLine = true,
            textStyle = MaterialTheme.typography.bodyMedium.copy(color = colors.onSurface,
                textAlign = androidx.compose.ui.text.style.TextAlign.Center),
            cursorBrush = androidx.compose.ui.graphics.SolidColor(colors.primary),
            keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Number),
            decorationBox = { inner -> Box(Modifier.fillMaxWidth(), contentAlignment = Alignment.Center) { inner() } })
        TextButton({ save(((number ?: 0) + 1).toString()) }, enabled = !locked && number != Int.MAX_VALUE) { Text("+") }
    }
}

@Composable
private fun DateControl(label: String, value: String, locked: Boolean, overlay: Boolean, save: (String) -> Unit) {
    Selector(label, value.ifEmpty { "未设置" }, locked, overlay) { close ->
        val initial = runCatching { LocalDate.parse(value).toEpochDay() * 86400000L }.getOrNull()
        val state = rememberDatePickerState(initialSelectedDateMillis = initial)
        Row {
            TextButton({ save(""); close() }) { Text("清空") }
            TextButton({ close() }) { Text("取消") }
            Button({
                state.selectedDateMillis?.let { save(LocalDate.ofEpochDay(it / 86400000L).toString()) }
                close()
            }, enabled = state.selectedDateMillis != null) { Text("确定") }
        }
        DatePicker(state, title = null, headline = null, showModeToggle = false)
    }
}
