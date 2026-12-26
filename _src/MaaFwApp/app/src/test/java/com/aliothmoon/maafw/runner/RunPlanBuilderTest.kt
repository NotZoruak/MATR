package com.aliothmoon.maafw.runner

import com.aliothmoon.maafw.config.ConfigurationResolver
import com.aliothmoon.maafw.domain.AgentDefinition
import com.aliothmoon.maafw.domain.ConfiguredTask
import com.aliothmoon.maafw.domain.ControllerDefinition
import com.aliothmoon.maafw.domain.OptionCaseDefinition
import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.i18n.isResource
import com.aliothmoon.maafw.domain.OptionDefinition
import com.aliothmoon.maafw.domain.OptionValue
import com.aliothmoon.maafw.domain.ProjectDefinition
import com.aliothmoon.maafw.domain.ResourceDefinition
import com.aliothmoon.maafw.domain.RunConfiguration
import com.aliothmoon.maafw.domain.RunConfigurationId
import com.aliothmoon.maafw.domain.UserConfiguration
import com.aliothmoon.maafw.project.DirectoryProjectSource
import com.aliothmoon.maafw.project.ProjectLoadResult
import com.aliothmoon.maafw.project.ProjectLoader
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.BeforeClass
import org.junit.Test
import java.io.File

class RunPlanBuilderTest {

    companion object {
        private lateinit var definition: ProjectDefinition

        @JvmStatic
        @BeforeClass
        fun loadProject() {
            // 夹具固定在 test/fixtures，不随打包资源更换而变；它没声明 languages，翻译链整条不启动
            val result = ProjectLoader(
                DirectoryProjectSource(File("src/test/fixtures/PI/M9A")),
            ).load()
            definition = (result as ProjectLoadResult.Ready).definition
        }
    }

    private fun configWith(vararg tasks: ConfiguredTask, resource: String = "官服"): UserConfiguration {
        val id = RunConfigurationId("test")
        return UserConfiguration(
            initialized = true,
            activeResourceName = resource,
            configurations = listOf(RunConfiguration(id, "测试", tasks.toList())),
            activeConfigurationId = id,
        )
    }

    @Test
    fun `无活动配置映射为 NoExecutableTasks`() {
        val result = RunPlanBuilder.build(definition, UserConfiguration(initialized = true))
        assertTrue(result is RunPlanResult.NoExecutableTasks)
    }

    @Test
    fun `任务展示名冻进 RuntimeTask`() {
        val labeled = definition.copy(
            tasks = definition.tasks.map {
                if (it.name == "启动游戏") it.copy(label = "开游戏") else it
            },
        )
        val result = RunPlanBuilder.build(labeled, configWith(ConfiguredTask("启动游戏")))
        assertTrue("应编译成功: $result", result is RunPlanResult.Success)
        val task = (result as RunPlanResult.Success).plan.tasks.single()
        assertEquals("启动游戏", task.taskName)
        assertEquals("开游戏", task.label)
    }

    @Test
    fun `夹具 PI 的 agent 声明原样冻结进 RunPlan`() {
        val result = RunPlanBuilder.build(definition, configWith(ConfiguredTask("启动游戏")))
        assertTrue("应编译成功: $result", result is RunPlanResult.Success)
        val agent = (result as RunPlanResult.Success).plan.agents.single()
        // child_exec 与 child_args 都原样透传，Android 上不解释也不改写
        assertEquals("uv", agent.childExec)
        assertEquals(listOf("run", "python", "agent/bootstrap.py"), agent.childArgs)
    }

