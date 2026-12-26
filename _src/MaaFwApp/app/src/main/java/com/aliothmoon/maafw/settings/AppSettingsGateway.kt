package com.aliothmoon.maafw.settings

import com.aliothmoon.maafw.domain.OverlayControlMode
import com.aliothmoon.maafw.domain.RunMode
import com.aliothmoon.maafw.domain.ShutdownOnTaskEnd
import com.aliothmoon.maafw.domain.VirtualDisplayBackend
import com.aliothmoon.maafw.runner.ResolutionPreset
import com.aliothmoon.maafw.theme.ThemeStyle
import com.aliothmoon.maafw.update.AutoDownloadPolicy
import com.aliothmoon.maafw.update.UpdateChannel
import com.aliothmoon.maafw.update.UpdateSource
import kotlinx.coroutines.flow.StateFlow

/**
 * ViewModel 侧看得见的那部分 app 设置；实现是 [AppSettingsManager]
 * 与 [com.aliothmoon.maafw.privileged.PermissionGateway] 同一路子：让 VM 测试能塞 fake，
 * 而不必把 DataStore 一起拖进来
 */
interface AppSettingsGateway {
    /** 首次读盘是否已落到各 StateFlow；启动早期同步读 `.value` 必须先等它置位 */
    val loaded: StateFlow<Boolean>

    val runMode: StateFlow<RunMode>
    suspend fun setRunMode(mode: RunMode)

    val overlayControlMode: StateFlow<OverlayControlMode>
    suspend fun setOverlayControlMode(mode: OverlayControlMode)

    val screenSaverEnabled: StateFlow<Boolean>
    suspend fun setScreenSaverEnabled(enabled: Boolean)

    /** 全局的跑完关目标应用；规则级同名开关在 ScheduleStrategy 上，本项优先 */
    val closeAppAfterTask: StateFlow<Boolean>
    suspend fun setCloseAppAfterTask(enabled: Boolean)

    /** 实验室「任务结束后关机」的档位（仅后台快捷面板展示，不进配置备份） */
    val shutdownOnTaskEnd: StateFlow<ShutdownOnTaskEnd>
    suspend fun setShutdownOnTaskEnd(mode: ShutdownOnTaskEnd)

    val touchPreviewEnabled: StateFlow<Boolean>
    suspend fun setTouchPreviewEnabled(enabled: Boolean)

    val resolutionPreset: StateFlow<ResolutionPreset>
    suspend fun setResolutionPreset(preset: ResolutionPreset)

    val virtualDisplayBackend: StateFlow<VirtualDisplayBackend>
    suspend fun setVirtualDisplayBackend(backend: VirtualDisplayBackend)

    val debugMode: StateFlow<Boolean>
    suspend fun setDebugMode(enabled: Boolean)

    /** 节点出错时存现场图；每轮 setup 后现读传给特权进程 */
    val saveOnError: StateFlow<Boolean>
    suspend fun setSaveOnError(enabled: Boolean)

    val themeStyle: StateFlow<ThemeStyle>
    suspend fun setThemeStyle(style: ThemeStyle)

    /** 页面缩放的存储值：[com.aliothmoon.maafw.theme.UiScale.AUTO] 或 80–110 */
    val uiScale: StateFlow<Int>
    suspend fun setUiScale(scale: Int)

    // ── 定时任务解锁；逐条规则的那几项在 ScheduleStrategy 上，不在这 ──

    /** [com.aliothmoon.maafw.domain.UnlockCredential] 的 TYPE_* 之一，读出来的永远合法 */
    val wakeUnlockType: StateFlow<String>
    suspend fun setWakeUnlockType(type: String)

    /** 纯数字 PIN；非数字会被 setter 过滤掉 */
    val wakeCredential: StateFlow<String>
    suspend fun setWakeCredential(credential: String)

    val runDurationLimitEnabled: StateFlow<Boolean>
    suspend fun setRunDurationLimitEnabled(enabled: Boolean)

    val runDurationLimitMinutes: StateFlow<Int>
    suspend fun setRunDurationLimitMinutes(minutes: Int)

    /** PI 声明了 telemetry 时才起作用 */
    val telemetryEnabled: StateFlow<Boolean>
    suspend fun setTelemetryEnabled(enabled: Boolean)

    /** 启动时自动检查更新；只控启动自检 */
    val autoCheckUpdate: StateFlow<Boolean>
    suspend fun setAutoCheckUpdate(enabled: Boolean)

    /** 启动自检发现新版本后的自动下载策略（关闭 / 仅 Wi-Fi / 始终） */
    val autoDownloadPolicy: StateFlow<AutoDownloadPolicy>
    suspend fun setAutoDownloadPolicy(policy: AutoDownloadPolicy)

    val updateChannel: StateFlow<UpdateChannel>
    suspend fun setUpdateChannel(channel: UpdateChannel)

    /** 检查与下载共用的更新源；默认 Mirror酱 */
    val updateSource: StateFlow<UpdateSource>
    suspend fun setUpdateSource(source: UpdateSource)

    val pipOnHome: StateFlow<Boolean>
    suspend fun setPipOnHome(enabled: Boolean)

    /** 只在更新源为 Mirror酱 时有意义；匿名检查不携带它，下载解析时带上 */
    val mirrorchyanCdk: StateFlow<String>
    suspend fun setMirrorchyanCdk(cdk: String)

    /** 定时的应用黑名单（包名）；只对后台模式的定时触发生效 */
    val scheduleAppBlacklist: StateFlow<Set<String>>
    suspend fun setScheduleAppBlacklisted(packageName: String, blacklisted: Boolean)

}
