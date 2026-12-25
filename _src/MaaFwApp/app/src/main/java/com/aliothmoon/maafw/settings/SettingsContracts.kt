package com.aliothmoon.maafw.settings

import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.domain.RemoteBackend
import com.aliothmoon.maafw.domain.VirtualDisplayBackend
import com.aliothmoon.maafw.i18n.UiText
import com.aliothmoon.maafw.i18n.uiTextOf
import com.aliothmoon.maafw.privileged.RemoteAccessState
import com.aliothmoon.maafw.runner.RunDurationLimit
import com.aliothmoon.maafw.theme.UiScale
import com.aliothmoon.maafw.update.AutoDownloadPolicy
import com.aliothmoon.maafw.update.UpdateChannel
import com.aliothmoon.maafw.update.CdkVerification
import com.aliothmoon.maafw.update.UpdateCheckResult
import com.aliothmoon.maafw.update.UpdateSource

/**
 * 设置页聚合态
 *
 * 目前只承载后端选择；Shizuku 子设置（skip/shortcut/launchPackage）与运行模式那簇
 * 后续迁进来时再扩字段。后端的写走 PermissionGateway.setBackend（带 unbind 副作用），
 * 不直接落 AppSettings——跳过 unbind 会连着错特权进程
 */
data class SettingsUiState(
    val remoteAccess: RemoteAccessState = RemoteAccessState(),
    val update: UpdatePanelState = UpdatePanelState(),
    val virtualDisplayBackend: VirtualDisplayBackend = VirtualDisplayBackend.LEGACY,
    val pipOnHome: Boolean = true,
    val runDurationLimitEnabled: Boolean = false,
    val runDurationLimitMinutes: Int = RunDurationLimit.DEFAULT_MINUTES,
    /** 页面缩放的存储值；[com.aliothmoon.maafw.theme.UiScale.AUTO] 为自动 */
    val uiScale: Int = UiScale.AUTO,
    val labEnabledCount: Int = 0,
)

data class UpdatePanelState(
    val channel: UpdateChannel = UpdateChannel.STABLE,
    val updateSource: UpdateSource = UpdateSource.MIRRORCHYAN,
    val mirrorchyanCdk: String = "",
    val autoCheckUpdate: Boolean = true,
    val autoDownloadPolicy: AutoDownloadPolicy = AutoDownloadPolicy.OFF,
    val checking: Boolean = false,
    val checkResult: UpdateCheckResult? = null,
    /**
     * 非空即弹「发现新版本」dialog（AppRoot 渲染，任意 tab 可见）；
     * 启动自检与手动检查发现新版本都写入，开始下载或用户忽略时清空
     */
    val updatePrompt: UpdateCheckResult.UpdateAvailable? = null,
    /**
     * 非空即弹错误 dialog，与 [updatePrompt] 互斥——错误和发现新版本走同一种呈现，不做内联红字；
     * 标题随阶段区分：检查失败「检查更新失败」，点了下载之后的失败「更新失败」。
     * 启动自检的错误同样写入；CDK 填写触发的静默检查不写
     */
    val errorPrompt: UpdateErrorPrompt? = null,
    val downloading: Boolean = false,
    val downloadedBytes: Long = -1L,
    val totalBytes: Long = -1L,
    /** 每秒字节数；刚开始还算不出时为负 */
    val bytesPerSecond: Long = -1L,
    val errorMessage: UiText? = null,
    /** CDK 校验结果；到期时间只在内存里，进设置页与改 CDK 时各查一次 */
    val cdkStatus: CdkStatus = CdkStatus.None,
) {
    val availableUpdate: UpdateCheckResult.UpdateAvailable?
        get() = checkResult as? UpdateCheckResult.UpdateAvailable
}

sealed interface CdkStatus {
    /** 没填，或刚改过还没开始查 */
    data object None : CdkStatus
    data object Checking : CdkStatus
    data class Done(val result: CdkVerification) : CdkStatus
}

/** 还剩几天到期（不足一天算一天）；已过期为 0，没有到期时间为 null */
fun cdkDaysLeft(expiresAtSec: Long?, nowMs: Long): Int? {
    expiresAtSec ?: return null
    val left = expiresAtSec * 1_000 - nowMs
    return if (left <= 0) 0 else ((left + DAY_MS - 1) / DAY_MS).toInt()
}

/** 到期前这么多天内状态行转警示色，对齐 MaaMeow */
const val CDK_EXPIRY_WARNING_DAYS = 7

private const val DAY_MS = 86_400_000L

/** 一次性 Effect，不进 UiState */
sealed interface SettingsEffect {
    /** 轻提示；结果不值得在卡片里占一行（如「已是最新版本」） */
    data class ShowMessage(val message: UiText) : SettingsEffect
}

sealed interface SettingsIntent {
    /** 切换 Shizuku / Root 后端；落到 AppSettings.startupBackend 并断开当前特权进程 */
    data class SetBackend(val backend: RemoteBackend) : SettingsIntent

    data class SetUpdateChannel(val channel: UpdateChannel) : SettingsIntent
    /** 切换更新源；检查与下载都只走它 */
    data class SetUpdateSource(val source: UpdateSource) : SettingsIntent
    /** 只在 Mirror酱 源时有意义；空值在下载前置拦截（CDK_REQUIRED） */
    data class SetMirrorchyanCdk(val cdk: String) : SettingsIntent

    /** 进设置页时验一次已填的 CDK */
    data object VerifyCdk : SettingsIntent
    data class SetAutoCheckUpdate(val enabled: Boolean) : SettingsIntent
    data class SetAutoDownloadPolicy(val policy: AutoDownloadPolicy) : SettingsIntent
    data class SetPipOnHome(val enabled: Boolean) : SettingsIntent
    data class SetVirtualDisplayBackend(val backend: VirtualDisplayBackend) : SettingsIntent
    data class SetRunDurationLimitEnabled(val enabled: Boolean) : SettingsIntent
    data class SetRunDurationLimitMinutes(val minutes: Int) : SettingsIntent
    data class SetUiScale(val scale: Int) : SettingsIntent
    data object CheckUpdate : SettingsIntent
    data object DownloadUpdate : SettingsIntent
    data object CancelDownload : SettingsIntent
    data object DismissUpdatePrompt : SettingsIntent
    data object DismissUpdateError : SettingsIntent
}

/**
 * 更新链路错误弹窗的载荷；两个工厂定标题，写入方不用各自从 strings 拼一遍
 */
data class UpdateErrorPrompt(
    val title: UiText,
    val message: UiText,
) {
    companion object {
        /** 检查阶段失败（含 CDK 业务错误） */
        fun check(message: UiText) =
            UpdateErrorPrompt(uiTextOf(R.string.dialog_update_error_title), message)

        /** 点了「下载更新」之后的失败：CDK 前置拦截与地址解析 */
        fun download(message: UiText) =
            UpdateErrorPrompt(uiTextOf(R.string.dialog_update_failed_title), message)
    }
}
