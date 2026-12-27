package com.aliothmoon.maafw.runner

import com.aliothmoon.maafw.config.ConfigurationResolver
import com.aliothmoon.maafw.domain.Diagnostic
import com.aliothmoon.maafw.domain.DiagnosticSeverity
import com.aliothmoon.maafw.domain.DiagnosticMessages
import com.aliothmoon.maafw.domain.UnavailableReasons
import com.aliothmoon.maafw.i18n.UiText
import com.aliothmoon.maafw.domain.InputFieldDefinition
import com.aliothmoon.maafw.domain.OptionDefinition
import com.aliothmoon.maafw.domain.OptionValue
import com.aliothmoon.maafw.domain.PipelineType
import com.aliothmoon.maafw.domain.ProjectDefinition
import com.aliothmoon.maafw.domain.RunConfigurationId
import com.aliothmoon.maafw.domain.UserConfiguration
import com.aliothmoon.maafw.domain.validateInputCandidate
import com.aliothmoon.maafw.telemetry.TelemetrySummary
import kotlinx.serialization.json.*
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive

sealed interface RunPlanResult {
    data class Success(val plan: RunPlan) : RunPlanResult
    data class Invalid(val diagnostics: List<Diagnostic>) : RunPlanResult

    /** 无活动配置 / 空配置 / 全禁用 / 全不适用 */
    data object NoExecutableTasks : RunPlanResult
}

/**
 * 本轮只跑配置里的一段任务，按 instanceId 定位：只影响这一轮，不改 enabled、不落盘
 *
 * 范围外的任务不算跳过，不进 [RunPlan.skippedTasks]；[instanceId] 那条已不在配置里就没有可执行任务
 */
sealed interface TaskRange {
    val instanceId: String

    /** 「从此处运行」：这一条及其后的已勾选任务 */
    data class From(override val instanceId: String) : TaskRange

    /** 「仅运行此任务」：只跑这一条；是用户点名要跑的，没勾选也照跑 */
    data class Only(override val instanceId: String) : TaskRange
}

/** ProjectDefinition + UserConfiguration → RunPlan；UI 不得绕过此模块拼 pipeline JSON */
object RunPlanBuilder {

    // 闭括号必须转义：Android ICU 对孤立 } 抛 PatternSyntaxException（JVM 单测则宽容）
    private val PLACEHOLDER = Regex("""\{([^{}]+)\}""")

