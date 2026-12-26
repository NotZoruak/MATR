package com.aliothmoon.maafw.constant

import kotlinx.serialization.Serializable
import kotlinx.serialization.json.Json

/**
 * 后台虚拟屏状态快照；走 JSON 过 binder 而非 Parcelable，
 * 避免 App 升级后旧特权进程仍存活时解包错位
 */
@Serializable
data class VirtualDisplayStatus(
    val displayId: Int = DefaultDisplayConfig.DISPLAY_NONE,
    val usingVdm: Boolean = false,
    val flagTier: Int = -1,
    val displayGroupId: Int = -1,
    val hasOwnFocus: Boolean = false,
) {
    fun toWireJson(): String = wireJson.encodeToString(serializer(), this)

    companion object {
        private val wireJson = Json {
            ignoreUnknownKeys = true
            encodeDefaults = true
        }

        fun fromWireJson(raw: String?): VirtualDisplayStatus? {
            if (raw.isNullOrBlank()) return null
            return runCatching { wireJson.decodeFromString(serializer(), raw) }.getOrNull()
        }
    }
}
