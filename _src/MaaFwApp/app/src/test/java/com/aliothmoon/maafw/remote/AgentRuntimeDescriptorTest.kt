package com.aliothmoon.maafw.remote

import com.aliothmoon.maafw.runner.AgentPayload
import org.junit.Assert.assertEquals
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test

class AgentRuntimeDescriptorTest {

    @Test
    fun `bundle 形态解析出可执行体与占位符 env`() {
        val descriptor = AgentRuntimeDescriptor.parse(
            """
            {
              "runtimes": [
                {
                  "location": "bundle",
                  "executable": "bin/python3",
                  "args": ["-u"],
                  "env": { "PYTHONHOME": "{bundle}/prefix" }
                }
              ]
            }
            """.trimIndent(),
        )
        val entry = descriptor.runtimes.single()
        assertEquals(AgentRuntimeLocation.BUNDLE, entry.location)
        assertEquals("bin/python3", entry.executable)
        assertEquals(listOf("-u"), entry.args)
        assertEquals("{bundle}/prefix", entry.env.getValue("PYTHONHOME"))
    }

    @Test
    fun `nativeLibs 形态可以只写可执行体`() {
        val descriptor = AgentRuntimeDescriptor.parse(
            """{"runtimes":[{"location":"nativeLibs","executable":"libpiagent.so"}]}""",
        )
        val entry = descriptor.runtimes.single()
        assertEquals(AgentRuntimeLocation.NATIVE_LIBS, entry.location)
        assertTrue(entry.args.isEmpty())
        assertTrue(entry.env.isEmpty())
        assertEquals(null, entry.name)
    }

    @Test
    fun `配方给的显示名随条目解析出来`() {
        val descriptor = AgentRuntimeDescriptor.parse(
            """{"runtimes":[{"location":"nativeLibs","executable":"libgo-service.so","name":"go-service"}]}""",
        )
        assertEquals("go-service", descriptor.runtimes.single().name)
    }

    @Test
    fun `多个 runtime 按声明顺序，与 PI 的 agent 数组一一对应`() {
        val descriptor = AgentRuntimeDescriptor.parse(
            """
            {"runtimes":[
              {"location":"nativeLibs","executable":"libgo.so"},
              {"location":"bundle","executable":"bin/algo"}
            ]}
            """.trimIndent(),
        )
        assertEquals(listOf("libgo.so", "bin/algo"), descriptor.runtimes.map { it.executable })
    }

    @Test
    fun `占位符按 bundle 与 nativeLibs 替换`() {
        assertEquals(
            "/tmp/rt/prefix/lib:/data/app/lib/arm64",
            "{bundle}/prefix/lib:{nativeLibs}".resolveAgentPlaceholders("/tmp/rt", "/data/app/lib/arm64"),
        )
    }

    @Test
    fun `args 认占位符`() {
        // args 全部来自构建期的配方，所以占位符由外壳解释；
        // PI 的 child_args 根本不参与拼命令，见 ExecAgentHost
        val entry = AgentRuntimeDescriptor.parse(
            """{"runtimes":[{"location":"bundle","executable":"bin/python3",
               "args":["-u","{bundle}/tools/wrapper.py"]}]}""",
        ).runtimes.single()
        assertEquals(
            listOf("-u", "/tmp/rt/tools/wrapper.py"),
            entry.args.map { it.resolveAgentPlaceholders("/tmp/rt", "/libs") },
        )
    }

    @Test
    fun `非占位符内容原样保留`() {
        assertEquals(
            "a=1;b={unknown}",
            "a=1;b={unknown}".resolveAgentPlaceholders("/tmp/rt", "/libs"),
        )
    }

    @Test
    fun `nativeLibs 条目里写 bundle 占位符直接失败`() {
        // 替成空串会得到看着像绝对路径的 /prefix，排查成本比直接失败高得多
        assertThrows(AgentLaunchException::class.java) {
            "{bundle}/prefix".resolveAgentPlaceholders(null, "/libs")
        }
    }

    @Test
    fun `NoAgentHost 一律失败并带上 PI 声明的 child_exec`() {
        val error = assertThrows(AgentLaunchException::class.java) {
            NoAgentHost.launch(
                AgentLaunchRequest(
                    index = 0,
                    agent = AgentPayload("python", listOf("-u")),
                    identifier = "id",
                    apkPath = "/a.apk",
                    nativeLibraryDir = "/libs",
                    workingDir = "/pi",
                ),
            )
        }
        assertTrue(error.message.orEmpty().contains("python"))
    }
}
