package com.aliothmoon.maafw.runner

import kotlinx.serialization.Serializable
import kotlinx.serialization.json.*

@Serializable
internal data class FormationSlot(
    val sword: String = "",
    val equips: List<String> = List(3) { "无" },
    val horse: String = "无",
    val treasure: String = "无",
)

@Serializable
internal data class FormationPreset(
    val name: String = "",
    val selected: Boolean = true,
    val team: Int = 1,
    val record: Int = 0,
    val mode: String = "edit",
    val recall: Boolean = false,
    val clear: Boolean = false,
    val saveAfter: Boolean = false,
    val slots: List<FormationSlot> = List(6) { FormationSlot() },
)

@Serializable
internal data class FormationCatalog(
    val sword: List<String>,
    val horse: List<String>,
    val equip: Map<String, String>,
    val treasure: Map<String, String>,
    val TeamClickCoords: List<JsonArray>,
    val EquipTeamClickCoords: List<JsonArray>,
    val TeamVerifyRois: List<JsonArray>,
    val RecordSlotClickCoords: List<JsonArray>,
)

internal fun FormationPreset.patch(catalog: FormationCatalog): JsonObject {
    require(team in 1..5 && record in 0..5 && mode in listOf("edit", "use", "save")) { "部队、记录位或模式无效" }
    require(slots.size == 6 && slots.all { it.equips.size == 3 }) { "预设位置数量无效" }
    val edit = mode == "edit"
    val save = mode == "save"
    val use = mode == "use"
    val clearFirst = clear && !save
    val recordTarget = catalog.RecordSlotClickCoords[(if (record == 0) team else record) - 1]
    val names = mutableSetOf<String>()
    val members = buildJsonArray {
        slots.forEachIndexed { index, slot ->
            if (edit && (index == 0 || slot.sword.isNotEmpty())) {
                require(slot.sword in catalog.sword && names.add(slot.sword)) { "第${index + 1}位刀剑未选、重复或已失效" }
                require(slot.horse in catalog.horse) { "第${index + 1}位马匹无效" }
            }
            addJsonObject {
                put("sword", slot.sword)
                put("horse", slot.horse)
                put("equip", slot.equips.joinToString("") { catalog.equip.getValue(it) })
                put("treasure", catalog.treasure.getValue(slot.treasure))
            }
        }
    }
    return buildJsonObject {
        putJsonObject("FormationConfig") {
            putJsonObject("action") {
                put("type", "Custom")
                put("custom_action", "FormationConfigAction")
                putJsonObject("custom_action_param") {
                    put("team", team)
                    put("mode", mode)
                    put("slots", members)
                }
            }
        }
        fun field(id: String, kind: String, key: String, value: JsonElement) {
            putJsonObject(id) { putJsonObject(kind) { putJsonObject("param") { put(key, value) } } }
        }
        fun enable(id: String, value: Boolean) { putJsonObject(id) { put("enabled", value) } }
        field("FC_ClickTeam", "action", "target", catalog.TeamClickCoords[team - 1])
        field("FC_ConfirmTeam", "recognition", "roi", catalog.TeamVerifyRois[team - 1])
        field("FC_ClickEquipCond4", "action", "target", catalog.EquipTeamClickCoords[team - 1])
        field("FC_ClickRecordSlot", "action", "target", recordTarget)
        field("FC_UseRecord_Step2_SelectRecord", "action", "target", recordTarget)
        for (i in 1..4) field("FC_ForceRecallFindTeamRegion$i", "recognition", "expected", JsonPrimitive("第${team}部队"))
        enable("FC_StartRecall", !save && recall)
        enable("FC_SaveOnly", save)
        enable("FC_UseOnly", use && !clearFirst)
        enable("FC_ClearFirst", clearFirst)
        enable("FC_UseAfterClear", use && clearFirst)
        enable("FC_FinishWithoutSaving", !edit || !saveAfter)
        enable("FC_SwordUnavailable", false)
        for (i in 2..6) enable("FC_NextSlot$i", edit && slots[i - 1].sword.isNotBlank())
    }
}

internal fun initialFormationPatch(presets: List<FormationPreset>, catalog: FormationCatalog): JsonObject {
    require(presets.isNotEmpty()) { "请先勾选首次编队预设" }
    val plans = buildJsonArray {
        presets.forEachIndexed { index, preset ->
            val patch = preset.patch(catalog)
            addJsonObject {
                put("title", preset.name.ifBlank { "预设${index + 1}" })
                put("preset", patch.getValue("FormationConfig").jsonObject.getValue("action")
                    .jsonObject.getValue("custom_action_param"))
                put("patch", JsonObject(patch - "FormationConfig"))
            }
        }
    }
    return buildJsonObject {
        putJsonObject("SP_InitialFormation") {
            put("enabled", true)
            putJsonObject("attach") {
                put("plans", plans)
                put("index", 0)
            }
        }
    }
}