    @Test
    fun `多个 agent 按声明顺序进 RunPlan`() {
        // 顺序即与运行时描述 runtimes[] 的配对依据，不能重排
        val withAgents = definition.copy(
            agents = listOf(
                AgentDefinition("go-service", emptyList()),
                AgentDefinition("cpp-algo", listOf("--fast")),
            ),
        )
        val result = RunPlanBuilder.build(withAgents, configWith(ConfiguredTask("启动游戏")))
        assertTrue("应编译成功: $result", result is RunPlanResult.Success)
        val plan = (result as RunPlanResult.Success).plan
        assertEquals(listOf("go-service", "cpp-algo"), plan.agents.map { it.childExec })
        assertEquals(listOf("--fast"), plan.agents.last().childArgs)
    }

    @Test
    fun `无 agent 的 PI 编出空 agent 列表`() {
        val result = RunPlanBuilder.build(
            definition.copy(agents = emptyList()),
            configWith(ConfiguredTask("启动游戏")),
        )
        assertTrue("应编译成功: $result", result is RunPlanResult.Success)
        assertTrue((result as RunPlanResult.Success).plan.agents.isEmpty())
    }

    @Test
    fun `引用被跳过的 option 不阻断编译`() {
        val withHotkey = definition.copy(
            tasks = definition.tasks.map {
                if (it.name == "启动游戏") it.copy(optionNames = it.optionNames + "Keymap") else it
            },
            skippedOptionNames = setOf("Keymap"),
        )
        val result = RunPlanBuilder.build(withHotkey, configWith(ConfiguredTask("启动游戏")))
        assertTrue("应编译成功: $result", result is RunPlanResult.Success)
    }

    @Test
    fun `项目里已不存在的启用任务被跳过`() {
        val result = RunPlanBuilder.build(
            definition,
            configWith(ConfiguredTask("已删除的任务"), ConfiguredTask("启动游戏")),
        )
        assertTrue("应编译成功: $result", result is RunPlanResult.Success)
        val plan = (result as RunPlanResult.Success).plan
        assertEquals(listOf("启动游戏"), plan.tasks.map { it.taskName })
        val skipped = plan.skippedTasks.single()
        assertEquals("已删除的任务", skipped.label)
        assertTrue(skipped.reason.isResource(R.string.task_unavailable_missing))
    }

    @Test
    fun `只剩已不存在的任务映射为 NoExecutableTasks`() {
        val result = RunPlanBuilder.build(definition, configWith(ConfiguredTask("已删除的任务")))
        assertTrue(result is RunPlanResult.NoExecutableTasks)
    }

    /** 起点之前的不跑也不算跳过；起点之后没勾选的照旧不跑 */
    @Test
    fun `从此处运行只编起点及其后的已勾选任务`() {
        val first = ConfiguredTask("启动游戏")
        val start = ConfiguredTask("切换账号")
        val config = configWith(first, start, ConfiguredTask("常规作战", enabled = false), ConfiguredTask("启动游戏"))

        val result = RunPlanBuilder.build(definition, config, range = TaskRange.From(start.instanceId))

        assertTrue("应编译成功: $result", result is RunPlanResult.Success)
        val plan = (result as RunPlanResult.Success).plan
        assertEquals(listOf("切换账号", "启动游戏"), plan.tasks.map { it.taskName })
        assertTrue(plan.skippedTasks.isEmpty())
    }

    @Test
    fun `起点已不在配置里映射为 NoExecutableTasks`() {
        val result = RunPlanBuilder.build(definition, configWith(ConfiguredTask("启动游戏")), range = TaskRange.From("gone"))
        assertTrue(result is RunPlanResult.NoExecutableTasks)
    }

    /** 前后的任务都不跑也不算跳过；同名的另一条实例不跟着跑 */
    @Test
    fun `仅运行此任务只编这一条`() {
        val only = ConfiguredTask("切换账号")
        val config = configWith(ConfiguredTask("启动游戏"), only, ConfiguredTask("切换账号"), ConfiguredTask("已删除的任务"))

        val result = RunPlanBuilder.build(definition, config, range = TaskRange.Only(only.instanceId))

        assertTrue("应编译成功: $result", result is RunPlanResult.Success)
        val plan = (result as RunPlanResult.Success).plan
        assertEquals(listOf("切换账号"), plan.tasks.map { it.taskName })
        assertTrue(plan.skippedTasks.isEmpty())
    }

