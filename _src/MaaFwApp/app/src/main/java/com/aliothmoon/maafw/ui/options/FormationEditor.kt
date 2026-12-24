package com.aliothmoon.maafw.ui.options

import androidx.compose.foundation.BorderStroke
import com.aliothmoon.maafw.ui.components.MaaSwitch
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.detectDragGesturesAfterLongPress
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.zIndex
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.text.style.TextOverflow
import kotlin.math.roundToInt
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.Dialog
import com.aliothmoon.maafw.domain.OptionEditorState
import com.aliothmoon.maafw.domain.OptionValue
import com.aliothmoon.maafw.runner.patch
import com.aliothmoon.maafw.runner.FormationCatalog
import com.aliothmoon.maafw.runner.FormationPreset
import kotlinx.serialization.json.Json
import kotlinx.serialization.encodeToString

@Composable
internal fun FormationEditor(option: OptionEditorState, locked: Boolean, update: (String, OptionValue) -> Unit) {
    val raw = option.inputs.first { it.name == "presets" }.value
    val catalog = remember(option.inputs) {
        Json.decodeFromString<FormationCatalog>(option.inputs.first { it.name == "catalog" }.default)
    }
    val presets = remember(raw) { runCatching { Json.decodeFromString<List<FormationPreset>>(raw) }.getOrNull() }
    if (presets == null || presets.any { it.slots.size != 6 || it.slots.any { slot -> slot.equips.size != 3 } }) {
        Text("预设格式不兼容，请保留原配置并重新添加编队任务。")
        return
    }
    var editing by remember { mutableStateOf<Int?>(null) }
    var removing by remember { mutableStateOf<Int?>(null) }
    fun commit(list: List<FormationPreset>) {
        if (!locked) update(option.name, OptionValue.Inputs(mapOf("presets" to Json.encodeToString(list))))
    }
    val rowHeight = with(LocalDensity.current) { 64.dp.toPx() }
    var dragging by remember { mutableIntStateOf(-1) }
    var offset by remember { mutableFloatStateOf(0f) }
    Column {
        presets.forEachIndexed { index, preset ->
            val target = (dragging + (offset / rowHeight).roundToInt()).coerceIn(0, presets.lastIndex)
            val shift = when {
                dragging < 0 -> 0f
                index == dragging -> offset
                index in (dragging + 1)..target -> -rowHeight
                index in target until dragging -> rowHeight
                else -> 0f
            }
            Row(Modifier.fillMaxWidth().height(64.dp).zIndex(if (dragging == index) 1f else 0f)
                .graphicsLayer { translationY = shift }, verticalAlignment = Alignment.CenterVertically) {
                Text("≡", Modifier.pointerInput(index, presets, locked) {
                    if (!locked) detectDragGesturesAfterLongPress(
                        onDragStart = { dragging = index; offset = 0f },
                        onDragCancel = { dragging = -1 },
                        onDragEnd = {
                            val dest = (index + (offset / rowHeight).roundToInt()).coerceIn(0, presets.lastIndex)
                            dragging = -1
                            if (dest != index) commit(presets.toMutableList().apply { add(dest, removeAt(index)) })
                        },
                        onDrag = { change, delta ->
                            change.consume()
                            offset = (offset + delta.y).coerceIn(-index * rowHeight, (presets.lastIndex - index) * rowHeight)
                        })
                }.padding(10.dp), style = MaterialTheme.typography.titleLarge)
                Checkbox(preset.selected, { flag -> commit(presets.toMutableList().apply { set(index, preset.copy(selected = flag)) }) }, enabled = !locked)
                TextButton({ editing = index }, Modifier.weight(1f), enabled = !locked) {
                    Text(preset.name.ifBlank { "预设${index + 1}" }, maxLines = 2, overflow = TextOverflow.Ellipsis)
                }
                TextButton({ commit(presets.toMutableList().apply { add(index - 1, removeAt(index)) }) }, enabled = !locked && index > 0) { Text("上移") }
                TextButton({ removing = index }, enabled = !locked) { Text("删除") }
            }
        }
        FilledTonalButton({ editing = presets.size }, Modifier.fillMaxWidth(), enabled = !locked) { Text("新增编队预设") }
    }
    if (locked) return
    removing?.let { index ->
        AlertDialog(onDismissRequest = { removing = null }, title = { Text("删除这份编队预设？") },
            confirmButton = { TextButton({ commit(presets.filterIndexed { i, _ -> i != index }); removing = null }) { Text("删除") } },
            dismissButton = { TextButton({ removing = null }) { Text("取消") } })
    }
    editing?.let { index ->
        var draft by remember(index) { mutableStateOf(presets.getOrNull(index) ?: FormationPreset()) }
        var expanded by remember(index) { mutableIntStateOf(0) }
        Dialog(onDismissRequest = { editing = null }) {
            Surface(shape = MaterialTheme.shapes.large) {
                Column(Modifier.padding(16.dp).verticalScroll(rememberScrollState())) {
                    OutlinedTextField(draft.name, { draft = draft.copy(name = it) }, modifier = Modifier.fillMaxWidth(), label = { Text("预设名称") }, singleLine = true)
                    val teams = (1..5).map { "第${it}部队" }
                    Pick("目标部队", teams.getOrNull(draft.team - 1).orEmpty(), teams) { draft = draft.copy(team = teams.indexOf(it) + 1) }
                    if (draft.mode != "edit" || draft.saveAfter) {
                        val records = listOf("跟随部队") + (1..5).map { "记录$it" }
                        Pick("记录位", records.getOrNull(draft.record).orEmpty(), records) { draft = draft.copy(record = records.indexOf(it)) }
                    }
                    val modes = mapOf("edit" to "自定成员", "use" to "调用游戏记录", "save" to "仅保存游戏记录")
                    Pick("编队模式", modes[draft.mode].orEmpty(), modes.values.toList()) { label ->
                        draft = draft.copy(mode = modes.keys.first { modes[it] == label })
                    }
                    if (draft.mode != "save") {
                        Flag("编队前强制召回远征", draft.recall) { draft = draft.copy(recall = it) }
                        Flag("先卸下装备", draft.clear) { draft = draft.copy(clear = it) }
                    }
                    if (draft.mode == "edit") Flag("编队后保存游戏记录", draft.saveAfter) { draft = draft.copy(saveAfter = it) }
                    if (draft.mode == "edit") {
                        val slots = draft.slots.mapIndexed { i, s -> "${i + 1}号位 · ${s.sword.ifEmpty { "未选" }}" }
                        slots.forEachIndexed { slotIndex, title ->
                            val active = expanded == slotIndex
                            val colors = MaterialTheme.colorScheme
                            Surface(
                                modifier = Modifier.fillMaxWidth().padding(vertical = 4.dp),
                                shape = MaterialTheme.shapes.medium,
                                color = colors.surface,
                                border = BorderStroke(1.dp, if (active) colors.primary else colors.outlineVariant),
                            ) {
                                Column {
                                    Surface(
                                        onClick = { expanded = if (active) -1 else slotIndex },
                                        color = if (active) colors.primaryContainer else colors.surfaceContainerHigh,
                                        contentColor = if (active) colors.onPrimaryContainer else colors.onSurface,
                                    ) {
                                        Row(Modifier.fillMaxWidth().heightIn(min = 48.dp).padding(horizontal = 12.dp),
                                            verticalAlignment = Alignment.CenterVertically,
                                            horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                            Text(title, Modifier.weight(1f), style = MaterialTheme.typography.titleSmall)
                                            Text(if (active) "收起" else "编辑", style = MaterialTheme.typography.labelLarge)
                                        }
                                    }
                                    if (active) key(slotIndex) {
                                        Column(Modifier.padding(horizontal = 12.dp, vertical = 4.dp)) {
                                            val slot = draft.slots[slotIndex]
                                            fun replace(value: com.aliothmoon.maafw.runner.FormationSlot) {
                                                draft = draft.copy(slots = draft.slots.toMutableList().apply { set(slotIndex, value) })
                                            }
                                            Pick("刀剑", slot.sword.ifEmpty { "未选" }, listOf("未选") + catalog.sword, searchable = true) {
                                                replace(slot.copy(sword = if (it == "未选") "" else it))
                                            }
                                            if (slot.sword.isNotEmpty()) {
                                                Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                                    Column(Modifier.weight(1f)) {
                                                        Pick("马匹", slot.horse, catalog.horse) { replace(slot.copy(horse = it)) }
                                                    }
                                                    Column(Modifier.weight(1f)) {
                                                        Pick("宝物", slot.treasure, catalog.treasure.keys.toList()) { replace(slot.copy(treasure = it)) }
                                                    }
                                                }
                                                Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                                                    slot.equips.forEachIndexed { i, equip ->
                                                        Column(Modifier.weight(1f)) {
                                                            Pick("刀装${i + 1}", equip, catalog.equip.keys.toList()) { value ->
                                                                replace(slot.copy(equips = slot.equips.toMutableList().apply { set(i, value) }))
                                                            }
                                                        }
                                                    }
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                    val error = remember(draft) { runCatching { draft.patch(catalog) }.exceptionOrNull() }
                    if (error != null) Text(error.message.orEmpty(), color = MaterialTheme.colorScheme.error)
                    Row {
                        TextButton({ editing = null }) { Text("取消") }
                        Button({
                            commit(presets.toMutableList().apply { if (index == size) add(draft) else set(index, draft) })
                            editing = null
                        }, enabled = error == null) { Text("保存预设") }
                    }
                }
            }
        }
    }
}

@Composable
private fun Flag(label: String, value: Boolean, change: (Boolean) -> Unit) {
    Row(verticalAlignment = Alignment.CenterVertically) {
        Text(label, Modifier.weight(1f))
        MaaSwitch(value, change)
    }
}

@Composable
private fun Pick(label: String, value: String, values: List<String>, searchable: Boolean = false, change: (String) -> Unit) {
    Selector(label, value, locked = false, overlay = false) { close ->
        var query by remember { mutableStateOf("") }
        if (searchable) OutlinedTextField(query, { query = it }, Modifier.fillMaxWidth(),
            singleLine = true, label = { Text("搜索刀剑名") },
            trailingIcon = { if (query.isNotEmpty()) TextButton({ query = "" }) { Text("清除") } })
        val matches = values.filter { it.contains(query.trim(), ignoreCase = true) }
        if (matches.isEmpty()) Text("没有匹配项")
        key(query) {
            val state = rememberLazyListState(matches.indexOf(value).coerceAtLeast(0))
            LazyColumn(Modifier.heightIn(max = 320.dp), state = state) {
                items(matches) { item ->
                    Text(item, Modifier.fillMaxWidth().clickable { change(item); close() }.padding(14.dp),
                        color = if (item == value) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.onSurface)
                }
            }
        }
    }
}