    /** [configurationId] 为 null 时跑当前激活的那份；定时规则可以指定别的 */
    /**
     * [clientVersion] / [clientLanguage] 只为拼 agent 的 `PI_*`，默认空表示「不声明」
     * 取值在 app 侧（BuildConfig 与 per-app locale），此处不反查环境，保持纯函数
     *
     * [range] 为 null 时整份配置照常跑；「从此处运行」「仅运行此任务」见 [TaskRange]
     */
    fun build(
        definition: ProjectDefinition,
        config: UserConfiguration,
        configurationId: RunConfigurationId? = null,
        clientVersion: String? = null,
        clientLanguage: String? = null,
        userDataDir: String? = null,
        range: TaskRange? = null,
    ): RunPlanResult {
        val diagnostics = mutableListOf<Diagnostic>()

        val controller = definition.controller(config.activeControllerName)
        val availableResources = definition.resourcesFor(controller)
        val resource = availableResources.firstOrNull { it.name == config.activeResourceName }
            ?: availableResources.firstOrNull()
        if (resource == null) {
            diagnostics += runtimeError("environment", DiagnosticMessages.runtimeNoResource())
            return RunPlanResult.Invalid(diagnostics)
        }

        val runConfiguration = config.configuration(configurationId ?: config.activeConfigurationId)
            ?: return RunPlanResult.NoExecutableTasks
        if (runConfiguration.tasks.isEmpty()) return RunPlanResult.NoExecutableTasks

        // 只编译一次：放进任务循环会让诊断按启用任务数重复
        // 诊断单收一份，是否计入见下面 runtimeTasks 那处
        val globalPatches = mutableListOf<JsonObject>()
        val globalDiagnostics = mutableListOf<Diagnostic>()
        compileOptions(
            definition = definition,
            optionNames = definition.globalOptionNames,
            values = config.globalOptionValues,
            scopeLabel = "global_option",
            controllerName = controller.name,
            resourceName = resource.name,
            patches = globalPatches,
            diagnostics = globalDiagnostics,
        )

        val resourcePatches = mutableListOf<JsonObject>()
        val resourceDiagnostics = mutableListOf<Diagnostic>()
        compileOptions(
            definition = definition,
            optionNames = resource.optionNames,
            values = config.resourceOptionValues[resource.name].orEmpty(),
            scopeLabel = "resource:${resource.name}",
            controllerName = controller.name,
            resourceName = resource.name,
            patches = resourcePatches,
            diagnostics = resourceDiagnostics,
        )

        val controllerPatches = mutableListOf<JsonObject>()
        val controllerDiagnostics = mutableListOf<Diagnostic>()
        compileOptions(
            definition = definition,
            optionNames = controller.optionNames,
            values = config.controllerOptionValues[controller.name].orEmpty(),
            scopeLabel = "controller:${controller.name}",
            controllerName = controller.name,
            resourceName = resource.name,
            patches = controllerPatches,
            diagnostics = controllerDiagnostics,
        )

        val runtimeTasks = mutableListOf<RuntimeTask>()
        val skippedTasks = mutableListOf<SkippedTask>()
        val candidates = when (range) {
            null -> runConfiguration.tasks
            is TaskRange.From -> runConfiguration.tasks.dropWhile { it.instanceId != range.instanceId }
            is TaskRange.Only -> runConfiguration.tasks.filter { it.instanceId == range.instanceId }
        }
        for (configured in candidates) {
            if (!configured.enabled && range !is TaskRange.Only) continue
            // 已不在项目里的任务也只跳过不报错：勾选框已锁，拦下整轮用户只能去删
            val task = definition.task(configured.taskName)
            if (task == null) {
                skippedTasks += SkippedTask(
                    configured.customLabel ?: configured.taskName,
                    UnavailableReasons.missingDefinition(),
                )
                continue
            }
            // Resolver 自动禁用供 UI；此处为运行时兜底
            val unavailable = ConfigurationResolver.checkApplicability(definition, task, controller, resource.name)
            if (unavailable != null) {
                skippedTasks += SkippedTask(configured.customLabel ?: task.label.ifBlank { task.name }, unavailable)
                continue
            }

            val patches = mutableListOf<JsonObject>()
            if (task.pipelineOverride.isNotEmpty()) patches += task.pipelineOverride
            // 协议「Option 覆盖顺序」：task 基础 → global → resource → controller → task option
            patches += globalPatches
            patches += resourcePatches
            patches += controllerPatches
            compileOptions(
                definition = definition,
                optionNames = task.optionNames,
                values = configured.optionValues,
                scopeLabel = "task:${task.name}",
                controllerName = controller.name,
                resourceName = resource.name,
                patches = patches,
                diagnostics = diagnostics,
            )
            if (task.entry == "UpdateData") {
                // 安卓本丸首版只执行仓库扫描，需在任务构建阶段把触发间隔注入检查 node。
                val interval = (definition.options["触发间隔"] as? OptionDefinition.Choice)
                    ?.selectedFrom(configured.optionValues)?.name ?: "每天"
                patches += buildJsonObject {
                    putJsonObject("UD_IsIntervalDue") {
                        putJsonObject("recognition") {
                            put("type", "Custom")
                            putJsonObject("param") {
                                put("custom_recognition", "UpdateDataIntervalRecognition")
                                putJsonObject("custom_recognition_param") {
                                    put("interval", interval)
                                    put("key", "范围:仓库")
                                }
                            }
                        }
                    }
                }
            }
            if (task.entry == "DailyTask") {
                patches += buildJsonObject {
                    putJsonObject("DailyTask") {
                        putJsonObject("attach") { put("configuration", runConfiguration.id.value) }
                    }
                }
            }
            val formationSwitch = when (task.entry) {
                "MatrAndroidSortieEntry" -> "S_首次出阵前执行自定编队"
                "MatrAndroidActivityEntry" -> "A_首次出阵前执行自定编队"
                else -> null
            }
            val initial = formationSwitch != null &&
                (definition.options[formationSwitch] as? OptionDefinition.Choice)
                    ?.selectedCase(configured.optionValues[formationSwitch])?.name == "Yes"
            if (task.entry == "FormationConfig" || initial) {
                try {
                    val field = definition.options["FC_选择预设"] as OptionDefinition.Input
                    val catalog = Json.decodeFromString<FormationCatalog>(field.fields.first { it.name == "catalog" }.default)
                    val values = configured.optionValues["FC_选择预设"] as? OptionValue.Inputs
                    val selected = Json.decodeFromString<List<FormationPreset>>(values?.values?.get("presets") ?: "[]")
                        .filter { it.selected }
                    require(selected.isNotEmpty()) { "请先添加并勾选编队预设" }
                    if (initial) {
                        patches += initialFormationPatch(selected, catalog)
                    } else selected.forEachIndexed { i, preset ->
                        val title = preset.name.ifBlank { "预设${i + 1}" }
                        runtimeTasks += RuntimeTask(
                            taskName = task.name,
                            entry = task.entry,
                            pipelineOverrides = patches + listOf(preset.patch(catalog)),
                            label = "自定编队「$title」",
                            telemetryOptions = TelemetrySummary.summarize(definition, emptyList(), emptyMap()),
                        )
                    }
                } catch (error: Exception) {
                    diagnostics += Diagnostic.error(task.name, UiText.Verbatim("自定编队：${error.message}"))
                }
                if (!initial) continue
            }
            runtimeTasks += RuntimeTask(
                taskName = task.name,
                entry = task.entry,
                pipelineOverrides = patches,
                label = task.label.ifBlank { task.name },
                telemetryOptions = TelemetrySummary.summarize(definition, task.optionNames, configured.optionValues),
            )
        }

        // 有可执行任务才让整轮级诊断参与判定：任务全禁用的配置该报 NoExecutableTasks，
        // 不该因为一个跑不到的 global / resource option 缺 default_case 变成 Invalid
        if (runtimeTasks.isNotEmpty()) {
            diagnostics += globalDiagnostics
            diagnostics += resourceDiagnostics
            diagnostics += controllerDiagnostics
        }

        if (diagnostics.any { it.severity == DiagnosticSeverity.Error }) {
            return RunPlanResult.Invalid(diagnostics)
        }
        if (runtimeTasks.isEmpty()) return RunPlanResult.NoExecutableTasks

        return RunPlanResult.Success(
            RunPlan(
                projectName = definition.name,
                projectVersion = definition.version,
                controller = controller,
                resource = resource,
                runConfigurationId = runConfiguration.id,
                tasks = runtimeTasks,
                agents = definition.agents,
                piEnv = if (definition.agents.isEmpty()) {
                    emptyMap()
                } else {
                    PiAgentEnv.build(
                        projectVersion = definition.version,
                        controller = controller,
                        resource = resource,
                        translations = definition.translations,
                        clientVersion = clientVersion,
                        clientLanguage = clientLanguage,
                        userDataDir = userDataDir,
                    )
                },
                skippedTasks = skippedTasks,
                runDurationLimitMinutes = RunDurationLimit.normalizeOrNull(runConfiguration.runDurationLimitMinutes),
            ),
        )
    }

