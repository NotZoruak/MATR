package com.aliothmoon.maafw.ui.options

import androidx.compose.foundation.clickable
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
    Column {
        presets.forEachIndexed { index, preset ->
            Row(verticalAlignment = Alignment.CenterVertically) {
                Checkbox(preset.selected, { flag -> commit(presets.toMutableList().apply { set(index, preset.copy(selected = flag)) }) }, enabled = !locked)
                TextButton({ editing = index }, Modifier.weight(1f), enabled = !locked) {
                    Text(preset.name.ifBlank { "预设${index + 1}" } + " · 第${preset.team}部队")
                }
                TextButton({ commit(presets.toMutableList().apply { add(index - 1, removeAt(index)) }) }, enabled = !locked && index > 0) { Text("上移") }
                TextButton({ removing = index }, enabled = !locked) { Text("删除") }
            }
        }
        OutlinedButton({ editing = presets.size }, enabled = !locked) { Text("新增编队预设") }
    }
    if (locked) return
    removing?.let { index ->
        AlertDialog(onDismissRequest = { removing = null }, title = { Text("删除这份编队预设？") },
            confirmButton = { TextButton({ commit(presets.filterIndexed { i, _ -> i != index }); removing = null }) { Text("删除") } },
            dismissButton = { TextButton({ removing = null }) { Text("取消") } })
    }
    editing?.let { index ->
        var draft by remember(index) { mutableStateOf(presets.getOrNull(index) ?: FormationPreset()) }
        var slotIndex by remember { mutableStateOf(0) }
        Dialog(onDismissRequest = { editing = null }) {
            Surface(shape = MaterialTheme.shapes.large) {
                Column(Modifier.padding(16.dp).verticalScroll(rememberScrollState())) {
                    OutlinedTextField(draft.name, { draft = draft.copy(name = it) }, label = { Text("预设名称") }, singleLine = true)
                    val teams = (1..5).map { "第${it}部队" }
                    Pick("目标部队", teams.getOrNull(draft.team - 1).orEmpty(), teams) { draft = draft.copy(team = teams.indexOf(it) + 1) }
                    val modes = mapOf("edit" to "自定成员", "use" to "调用游戏记录", "save" to "仅保存游戏记录")
                    Pick("编队模式", modes[draft.mode].orEmpty(), modes.values.toList()) { label ->
                        draft = draft.copy(mode = modes.keys.first { modes[it] == label })
                    }
                    if (draft.mode != "save") {
                        Flag("编队前强制召回远征", draft.recall) { draft = draft.copy(recall = it) }
                        Flag("先卸下装备", draft.clear) { draft = draft.copy(clear = it) }
                    }
                    if (draft.mode == "edit") Flag("编队后保存游戏记录", draft.saveAfter) { draft = draft.copy(saveAfter = it) }
                    if (draft.mode != "edit" || draft.saveAfter) {
                        val records = listOf("跟随部队") + (1..5).map { "记录$it" }
                        Pick("记录位", records.getOrNull(draft.record).orEmpty(), records) { draft = draft.copy(record = records.indexOf(it)) }
                    }
                    if (draft.mode == "edit") {
                        val slots = draft.slots.mapIndexed { i, s -> "${i + 1}号位 · ${s.sword.ifEmpty { "未选" }}" }
                        Pick("编辑位置", slots[slotIndex], slots) { slotIndex = slots.indexOf(it) }
                        key(slotIndex) {
                            val slot = draft.slots[slotIndex]
                            fun replace(value: com.aliothmoon.maafw.runner.FormationSlot) {
                                draft = draft.copy(slots = draft.slots.toMutableList().apply { set(slotIndex, value) })
                            }
                            Pick("刀剑", slot.sword.ifEmpty { "未选" }, listOf("未选") + catalog.sword) {
                                replace(slot.copy(sword = if (it == "未选") "" else it))
                            }
                            if (slot.sword.isNotEmpty()) {
                                slot.equips.forEachIndexed { i, equip ->
                                    Pick("刀装${i + 1}", equip, catalog.equip.keys.toList()) { value ->
                                        replace(slot.copy(equips = slot.equips.toMutableList().apply { set(i, value) }))
                                    }
                                }
                                Pick("马匹", slot.horse, catalog.horse) { replace(slot.copy(horse = it)) }
                                Pick("宝物", slot.treasure, catalog.treasure.keys.toList()) { replace(slot.copy(treasure = it)) }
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
        Switch(value, change)
    }
}

@Composable
private fun Pick(label: String, value: String, values: List<String>, change: (String) -> Unit) {
    var open by remember { mutableStateOf(false) }
    TextButton({ open = true }, Modifier.fillMaxWidth()) {
        Text(label, Modifier.weight(1f))
        Text("$value ▾")
    }
    if (!open) return
    var query by remember { mutableStateOf("") }
    AlertDialog(onDismissRequest = { open = false }, title = { Text(label) }, text = {
        Column {
            if (values.size > 8) OutlinedTextField(query, { query = it }, singleLine = true, label = { Text("搜索") })
            val matches = values.filter { it.contains(query.trim(), ignoreCase = true) }
            if (matches.isEmpty()) Text("没有匹配项")
            LazyColumn(Modifier.heightIn(max = 320.dp)) {
                items(matches) { item ->
                    Text(item, Modifier.fillMaxWidth().clickable { change(item); open = false }.padding(12.dp),
                        color = if (item == value) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.onSurface)
                }
            }
        }
    }, confirmButton = { TextButton({ open = false }) { Text("取消") } })
}
