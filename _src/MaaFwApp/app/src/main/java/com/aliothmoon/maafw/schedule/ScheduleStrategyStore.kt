package com.aliothmoon.maafw.schedule
import com.aliothmoon.maafw.MaaDispatchers

import android.content.Context
import androidx.datastore.core.DataStore
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.core.handlers.ReplaceFileCorruptionHandler
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.emptyPreferences
import androidx.datastore.preferences.core.stringPreferencesKey
import androidx.datastore.preferences.preferencesDataStore
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.retryWhen
import kotlinx.coroutines.launch
import kotlinx.serialization.json.Json
import timber.log.Timber
import java.io.IOException

/**
 * 定时规则的唯一读写入口，独立的 Preferences DataStore
 *
 * 不进 `UserConfiguration`：后者 schema 不符即整体重置，闹钟规则跟着被清会让用户莫名其妙地
 * 少了一堆定时；也不进 `AppSettings`：那是单值偏好，这里是有增删的列表
 *
 * [isLoaded] 给 receiver 用：BroadcastReceiver 拿不到挂起点，只能先等首值落地再读
 */
class ScheduleStrategyStore(private val context: Context) {

    private val scope = CoroutineScope(SupervisorJob() + MaaDispatchers.IO)
    private val json = Json { ignoreUnknownKeys = true }

    private val _isLoaded = MutableStateFlow(false)
    val isLoaded: StateFlow<Boolean> = _isLoaded.asStateFlow()

    private val _strategies = MutableStateFlow<List<ScheduleStrategy>>(emptyList())
    val strategies: StateFlow<List<ScheduleStrategy>> = _strategies.asStateFlow()

    init {
        // 先写规则再置位：分给 map 与 stateIn 两处做，等到 isLoaded 的人仍可能读到 emptyList()，整批重排会把规则当孤儿撤掉
        scope.launch {
            context.store.data
                .map { prefs -> decode(prefs[STRATEGIES_KEY]) }
                // 读盘 IOException 没人接会把进程带崩；隔一会儿重读，
                // 期间 isLoaded 保持 false，闹钟那边按「读不出」走重试与慢速接链
                .retryWhen { cause, _ ->
                    if (cause !is IOException) return@retryWhen false
                    Timber.w(cause, "Failed to read schedule rules; retrying")
                    delay(READ_RETRY_DELAY_MS)
                    true
                }
                .collect {
                    _strategies.value = it
                    _isLoaded.value = true
                }
        }
    }

    suspend fun add(strategy: ScheduleStrategy) = mutate { it + strategy }

    /** 导入 MXU 配置时一次追加多条 */
    suspend fun addAll(strategies: List<ScheduleStrategy>) = mutate { it + strategies }

    /** 恢复 FwApp 备份时整批换掉；闹钟由调用方随后重排 */
    suspend fun replaceAll(strategies: List<ScheduleStrategy>) = mutate { strategies }

    suspend fun update(strategy: ScheduleStrategy) = mutate { current ->
        current.map { if (it.id == strategy.id) strategy else it }
    }

    suspend fun remove(strategyId: String) = mutate { current ->
        current.filterNot { it.id == strategyId }
    }

    /** @return 写进去的那条；[strategies] 异步回流，刚写完拿 [findById] 读到的还是旧值 */
    suspend fun setEnabled(strategyId: String, enabled: Boolean): ScheduleStrategy? {
        var written: ScheduleStrategy? = null
        mutate { current ->
            current.map { if (it.id == strategyId) it.copy(enabled = enabled).also { s -> written = s } else it }
        }
        return written
    }

    suspend fun recordTrigger(
        strategyId: String,
        result: TriggerResult,
        message: String? = null,
        triggeredAt: Long = System.currentTimeMillis(),
    ) = mutate { current ->
        current.map {
            if (it.id != strategyId) it
            else it.copy(lastTriggeredAt = triggeredAt, lastResult = result, lastResultMessage = message)
        }
    }

    fun findById(strategyId: String): ScheduleStrategy? = strategies.value.find { it.id == strategyId }

    private suspend fun mutate(transform: (List<ScheduleStrategy>) -> List<ScheduleStrategy>) {
        context.store.edit { prefs ->
            val next = transform(decode(prefs[STRATEGIES_KEY]))
            prefs[STRATEGIES_KEY] = json.encodeToString(next)
        }
    }

    /** 解析失败按空列表算：宁可用户重建规则，也不让开机广播因一条脏数据整批不注册 */
    private fun decode(raw: String?): List<ScheduleStrategy> {
        if (raw.isNullOrEmpty()) return emptyList()
        return runCatching { json.decodeFromString<List<ScheduleStrategy>>(raw) }
            .getOrElse {
                Timber.w(it, "Failed to parse schedule rules; treating as empty")
                emptyList()
            }
    }

    private companion object {
        // 文件坏了不兜就抛 CorruptionException，读盘协程没人接，进程每次启动、每次闹钟都崩；
        // 与 [decode] 同一取舍：清空重建，好过整个 app 起不来
        val Context.store: DataStore<Preferences> by preferencesDataStore(
            name = "schedule_strategies",
            corruptionHandler = ReplaceFileCorruptionHandler {
                Timber.e(it, "Schedule rules file corrupted; resetting to empty")
                emptyPreferences()
            },
        )
        val STRATEGIES_KEY = stringPreferencesKey("strategies")
        const val READ_RETRY_DELAY_MS = 30_000L
    }
}