    /** 每作用域独立 processed set；同名 option 至多处理一次 */
    private fun compileOptions(
        definition: ProjectDefinition,
        optionNames: List<String>,
        values: Map<String, OptionValue>,
        scopeLabel: String,
        controllerName: String,
        resourceName: String,
        patches: MutableList<JsonObject>,
        diagnostics: MutableList<Diagnostic>,
    ) {
        val processed = mutableSetOf<String>()

        fun compile(name: String) {
            if (!processed.add(name)) return
            val option = definition.options[name]
            if (option == null) {
                // 有意跳过的（如 hotkey）加载时已记 warning，不能让它把整轮判成 Invalid
                if (name !in definition.skippedOptionNames) {
                    diagnostics += runtimeError(scopeLabel, DiagnosticMessages.missingReference("option", name))
                }
                return
            }
            // 见 OptionApplicability：不满足即整个跳过，且不记诊断
            if (!option.applicability.matches(controllerName, resourceName)) return
            when (option) {
                is OptionDefinition.Choice -> {
                    // 存的 case 失效与未设值同样回落，与 Resolver 同源
                    val case = option.selectedFrom(values)
                    if (case == null) {
                        diagnostics += runtimeError(
                            scopeLabel,
                            DiagnosticMessages.optionUnsetWithoutDefault(name),
                        )
                        return
                    }
                    if (case.pipelineOverride.isNotEmpty()) patches += case.pipelineOverride
                    case.childOptionNames.forEach { compile(it) }
                }

                is OptionDefinition.Checkbox -> {
                    val selected = option.selectedCases(values[name]).toSet()
                    // 协议要求不带着不满足上下限的选择启动；PI 更新后收紧了限制，旧配置也在这里拦
                    if (!option.acceptsCount(selected.size)) {
                        diagnostics += runtimeError(
                            scopeLabel,
                            DiagnosticMessages.checkboxCountOutOfRange(
                                name,
                                selected.size,
                                option.minCount,
                                option.maxCount,
                            ),
                        )
                        return
                    }
                    // patch 按 definition 声明序，不按用户勾选序
                    for (case in option.cases) {
                        if (case.name !in selected) continue
                        if (case.pipelineOverride.isNotEmpty()) patches += case.pipelineOverride
                        case.childOptionNames.forEach { compile(it) }
                    }
                }

                is OptionDefinition.Input -> {
                    val inputValues = (values[name] as? OptionValue.Inputs)?.values ?: emptyMap()
                    val fields = mutableMapOf<String, Pair<InputFieldDefinition, String>>()
                    var valid = true
                    for (field in option.fields) {
                        val raw = inputValues[field.name] ?: field.default
                        if (!validateInputCandidate(field.pipelineType, field.verify, raw)) {
                            diagnostics += runtimeError(
                                scopeLabel,
                                DiagnosticMessages.invalidInput(
                                    option = name,
                                    input = field.name,
                                    detail = field.patternMessage ?: field.displayValue(raw),
                                ),
                            )
                            valid = false
                        }
                        fields[field.name] = field to raw
                    }
                    if (!valid) return
                    val substituted = substitute(option.pipelineOverride, fields, scopeLabel, name, diagnostics)
                    if (substituted.isNotEmpty()) patches += substituted
                }
            }
        }

        optionNames.forEach { compile(it) }
    }

