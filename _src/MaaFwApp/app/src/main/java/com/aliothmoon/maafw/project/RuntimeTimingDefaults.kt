package com.aliothmoon.maafw.project

import com.aliothmoon.maafw.config.UserConfigurationStore
import com.aliothmoon.maafw.domain.OptionValue
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.flow.first
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import timber.log.Timber
import java.io.File
import java.nio.file.AtomicMoveNotSupportedException
import java.nio.file.Files
import java.nio.file.StandardCopyOption

/**
 * 把“运行设置”写入解包资源中的 default_pipeline.json。
 *
 * 仅在进程启动、PI 就绪后调用一次；运行中保存设置不会改文件，因此需要重启后由
 * MaaFramework 重新加载默认属性。node 自身显式声明的字段仍保持最高优先级。
 */
internal object RuntimeTimingDefaults {
    const val OPTION_NAME = "运行设置"
    const val MAX_VALUE = 60_000

    private val defaults = linkedMapOf(
        "pre_delay" to 100,
        "post_delay" to 100,
        "rate_limit" to 500,
    )
    private val prettyJson = Json {
        prettyPrint = true
        prettyPrintIndent = "  "
    }

    suspend fun read(configurationStore: UserConfigurationStore): Map<String, Int> {
        val inputs = try {
            val option = configurationStore.data.first().globalOptionValues[OPTION_NAME]
            (option as? OptionValue.Inputs)?.values.orEmpty()
        } catch (error: CancellationException) {
            throw error
        } catch (error: Exception) {
            Timber.w(error, "读取运行设置失败，使用打包默认值")
            emptyMap()
        }
        return defaults.mapValues { (name, fallback) ->
            inputs[name]?.toIntOrNull()?.takeIf { it in 0..MAX_VALUE } ?: fallback
        }
    }

    fun apply(installedDir: File, values: Map<String, Int>) {
        try {
            val file = File(installedDir, "resource/base/default_pipeline.json")
            if (!file.isFile) {
                Timber.w("默认时间配置不存在：%s", file.absolutePath)
                return
            }
            val root = Json.parseToJsonElement(file.readText()).jsonObject
            val defaultsObject = (root["Default"] as? JsonObject)?.toMutableMap() ?: mutableMapOf()
            defaults.forEach { (name, fallback) ->
                val value = values[name]?.takeIf { it in 0..MAX_VALUE } ?: fallback
                defaultsObject[name] = JsonPrimitive(value)
            }
            val updated = JsonObject(root.toMutableMap().apply { put("Default", JsonObject(defaultsObject)) })
            val temp = File(file.parentFile, "${file.name}.tmp")
            temp.writeText(prettyJson.encodeToString(JsonObject.serializer(), updated) + "\n")
            try {
                Files.move(
                    temp.toPath(),
                    file.toPath(),
                    StandardCopyOption.REPLACE_EXISTING,
                    StandardCopyOption.ATOMIC_MOVE,
                )
            } catch (_: AtomicMoveNotSupportedException) {
                Files.move(temp.toPath(), file.toPath(), StandardCopyOption.REPLACE_EXISTING)
            }
            Timber.i(
                "默认时间配置已应用：pre_delay=%d post_delay=%d rate_limit=%d",
                defaultsObject.getValue("pre_delay").jsonPrimitive.int,
                defaultsObject.getValue("post_delay").jsonPrimitive.int,
                defaultsObject.getValue("rate_limit").jsonPrimitive.int,
            )
        } catch (error: Exception) {
            // 用户设置损坏不能阻止 PI 就绪，保留资源内现有默认值继续启动。
            Timber.w(error, "写入默认时间配置失败，沿用资源现值")
        }
    }
}