    @Test
    fun `仅运行此任务不看勾选`() {
        val only = ConfiguredTask("切换账号", enabled = false)

        val result = RunPlanBuilder.build(
            definition,
            configWith(ConfiguredTask("启动游戏"), only),
            range = TaskRange.Only(only.instanceId),
        )

        assertTrue("应编译成功: $result", result is RunPlanResult.Success)
        assertEquals(listOf("切换账号"), (result as RunPlanResult.Success).plan.tasks.map { it.taskName })
    }

    @Test
    fun `仅运行的任务已不在配置里映射为 NoExecutableTasks`() {
        val result = RunPlanBuilder.build(definition, configWith(ConfiguredTask("启动游戏")), range = TaskRange.Only("gone"))
        assertTrue(result is RunPlanResult.NoExecutableTasks)
    }

    @Test
    fun `全部禁用映射为 NoExecutableTasks`() {
        val result = RunPlanBuilder.build(
            definition,
            configWith(ConfiguredTask("启动游戏", enabled = false)),
        )
        assertTrue(result is RunPlanResult.NoExecutableTasks)
    }

    @Test
    fun `switch 活动分支的 input placeholder 替换进 pipeline override`() {
        val result = RunPlanBuilder.build(definition, configWith(customStageTask()))
        assertTrue("应编译成功: $result", result is RunPlanResult.Success)
        val plan = (result as RunPlanResult.Success).plan
        assertEquals(1, plan.tasks.size)

        // 嵌入文本 placeholder 保持字符串："{章节号}-{关卡号}" -> "3-9"
        val stagePatch = plan.tasks[0].pipelineOverrides.firstOrNull { patch ->
            patch.stageValue() == "3-9"
        }
        assertTrue("应包含替换后的 stage patch", stagePatch != null)
    }

    @Test
    fun `未命中 input 的 placeholder 原样透传且不阻断编译`() {
        // M9A 在 override 里写 "{节点名}<{输入名}" 运行期表达式，节点引用不是 input
        val result = RunPlanBuilder.build(definition, configWith(customStageTask()))
        assertTrue("表达式 placeholder 不应产生 Invalid: $result", result is RunPlanResult.Success)
        val plan = (result as RunPlanResult.Success).plan
        val expression = plan.tasks[0].pipelineOverrides.firstNotNullOfOrNull { patch ->
            patch.expressionValue()
        }
        assertEquals("{CombatStageOCRInternal}<3", expression)
    }

    @Test
    fun `未设置的 select 回落首个 case`() {
        val result = RunPlanBuilder.build(
            definition,
            configWith(
                ConfiguredTask(
                    taskName = "常规作战",
                    enabled = true,
                    // 自定义作战关卡为 switch 无 default_case，cases 首项是 No
                    optionValues = emptyMap(),
                ),
            ),
        )
        assertTrue("无 default_case 应回落首个 case 而非拦下: $result", result is RunPlanResult.Success)
    }

    @Test
    fun `不适用任务被过滤`() {
        // 切换账号仅适用于官服；切到 B 服后应被过滤
        val id = RunConfigurationId("test")
        val config = UserConfiguration(
            initialized = true,
            activeResourceName = "B 服",
            configurations = listOf(
                RunConfiguration(id, "测试", listOf(ConfiguredTask("切换账号", enabled = true))),
            ),
            activeConfigurationId = id,
        )
        val result = RunPlanBuilder.build(definition, config)
        assertTrue(result is RunPlanResult.NoExecutableTasks)
    }