    private fun substitute(
        element: JsonObject,
        fields: Map<String, Pair<InputFieldDefinition, String>>,
        scopeLabel: String,
        optionName: String,
        diagnostics: MutableList<Diagnostic>,
    ): JsonObject =
        substituteElement(element, fields, scopeLabel, optionName, diagnostics) as JsonObject

    private fun substituteElement(
        element: JsonElement,
        fields: Map<String, Pair<InputFieldDefinition, String>>,
        scopeLabel: String,
        optionName: String,
        diagnostics: MutableList<Diagnostic>,
    ): JsonElement = when (element) {
        is JsonObject -> JsonObject(
            element.mapValues { (_, v) -> substituteElement(v, fields, scopeLabel, optionName, diagnostics) },
        )

        is JsonArray -> JsonArray(
            element.map { substituteElement(it, fields, scopeLabel, optionName, diagnostics) },
        )

        is JsonPrimitive -> {
            if (!element.isString) {
                element
            } else {
                substituteString(element.content, fields, scopeLabel, optionName, diagnostics)
            }
        }
    }

    private fun substituteString(
        content: String,
        fields: Map<String, Pair<InputFieldDefinition, String>>,
        scopeLabel: String,
        optionName: String,
        diagnostics: MutableList<Diagnostic>,
    ): JsonElement {
        // 未命中的 {…} 原样透传：可能是运行期节点表达式，不全是 input 引用
        // 整个 string 恰好是 placeholder 时按 pipelineType 保留类型
        val whole = PLACEHOLDER.matchEntire(content)
        if (whole != null) {
            val (field, raw) = fields[whole.groupValues[1]] ?: return JsonPrimitive(content)
            return typedPrimitive(field, raw, scopeLabel, optionName, diagnostics)
                ?: JsonPrimitive(content)
        }
        val replaced = PLACEHOLDER.replace(content) { match ->
            fields[match.groupValues[1]]?.second ?: match.value
        }
        return JsonPrimitive(replaced)
    }

    private fun typedPrimitive(
        field: InputFieldDefinition,
        raw: String,
        scopeLabel: String,
        optionName: String,
        diagnostics: MutableList<Diagnostic>,
    ): JsonPrimitive? = when (field.pipelineType) {
        PipelineType.StringType -> JsonPrimitive(raw)
        PipelineType.IntType -> raw.toLongOrNull()?.let { JsonPrimitive(it) } ?: run {
            diagnostics += runtimeError(
                scopeLabel,
                DiagnosticMessages.integerConversionFailed(optionName, field.displayValue(raw)),
            )
            null
        }

        PipelineType.BoolType -> raw.toBooleanStrictOrNull()?.let { JsonPrimitive(it) } ?: run {
            diagnostics += runtimeError(
                scopeLabel,
                DiagnosticMessages.booleanConversionFailed(optionName, field.displayValue(raw)),
            )
            null
        }
    }

    private fun runtimeError(source: String, message: UiText) = Diagnostic.error(source, message)
}
