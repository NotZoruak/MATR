package com.aliothmoon.maafw.config

import androidx.datastore.core.CorruptionException
import androidx.datastore.core.DataStore
import androidx.datastore.core.Serializer
import com.aliothmoon.maafw.domain.UserConfiguration
import com.aliothmoon.maafw.runner.RunDurationLimit
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.withContext
import kotlinx.serialization.SerializationException
import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json
import java.io.InputStream
import java.io.OutputStream

/** DataStore 为唯一事实来源 */
interface UserConfigurationStore {
    val data: Flow<UserConfiguration>
    suspend fun update(transform: (UserConfiguration) -> UserConfiguration): UserConfiguration
}

class DataStoreUserConfigurationStore(
    private val dataStore: DataStore<UserConfiguration>,
) : UserConfigurationStore {

    override val data: Flow<UserConfiguration> = dataStore.data

    override suspend fun update(transform: (UserConfiguration) -> UserConfiguration): UserConfiguration =
        dataStore.updateData(transform)
}

/** schemaVersion 信封仅序列化层使用，不进领域名 */
@Serializable
private data class PersistedUserConfiguration(
    val schemaVersion: Int,
    val config: UserConfiguration,
)

/**
 * 见 docs/persistence-diagnostics.md §9
 * 不支持的 schemaVersion 不猜迁移，重置未初始化
 * 信封损坏抛 CorruptionException，由 ReplaceFileCorruptionHandler 兜底
 */
object UserConfigurationSerializer : Serializer<UserConfiguration> {

    const val SCHEMA_VERSION = 1

    private val json = Json {
        ignoreUnknownKeys = true
        encodeDefaults = true
    }

    override val defaultValue: UserConfiguration = UserConfiguration()

    override suspend fun readFrom(input: InputStream): UserConfiguration {
        val text = input.readBytes().decodeToString()
        if (text.isBlank()) return defaultValue
        val envelope = try {
            json.decodeFromString<PersistedUserConfiguration>(text)
        } catch (e: SerializationException) {
            throw CorruptionException("UserConfiguration deserialization failed", e)
        } catch (e: IllegalArgumentException) {
            throw CorruptionException("UserConfiguration structure invalid", e)
        }
        if (envelope.schemaVersion != SCHEMA_VERSION) return defaultValue
        return envelope.config
            .withSecretsOpened(OptionSecretCipher::open)
            .withNormalizedDurationLimits()
    }

    private fun UserConfiguration.withNormalizedDurationLimits(): UserConfiguration = copy(
        configurations = configurations.map { config ->
            val clamped = RunDurationLimit.normalizeOrNull(config.runDurationLimitMinutes)
            if (clamped == config.runDurationLimitMinutes) config else config.copy(runDurationLimitMinutes = clamped)
        },
    )

    /**
     * password 字段只在这一层加解密：内存里的领域值恒为明文，磁盘上恒为密文。
     * 新增的 secretFields / sealed 都有缺省值，旧文件照常读，所以 [SCHEMA_VERSION] 不动
     */
    override suspend fun writeTo(t: UserConfiguration, output: OutputStream) {
        val text = json.encodeToString(PersistedUserConfiguration(SCHEMA_VERSION, t.withSecretsSealed(OptionSecretCipher::seal)))
        withContext(Dispatchers.IO) {
            output.write(text.encodeToByteArray())
        }
    }
}