    @Test
    fun `勾着但不适用的任务带原因记进 skippedTasks，没勾的不记`() {
        val config = configWith(
            ConfiguredTask("切换账号", customLabel = "换号"),
            ConfiguredTask("已删除的任务", enabled = false),
            ConfiguredTask("启动游戏"),
            resource = "B 服",
        )
        val plan = (RunPlanBuilder.build(definition, config) as RunPlanResult.Success).plan
        val skipped = plan.skippedTasks.single()
        assertEquals("换号", skipped.label)
        assertEquals(
            ConfigurationResolver.checkApplicability(
                definition,
                definition.task("切换账号")!!,
                plan.controller,
                "B 服",
            ),
            skipped.reason,
        )
    }

    @Test
    fun `resolver 与 builder 对同一 Unset 语义一致`() {
        // 两边都走 effectiveDefaultCase：Resolver 亮出来的活动 case 必须与 Builder 编译进 plan 的是同一个
        val config = configWith(ConfiguredTask("常规作战", enabled = true))
        val session = ConfigurationResolver.resolve(definition, config)
        val task = session.activeConfiguration!!.tasks.single()
        val switch = task.options.first { it.name == "自定义作战关卡" }
        val option = definition.options.getValue("自定义作战关卡") as OptionDefinition.Choice

        assertEquals(
            listOf(option.cases.first().name),
            switch.activeCases.map { it.name },
        )
        assertTrue("Builder 侧应同样回落而非拦下", RunPlanBuilder.build(definition, config) is RunPlanResult.Success)
    }

    /** 自定义关卡 3-9 的常规作战任务；其余 option 选定避免级联出 Unset 诊断 */
    private fun customStageTask() = ConfiguredTask(
        taskName = "常规作战",
        enabled = true,
        optionValues = mapOf(
            "自定义作战关卡" to OptionValue.SingleCase("Yes"),
            "作战关卡(自定义)" to OptionValue.Inputs(mapOf("章节号" to "3", "关卡号" to "9")),
            "主线关卡难度" to firstCaseOf("主线关卡难度"),
            "吃糖" to firstCaseOf("吃糖"),
            "自定义作战次数" to firstCaseOf("自定义作战次数"),
            "掉落统计上报" to firstCaseOf("掉落统计上报"),
        ),
    )

    /** 选择无子 option 的 case，避免测试再级联出 Unset 诊断 */
    private fun firstCaseOf(optionName: String): OptionValue.SingleCase {
        val option = definition.options.getValue(optionName)
        check(option is OptionDefinition.Choice) { "非 choice option: $optionName" }
        val case = option.cases.firstOrNull { it.childOptionNames.isEmpty() } ?: option.cases.first()
        return OptionValue.SingleCase(case.name)
    }

    /** 提取 SelectCombatStage.action.param.custom_action_param.stage */
    private fun JsonObject.stageValue(): String? = runCatching {
        this["SelectCombatStage"]!!.jsonObject["action"]!!.jsonObject["param"]!!
            .jsonObject["custom_action_param"]!!.jsonObject["stage"]!!.jsonPrimitive.content
    }.getOrNull()

