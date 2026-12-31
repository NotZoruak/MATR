package com.aliothmoon.maafw.ui.honmaru

import android.graphics.BitmapFactory
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import com.aliothmoon.maafw.constant.AppFiles
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.aliothmoon.maafw.constant.AppPaths
import java.io.File
import java.io.FileOutputStream
import java.nio.file.Files
import java.nio.file.StandardCopyOption
import java.time.Instant
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive

data class WarehouseSnapshotUi(
    val recordedAt: Instant,
    val values: Map<String, Int>,
)

data class WarehouseUiState(
    val loading: Boolean = true,
    val coreResources: Map<String, Int> = emptyMap(),
    val icons: Map<String, ImageBitmap> = emptyMap(),
    val history: List<WarehouseSnapshotUi> = emptyList(),
)

class WarehouseViewModel : ViewModel() {
    private val _uiState = MutableStateFlow(WarehouseUiState())
    val uiState: StateFlow<WarehouseUiState> = _uiState.asStateFlow()

    fun refresh() {
        viewModelScope.launch(Dispatchers.IO) {
            _uiState.value = readWarehouse()
        }
    }

    fun deleteSnapshot(recordedAt: Instant) {
        viewModelScope.launch(Dispatchers.IO) {
            val file = File(AppPaths.ROOT, "matr-progress/warehouse.json")
            runCatching {
                val root = Json.parseToJsonElement(file.readText()).jsonObject.toMutableMap()
                val history = root["resource_history"]?.jsonArray.orEmpty()
                    .filterNot { snapshot ->
                        snapshot.jsonObject["recorded_at"]?.jsonPrimitive?.content == recordedAt.toString()
                    }
                val updated = kotlinx.serialization.json.buildJsonObject {
                    root.forEach { (key, value) ->
                        if (key == "resource_history") put(key, kotlinx.serialization.json.buildJsonArray {
                            history.forEach(::add)
                        }) else put(key, value)
                    }
                }
                val temporary = File(file.parentFile, "${file.name}.tmp")
                FileOutputStream(temporary).use { it.write(updated.toString().toByteArray(Charsets.UTF_8)) }
                Files.move(temporary.toPath(), file.toPath(), StandardCopyOption.REPLACE_EXISTING,
                    StandardCopyOption.ATOMIC_MOVE)
                _uiState.value = readWarehouse()
            }
        }
    }

    private fun readWarehouse(): WarehouseUiState {
        val file = File(AppPaths.ROOT, "matr-progress/warehouse.json")
        if (!file.isFile) return WarehouseUiState(loading = false)
        return runCatching {
            val root = Json.parseToJsonElement(file.readText()).jsonObject
            val core = readIntMap(root["core_resources"]?.jsonObject)
            val iconDir = File(AppPaths.ROOT, AppFiles.PI_DIR + "/resource/base/image/resource-icon")
            val icons = listOf("木炭", "玉钢", "冷却材", "砥石").mapNotNull { name ->
                val file = File(iconDir, if (name == "玉钢") "玉鋼.jpg" else "$name.jpg")
                BitmapFactory.decodeFile(file.path)?.let { name to it.asImageBitmap() }
            }.toMap()
            val history = root["resource_history"]?.let { element ->
                element.jsonArray.mapNotNull { snapshot ->
                    val obj = snapshot.jsonObject
                    val recordedAt = obj["recorded_at"]?.jsonPrimitive?.content
                        ?.let { value -> runCatching { Instant.parse(value) }.getOrNull() }
                        ?: return@mapNotNull null
                    WarehouseSnapshotUi(recordedAt, readIntMap(obj["values"]?.jsonObject))
                }
            }.orEmpty().sortedByDescending { it.recordedAt }
            WarehouseUiState(
                loading = false,
                coreResources = core,
                icons = icons,
                history = history,
            )
        }.getOrElse { WarehouseUiState(loading = false) }
    }

    private fun readIntMap(value: kotlinx.serialization.json.JsonObject?): Map<String, Int> =
        value?.mapNotNull { (key, item) -> item.jsonPrimitive.intOrNull?.let { key to it } }
            ?.toMap()
            .orEmpty()
}

private val kotlinx.serialization.json.JsonPrimitive.intOrNull: Int?
    get() = content.toIntOrNull()

fun WarehouseSnapshotUi.displayTime(): String =
    DateTimeFormatter.ofPattern("MM月dd日 HH:mm").withZone(ZoneId.systemDefault()).format(recordedAt)
