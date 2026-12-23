package com.aliothmoon.maafw.config

import com.aliothmoon.maafw.domain.ConfigurationTemplate
import com.aliothmoon.maafw.domain.ConfiguredTask
import com.aliothmoon.maafw.domain.ControllerDefinition
import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.i18n.isResource
import com.aliothmoon.maafw.domain.OptionApplicability
import com.aliothmoon.maafw.domain.OptionCaseDefinition
import com.aliothmoon.maafw.domain.OptionDefinition
import com.aliothmoon.maafw.domain.OptionKind
import com.aliothmoon.maafw.domain.OptionValue
import com.aliothmoon.maafw.domain.ProjectDefinition
import com.aliothmoon.maafw.domain.ResourceDefinition
import com.aliothmoon.maafw.domain.RunConfiguration
import com.aliothmoon.maafw.domain.RunConfigurationId
import com.aliothmoon.maafw.domain.TaskDefinition
import com.aliothmoon.maafw.domain.TaskGroupDefinition
import com.aliothmoon.maafw.domain.TemplateTask
import com.aliothmoon.maafw.domain.UserConfiguration
import kotlinx.serialization.json.JsonObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class ConfigurationResolverTest {

    private val emptyJson = JsonObject(emptyMap())

    private fun task(
        name: String,
        resources: List<String> = emptyList(),
        optionNames: List<String> = emptyList(),
        groups: List<String> = emptyList(),
        controllers: List<String> = emptyList(),
    ) = TaskDefinition(
        name = name,
        entry = "E_$name",
        label = name,
        description = null,
        groups = groups,
        optionNames = optionNames,
        pipelineOverride = emptyJson,
        controllers = controllers,
        resources = resources,
        defaultCheck = true,
    )

    private fun definition(
        tasks: List<TaskDefinition> = listOf(task("T1"), task("T2", resources = listOf("B服"))),
        options: Map<String, OptionDefinition> = emptyMap(),
        templates: List<ConfigurationTemplate> = emptyList(),
        resources: List<ResourceDefinition> = listOf(
            ResourceDefinition("官服", listOf("./base")),
            ResourceDefinition("B服", listOf("./bili")),
        ),
        controllers: List<ControllerDefinition> = listOf(ControllerDefinition()),
    ) = ProjectDefinition(
        name = "demo",
        version = "1",
        controllers = controllers,
        resources = resources,
        tasks = tasks,
        groups = listOf(TaskGroupDefinition(name = "ungrouped", isUngrouped = true)),
        options = options,
        templates = templates,
    )

    @Test
    fun `initialize creates configuration from each preset`() {
        val def = definition(
            templates = listOf(
                ConfigurationTemplate(
                    name = "Daily",
                    label = "日常",
                    description = null,
                    tasks = listOf(TemplateTask("T1", enabled = true, optionValues = emptyMap())),
                ),
            ),
        )
        val result = ConfigurationResolver.initialize(def, UserConfiguration())
        assertTrue(result.initialized)
        assertEquals(1, result.configurations.size)
        assertEquals("日常", result.configurations.single().name)
        assertEquals("官服", result.activeResourceName)
        assertEquals(result.configurations.single().id, result.activeConfigurationId)
    }

    @Test
    fun `createFromTemplate filters tasks and uses custom name`() {
        val def = definition(
            templates = listOf(
                ConfigurationTemplate(
                    name = "P",
                    label = "模板",
                    description = null,
                    tasks = listOf(
                        TemplateTask("T1", true, emptyMap()),
                        TemplateTask("T2", false, emptyMap()),
                    ),
                ),
            ),
        )
        val created = ConfigurationResolver.createFromTemplate(
            definition = def,
            templateName = "P",
            configurationName = "自定义",
            taskNames = listOf("T1"),
        )
        assertNotNull(created)
        assertEquals("自定义", created!!.name)
        assertEquals(listOf("T1"), created.tasks.map { it.taskName })
    }

    @Test
    fun `resource selection falls back with warning when missing`() {
        val session = ConfigurationResolver.resolve(
            definition(),
            UserConfiguration(
                initialized = true,
                activeResourceName = "不存在",
                configurations = listOf(RunConfiguration(RunConfigurationId("c1"), "A")),
                activeConfigurationId = RunConfigurationId("c1"),
            ),
        )
        assertEquals("官服", session.environment.resource?.name)
        assertTrue(
            session.diagnostics.any {
                it.message.isResource(R.string.diagnostic_resource_selection_missing)
            },
        )
    }

    @Test
    fun `task resource mismatch marks unavailable`() {
        val session = ConfigurationResolver.resolve(
            definition(),
            UserConfiguration(
                initialized = true,
                activeResourceName = "官服",
                configurations = listOf(
                    RunConfiguration(
                        id = RunConfigurationId("c1"),
                        name = "A",
                        tasks = listOf(ConfiguredTask("T2", instanceId = "i2")),
                    ),
                ),
                activeConfigurationId = RunConfigurationId("c1"),
            ),
        )
        val task = session.activeConfiguration!!.tasks.single()
        assertFalse(task.applicable)
        assertTrue(task.unavailableReason.isResource(R.string.task_unavailable_resource))
    }

    /** controller / resource 不匹配都保留勾选意图、按跳过显示；只有 controller 不匹配在目录里不能再加 */
    @Test
    fun `controller mismatch is unsupported while resource mismatch keeps intent`() {
        val def = definition(tasks = listOf(task("PC", controllers = listOf("Win32")), task("T2", resources = listOf("B服"))))
        val session = ConfigurationResolver.resolve(
            def,
            UserConfiguration(
                initialized = true,
                activeResourceName = "官服",
                configurations = listOf(
                    RunConfiguration(
                        id = RunConfigurationId("c1"),
                        name = "A",
                        tasks = listOf(ConfiguredTask("PC", instanceId = "i1"), ConfiguredTask("T2", instanceId = "i2")),
                    ),
                ),
                activeConfigurationId = RunConfigurationId("c1"),
            ),
        )
        val (pc, bili) = session.activeConfiguration!!.tasks
        assertTrue(pc.checkedForDisplay)
        assertTrue(pc.skipped)
        assertFalse(pc.toggleable)
        assertTrue(pc.unavailableReason.isResource(R.string.task_unavailable_controller))
        assertTrue(bili.checkedForDisplay)
        assertTrue(bili.skipped)
        assertFalse(bili.toggleable)

        val catalog = session.taskCatalog.flatMap { it.tasks }.associateBy { it.taskName }
        assertTrue(catalog.getValue("PC").unsupported)
        assertFalse(catalog.getValue("T2").unsupported)
    }

    @Test
    fun `createFromTemplate leaves unsupported tasks unchecked`() {
        val def = definition(
            tasks = listOf(task("T1"), task("PC", controllers = listOf("Win32"))),
            templates = listOf(
                ConfigurationTemplate(
                    name = "Daily",
                    label = "日常",
                    description = null,
                    tasks = listOf(
                        TemplateTask("T1", enabled = true, optionValues = emptyMap()),
                        TemplateTask("PC", enabled = true, optionValues = emptyMap()),
                    ),
                ),
            ),
        )
        val created = ConfigurationResolver.createFromTemplate(def, "Daily")!!
        assertEquals(listOf("T1" to true, "PC" to false), created.tasks.map { it.taskName to it.enabled })
    }

    @Test
    fun `select option without default falls back to first case`() {
        val option = OptionDefinition.Select(
            name = "mode",
            label = "模式",
            description = null,
            cases = listOf(
                OptionCaseDefinition("a", "A", null, emptyJson, emptyList()),
                OptionCaseDefinition("b", "B", null, emptyJson, emptyList()),
            ),
            defaultCase = null,
        )
        val def = definition(
            tasks = listOf(task("T1", optionNames = listOf("mode"))),
            options = mapOf("mode" to option),
        )
        val session = ConfigurationResolver.resolve(
            def,
            UserConfiguration(
                initialized = true,
                activeResourceName = "官服",
                configurations = listOf(
                    RunConfiguration(
                        id = RunConfigurationId("c1"),
                        name = "A",
                        tasks = listOf(ConfiguredTask("T1", instanceId = "i1")),
                    ),
                ),
                activeConfigurationId = RunConfigurationId("c1"),
            ),
        )
        val editor = session.activeConfiguration!!.tasks.single().options.single()
        assertEquals(OptionKind.Select, editor.kind)
        // 用户没设值，value 仍是 null；选中态来自 effectiveDefaultCase 的回落
        assertNull(editor.value)
        assertEquals(listOf("a"), editor.cases.filter { it.active }.map { it.name })
    }

    @Test
    fun `switch default case activates branch`() {
        val option = OptionDefinition.Switch(
            name = "sw",
            label = "开关",
            description = null,
            cases = listOf(
                OptionCaseDefinition("Yes", "开", null, emptyJson, emptyList()),
                OptionCaseDefinition("No", "关", null, emptyJson, emptyList()),
            ),
            defaultCase = "Yes",
        )
        val def = definition(
            tasks = listOf(task("T1", optionNames = listOf("sw"))),
            options = mapOf("sw" to option),
        )
        val session = ConfigurationResolver.resolve(
            def,
            UserConfiguration(
                initialized = true,
                activeResourceName = "官服",
                configurations = listOf(
                    RunConfiguration(
                        id = RunConfigurationId("c1"),
                        name = "A",
                        tasks = listOf(ConfiguredTask("T1", instanceId = "i1")),
                    ),
                ),
                activeConfigurationId = RunConfigurationId("c1"),
            ),
        )
        val cases = session.activeConfiguration!!.tasks.single().options.single().cases
        assertEquals(listOf(true, false), cases.map { it.active })
    }

    @Test
    fun `missing configured task is marked missingDefinition`() {
        val session = ConfigurationResolver.resolve(
            definition(),
            UserConfiguration(
                initialized = true,
                activeResourceName = "官服",
                configurations = listOf(
                    RunConfiguration(
                        id = RunConfigurationId("c1"),
                        name = "A",
                        tasks = listOf(ConfiguredTask("Nope", instanceId = "x")),
                    ),
                ),
                activeConfigurationId = RunConfigurationId("c1"),
            ),
        )
        val task = session.activeConfiguration!!.tasks.single()
        assertTrue(task.missingDefinition)
        assertTrue(task.unavailableReason.isResource(R.string.task_unavailable_missing))
        assertTrue(task.skipped)
        assertFalse(task.toggleable)
    }

    @Test
    fun `checkApplicability accepts empty resource filter`() {
        val def = definition()
        val t = def.task("T1")!!
        assertNull(ConfigurationResolver.checkApplicability(def, t, def.controller(null), "官服"))
    }

    private val localAndCloud = listOf(
        ControllerDefinition(name = "ADB", type = "Adb", label = "安卓端"),
        ControllerDefinition(name = "CloudADB", type = "Adb", label = "云游戏", optionNames = listOf("CloudOnly")),
    )

    private fun selecting(controllerName: String?, vararg tasks: ConfiguredTask): UserConfiguration {
        val id = RunConfigurationId("c")
        return UserConfiguration(
            initialized = true,
            activeResourceName = "官服",
            activeControllerName = controllerName,
            configurations = listOf(RunConfiguration(id, "配置", tasks.toList())),
            activeConfigurationId = id,
        )
    }

    /** 换个 controller 就能跑的任务提示切换；一个都跑不了的才算 unsupported */
    @Test
    fun `task limited to another Adb controller waits for a switch instead of being unsupported`() {
        val def = definition(
            tasks = listOf(
                task("Local", controllers = listOf("ADB")),
                task("Both", controllers = listOf("ADB", "CloudADB")),
                task("PC", controllers = listOf("Win32")),
            ),
            controllers = localAndCloud,
        )
        val session = ConfigurationResolver.resolve(
            def,
            selecting("CloudADB", ConfiguredTask("Local"), ConfiguredTask("Both"), ConfiguredTask("PC")),
        )
        assertEquals("CloudADB", session.environment.controller.name)
        assertEquals(listOf("ADB", "CloudADB"), session.environment.controllerCandidates.map { it.name })

        val tasks = session.activeConfiguration!!.tasks.associateBy { it.taskName }
        val local = tasks.getValue("Local")
        assertFalse(local.applicable)
        assertTrue(local.checkedForDisplay)
        assertTrue(local.unavailableReason.isResource(R.string.task_unavailable_controller_switch, "安卓端"))
        assertTrue(tasks.getValue("Both").applicable)
        assertTrue(tasks.getValue("PC").unavailableReason.isResource(R.string.task_unavailable_controller))

        val catalog = session.taskCatalog.flatMap { it.tasks }.associateBy { it.taskName }
        assertFalse(catalog.getValue("Local").unsupported)
        assertTrue(catalog.getValue("PC").unsupported)

        // 切回本地客户端就恢复
        val back = ConfigurationResolver.resolve(def, selecting("ADB", ConfiguredTask("Local")))
        assertTrue(back.activeConfiguration!!.tasks.single().applicable)
    }

    @Test
    fun `controller options and controller-scoped task options follow the selection`() {
        fun select(name: String, controllers: List<String>) = OptionDefinition.Select(
            name = name,
            label = name,
            description = null,
            cases = listOf(OptionCaseDefinition("a", "A", null, emptyJson, emptyList())),
            defaultCase = null,
            applicability = OptionApplicability(controllers = controllers),
        )
        val def = definition(
            tasks = listOf(task("T1", optionNames = listOf("LocalOnly", "CloudOnly"))),
            options = mapOf(
                "LocalOnly" to select("LocalOnly", listOf("ADB")),
                "CloudOnly" to select("CloudOnly", listOf("CloudADB")),
            ),
            controllers = localAndCloud,
        )
        val cloud = ConfigurationResolver.resolve(def, selecting("CloudADB", ConfiguredTask("T1")))
        assertEquals(listOf("CloudOnly"), cloud.controllerOptions.map { it.name })
        assertEquals(listOf("CloudOnly"), cloud.activeConfiguration!!.tasks.single().options.map { it.name })

        val local = ConfigurationResolver.resolve(def, selecting(null, ConfiguredTask("T1")))
        assertEquals("ADB", local.environment.controller.name)
        assertTrue(local.controllerOptions.isEmpty())
        assertEquals(listOf("LocalOnly"), local.activeConfiguration!!.tasks.single().options.map { it.name })
    }

    @Test
    fun `controller selection falls back to the first with a warning when missing`() {
        val session = ConfigurationResolver.resolve(
            definition(controllers = localAndCloud),
            selecting("Gone"),
        )
        assertEquals("ADB", session.environment.controller.name)
        assertTrue(
            session.diagnostics.any { it.message.isResource(R.string.diagnostic_controller_selection_missing) },
        )
    }

    @Test
    fun `initialize skips presets incompatible with initial controller and picks first compatible resource`() {
        val def = definition(
            controllers = localAndCloud,
            resources = listOf(
                ResourceDefinition("WinOnly", listOf("./win"), controllers = listOf("Win32")),
                ResourceDefinition("CloudOnly", listOf("./cloud"), controllers = listOf("CloudADB")),
                ResourceDefinition("Shared", listOf("./base")),
            ),
            templates = listOf(
                ConfigurationTemplate("Desktop", "桌面预设", null, listOf(TemplateTask("T1", true, emptyMap())), controllers = listOf("Win32")),
                ConfigurationTemplate("Cloud", "云游戏预设", null, listOf(TemplateTask("T1", true, emptyMap())), controllers = listOf("CloudADB")),
                ConfigurationTemplate("Local", "本地预设", null, listOf(TemplateTask("T1", true, emptyMap())), controllers = listOf("ADB")),
                ConfigurationTemplate("Any", "通用预设", null, listOf(TemplateTask("T1", true, emptyMap()))),
            ),
        )
        val result = ConfigurationResolver.initialize(def, UserConfiguration())
        assertEquals(listOf("本地预设", "通用预设"), result.configurations.map { it.name })
        assertEquals("Shared", result.activeResourceName)
    }

    @Test
    fun `preset controller filter hides non-Adb presets and disables other-Adb presets with switch reason`() {
        val def = definition(
            controllers = localAndCloud,
            templates = listOf(
                ConfigurationTemplate("Any", "通用", null, emptyList()),
                ConfigurationTemplate("Local", "本地", null, emptyList(), controllers = listOf("ADB")),
                ConfigurationTemplate("Cloud", "云游戏", null, emptyList(), controllers = listOf("CloudADB")),
                ConfigurationTemplate("PC", "桌面", null, emptyList(), controllers = listOf("Win32")),
            ),
        )
        val localSession = ConfigurationResolver.resolve(def, selecting("ADB"))
        assertEquals(listOf("Any", "Local", "Cloud"), localSession.templates.map { it.template.name })
        val localByName = localSession.templates.associateBy { it.template.name }
        assertTrue(localByName.getValue("Any").applicable)
        assertTrue(localByName.getValue("Local").applicable)
        assertFalse(localByName.getValue("Cloud").applicable)
        assertTrue(
            localByName.getValue("Cloud").unavailableReason
                .isResource(R.string.task_unavailable_controller_switch, "云游戏"),
        )

        val cloudSession = ConfigurationResolver.resolve(def, selecting("CloudADB"))
        val cloudByName = cloudSession.templates.associateBy { it.template.name }
        assertFalse(cloudByName.getValue("Local").applicable)
        assertTrue(
            cloudByName.getValue("Local").unavailableReason
                .isResource(R.string.task_unavailable_controller_switch, "安卓端"),
        )
        assertTrue(cloudByName.getValue("Cloud").applicable)
    }

    @Test
    fun `resource controller filter hides mismatched resources and preserves dormant selection across switches`() {
        val def = definition(
            controllers = localAndCloud,
            resources = listOf(
                ResourceDefinition("Shared", listOf("./base")),
                ResourceDefinition("CloudRes", listOf("./cloud"), controllers = listOf("CloudADB")),
                ResourceDefinition("PcRes", listOf("./pc"), controllers = listOf("Win32")),
            ),
        )
        // 在 CloudADB 下选中 CloudRes
        val cloudConfig = UserConfiguration(
            initialized = true,
            activeControllerName = "CloudADB",
            activeResourceName = "CloudRes",
        )
        val cloudSession = ConfigurationResolver.resolve(def, cloudConfig)
        assertEquals(listOf("Shared", "CloudRes"), cloudSession.environment.resourceCandidates.map { it.name })
        assertEquals("CloudRes", cloudSession.environment.resource?.name)
        assertTrue(cloudSession.diagnostics.isEmpty())

        // 切回 ADB：CloudRes 不出现在候选中，回退到 Shared，且不报「resource 已不存在」警告
        val localConfig = cloudConfig.copy(activeControllerName = "ADB")
        val localSession = ConfigurationResolver.resolve(def, localConfig)
        assertEquals(listOf("Shared"), localSession.environment.resourceCandidates.map { it.name })
        assertEquals("Shared", localSession.environment.resource?.name)
        assertNull(ConfigurationResolver.staleResourceSelection(def, localConfig))
        assertTrue(localSession.diagnostics.isEmpty())
    }
}
