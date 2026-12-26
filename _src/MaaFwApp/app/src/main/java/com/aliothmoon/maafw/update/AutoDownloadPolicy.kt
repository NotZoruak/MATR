package com.aliothmoon.maafw.update

import android.content.Context
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import androidx.annotation.StringRes
import com.aliothmoon.maafw.R
import timber.log.Timber
import java.util.Locale

/** 启动检测到更新后的自动下载策略 */
enum class AutoDownloadPolicy(@param:StringRes val labelRes: Int) {
    OFF(R.string.settings_auto_download_off),
    WIFI_ONLY(R.string.settings_auto_download_wifi_only),
    ALWAYS(R.string.settings_auto_download_always);

    fun allowsAutoDownload(isWifi: () -> Boolean): Boolean = when (this) {
        OFF -> false
        WIFI_ONLY -> isWifi()
        ALWAYS -> true
    }

    companion object {
        /** 兼容旧版布尔值（true/false）与枚举名 */
        fun fromStored(raw: String): AutoDownloadPolicy = when (raw.trim().uppercase(Locale.ROOT)) {
            "WIFI_ONLY" -> WIFI_ONLY
            "ALWAYS", "TRUE" -> ALWAYS
            "OFF", "FALSE", "" -> OFF
            else -> OFF
        }
    }
}

/** 只看默认网络的传输类型，取不到时保留更新确认弹窗。 */
fun isActiveNetworkWifi(context: Context): Boolean = runCatching {
    val cm = context.getSystemService(ConnectivityManager::class.java) ?: return false
    val network = cm.activeNetwork ?: return false
    cm.getNetworkCapabilities(network)?.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) == true
}.onFailure { Timber.w(it, "Failed to read active network transport") }.getOrDefault(false)
