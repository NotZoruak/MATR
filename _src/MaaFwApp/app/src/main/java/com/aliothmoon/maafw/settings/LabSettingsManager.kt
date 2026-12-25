package com.aliothmoon.maafw.settings

import android.content.Context
import androidx.datastore.core.DataStore
import androidx.datastore.core.handlers.ReplaceFileCorruptionHandler
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.emptyPreferences
import androidx.datastore.preferences.core.stringSetPreferencesKey
import androidx.datastore.preferences.preferencesDataStore
import com.aliothmoon.maafw.MaaDispatchers
import com.aliothmoon.maafw.domain.LabFeature
import com.aliothmoon.maafw.domain.LabFeatures
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch

/**
 * 实验室特性独立 Preferences DataStore（进程内第五份 store），不进 ConfigBackup 与系统云备份/换机
 *
 * 构造不阻塞读盘，启动阶段读 `.value` 前须先 [awaitLoaded]
 * 状态只由读盘那一路更新，写完立即读 `.value` 可能还是旧值；别在写入处补一次，会被晚到的旧值盖掉
 */
class LabSettingsManager(
    private val dataStore: DataStore<Preferences>,
    val allFeatures: List<LabFeature> = LabFeatures.all,
) {
    private val scope = CoroutineScope(SupervisorJob() + MaaDispatchers.IO)

    val applicableFeatures: List<LabFeature> = allFeatures.filter { it.isApplicable() }

    private val applicableIds: Set<String> = applicableFeatures.mapTo(LinkedHashSet()) { it.id }
    private val remoteApplicableIds: Set<String> = applicableFeatures
        .filter { it.syncToRemote }
        .mapTo(LinkedHashSet()) { it.id }

    private val _enabledIds = MutableStateFlow<Set<String>>(emptySet())
    val enabledIds: StateFlow<Set<String>> = _enabledIds.asStateFlow()

    private val _remoteEnabledIds = MutableStateFlow<Set<String>>(emptySet())
    val remoteEnabledIds: StateFlow<Set<String>> = _remoteEnabledIds.asStateFlow()

    private val loaded = CompletableDeferred<Unit>()

    suspend fun awaitLoaded() = loaded.await()

    fun isEnabled(feature: LabFeature): Boolean = feature.id in _enabledIds.value

    fun isEnabled(featureId: String): Boolean = featureId in _enabledIds.value

    suspend fun setEnabled(feature: LabFeature, enabled: Boolean) {
        if (enabled && feature.id !in applicableIds) return
        dataStore.edit { prefs ->
            val current = prefs[ENABLED_IDS_KEY].orEmpty()
            prefs[ENABLED_IDS_KEY] = if (enabled) current + feature.id else current - feature.id
        }
    }

    suspend fun resetAll() {
        dataStore.edit { it.remove(ENABLED_IDS_KEY) }
    }

    /** 仅含当前设备适用的实验项 */
    fun states(): Map<LabFeature, Boolean> = buildMap {
        val active = _enabledIds.value
        for (feature in applicableFeatures) {
            put(feature, feature.id in active)
        }
    }

    /** 供本地导出的 device_info.txt 记录已启用实验项，不进 Sentry */
    fun formatForDiagnostics(): String {
        val active = _enabledIds.value
        return if (active.isEmpty()) "none" else active.sorted().joinToString(", ")
    }

    private fun publish(persisted: Set<String>) {
        val active = persisted.filterTo(LinkedHashSet()) { it in applicableIds }
        _enabledIds.value = active
        _remoteEnabledIds.value = active.filterTo(LinkedHashSet()) { it in remoteApplicableIds }
    }

    init {
        scope.launch {
            dataStore.data.collect { prefs ->
                publish(prefs[ENABLED_IDS_KEY].orEmpty())
                loaded.complete(Unit)
            }
        }.invokeOnCompletion { cause ->
            if (cause != null) loaded.completeExceptionally(cause)
        }
    }

    companion object {
        const val STORE_NAME = "lab_settings"

        private val Context.labDataStore: DataStore<Preferences> by preferencesDataStore(
            name = STORE_NAME,
            corruptionHandler = ReplaceFileCorruptionHandler { emptyPreferences() },
        )

        internal val ENABLED_IDS_KEY = stringSetPreferencesKey("enabled_ids")

        fun create(context: Context): LabSettingsManager = LabSettingsManager(context.labDataStore)
    }
}
