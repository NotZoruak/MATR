package com.aliothmoon.maafw.ui.honmaru

import android.graphics.BitmapFactory
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.asImageBitmap
import com.aliothmoon.maafw.constant.AppFiles
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.aliothmoon.maafw.constant.AppPaths
import java.io.File
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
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
    val sourceIndex: Int,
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

    private val access = Mutex()
    private val messages = kotlinx.coroutines.flow.MutableSharedFlow<String>()
    val errors: kotlinx.coroutines.flow.SharedFlow<String> = messages

    fun refresh() {
        viewModelScope.launch(Dispatchers.IO) {
            access.withLock { _uiState.value = readWarehouse() }
        }
    }

    fun deletePoint(point: WarehouseSnapshotUi, name: String) {
        viewModelScope.launch(Dispatchers.IO) {
            access.withLock {
                val file = File(AppPaths.ROOT, "matr-progress/warehouse.json")
                try {
                    val original = file.readText()
                    val updated = removeWarehousePoint(Json.parseToJsonElement(original).jsonObject, point, name)
                    val temporary = File.createTempFile("warehouse-", ".tmp", file.parentFile)
                    try {
                        temporary.writeText(updated.toString())
                        check(file.readText() == original)
                        Files.move(temporary.toPath(), file.toPath(), StandardCopyOption.REPLACE_EXISTING,
                            StandardCopyOption.ATOMIC_MOVE)
                    } finally {
                        temporary.delete()
                    }
                } catch (error: Exception) {
                    messages.emit("删除失败，请刷新仓库后重试")
                }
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
                element.jsonArray.mapIndexedNotNull { index, snapshot ->
                    val obj = snapshot.jsonObject
                    val recordedAt = obj["recorded_at"]?.jsonPrimitive?.content
                        ?.let { value -> runCatching { Instant.parse(value) }.getOrNull() }
                        ?: return@mapIndexedNotNull null
                    WarehouseSnapshotUi(index, recordedAt, readIntMap(obj["values"]?.jsonObject))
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

internal fun removeWarehousePoint(root: JsonObject, point: WarehouseSnapshotUi, name: String): JsonObject {
    // 图表经过排序和时间筛选，按原始位置定位，再核对时间和数值。
    val history = root.getValue("resource_history").jsonArray.toMutableList()
    val snapshot = history[point.sourceIndex].jsonObject
    check(Instant.parse(snapshot.getValue("recorded_at").jsonPrimitive.content) == point.recordedAt)
    val values = snapshot.getValue("values").jsonObject
    check(values.getValue(name).jsonPrimitive.content.toInt() == point.values.getValue(name))
    val remaining = values - name
    if (remaining.isEmpty()) {
        history.removeAt(point.sourceIndex)
    } else {
        history[point.sourceIndex] = JsonObject(snapshot + ("values" to JsonObject(remaining)))
    }
    return JsonObject(root + ("resource_history" to JsonArray(history)))
}