    /** 提取 CombatStageGate.recognition.param.custom_recognition_param.expression */
    private fun JsonObject.expressionValue(): String? = runCatching {
        this["CombatStageGate"]!!.jsonObject["recognition"]!!.jsonObject["param"]!!
            .jsonObject["custom_recognition_param"]!!.jsonObject["expression"]!!.jsonPrimitive.content
    }.getOrNull()
    /** 选中的 controller 决定追加的资源、controller option，以及哪些限定了 controller 的任务能进计划 */
    @Test
    fun `selected controller drives attach paths, controller options and task filtering`() {
        val cloudPatch = JsonObject(mapOf("StartUpGame" to JsonObject(mapOf("enabled" to JsonPrimitive(true)))))
        val withCloud = definition.copy(
            controllers = listOf(
                ControllerDefinition(name = "ADB", type = "Adb", attachResourcePaths = listOf("resource_adb")),
                ControllerDefinition(
                    name = "CloudADB",
                    type = "Adb",
                    attachResourcePaths = listOf("resource_adb", "resource_cloud_adb"),
                    optionNames = listOf("CloudClient"),
                ),
            ),
            options = definition.options + (
                "CloudClient" to OptionDefinition.Select(
                    name = "CloudClient",
                    label = "CloudClient",
                    description = null,
                    cases = listOf(OptionCaseDefinition("Cloud", "Cloud", null, cloudPatch, emptyList())),
                    defaultCase = "Cloud",
                )
            ),
            // 夹具的资源与启动游戏只写了 ADB；这里放开到两个，另起一条只限 ADB 的任务
            resources = definition.resources.map {
                if (it.name == "官服") it.copy(controllers = it.controllers + "CloudADB") else it
            },
            tasks = definition.tasks.map {
                if (it.name == "启动游戏") it.copy(controllers = listOf("ADB", "CloudADB")) else it
            } + definition.task("启动游戏")!!.copy(name = "仅本地", controllers = listOf("ADB")),
        )
        val config = configWith(ConfiguredTask("启动游戏"), ConfiguredTask("仅本地"))
            .copy(activeControllerName = "CloudADB")

        val plan = (RunPlanBuilder.build(withCloud, config) as RunPlanResult.Success).plan
        assertEquals("CloudADB", plan.controller.name)
        assertEquals(listOf("resource_adb", "resource_cloud_adb"), plan.controller.attachResourcePaths)
        assertEquals(listOf("启动游戏"), plan.tasks.map { it.taskName })
        assertTrue(cloudPatch in plan.tasks.single().pipelineOverrides)

        val local = (RunPlanBuilder.build(withCloud, config.copy(activeControllerName = null)) as RunPlanResult.Success).plan
        assertEquals("ADB", local.controller.name)
        assertEquals(listOf("启动游戏", "仅本地"), local.tasks.map { it.taskName })
        assertTrue(local.tasks.none { cloudPatch in it.pipelineOverrides })
    }

    @Test
    fun `resource controller filter falls back to compatible resource and rejects when none match`() {
        val withScopedResources = definition.copy(
            controllers = listOf(
                ControllerDefinition(name = "ADB", type = "Adb"),
                ControllerDefinition(name = "CloudADB", type = "Adb"),
            ),
            resources = listOf(
                ResourceDefinition("官服", listOf("./base")),
                ResourceDefinition("云专属", listOf("./cloud"), controllers = listOf("CloudADB")),
            ),
            tasks = definition.tasks.map {
                if (it.name == "启动游戏") it.copy(controllers = listOf("ADB", "CloudADB")) else it
            },
        )
        val cloudSelected = configWith(ConfiguredTask("启动游戏"), resource = "云专属")
            .copy(activeControllerName = "ADB")
        val fallbackPlan = (RunPlanBuilder.build(withScopedResources, cloudSelected) as RunPlanResult.Success).plan
        assertEquals("官服", fallbackPlan.resource.name)

        val onlyWinResources = withScopedResources.copy(
            resources = listOf(ResourceDefinition("桌面", listOf("./win"), controllers = listOf("Win32"))),
        )
        assertTrue(RunPlanBuilder.build(onlyWinResources, cloudSelected) is RunPlanResult.Invalid)
    }

    @Test
    fun `userDataDir is forwarded to agent PI_USER_DATA_DIR`() {
        val withAgents = definition.copy(agents = listOf(AgentDefinition("python", listOf("main.py"))))
        val result = RunPlanBuilder.build(
            definition = withAgents,
            config = configWith(ConfiguredTask("启动游戏")),
            userDataDir = "/data/pi",
        ) as RunPlanResult.Success
        assertEquals("/data/pi", result.plan.piEnv["PI_USER_DATA_DIR"])
        assertEquals("v2.11.0", result.plan.piEnv["PI_INTERFACE_VERSION"])
    }
}
