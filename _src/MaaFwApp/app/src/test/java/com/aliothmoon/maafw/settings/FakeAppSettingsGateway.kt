package com.aliothmoon.maafw.settings

import com.aliothmoon.maafw.domain.OverlayControlMode
import com.aliothmoon.maafw.domain.RunMode
import com.aliothmoon.maafw.domain.ShutdownOnTaskEnd
import com.aliothmoon.maafw.domain.UnlockCredential
import com.aliothmoon.maafw.domain.VirtualDisplayBackend
import com.aliothmoon.maafw.runner.ResolutionPreset
import com.aliothmoon.maafw.runner.ResolutionPresets
import com.aliothmoon.maafw.runner.RunDurationLimit
import com.aliothmoon.maafw.theme.ThemeStyle
import com.aliothmoon.maafw.theme.UiScale
import com.aliothmoon.maafw.update.AutoDownloadPolicy
import com.aliothmoon.maafw.update.UpdateChannel
import com.aliothmoon.maafw.update.UpdateSource
import kotlinx.coroutines.flow.MutableStateFlow

class FakeAppSettingsGateway : AppSettingsGateway {

    override val loaded = MutableStateFlow(true)

    // 生产默认是 true；fake 默认关掉，让既有手动流程测试不被 VM init 的启动自检抢跑，
    // 启动自检的用例显式置 true
    override val autoCheckUpdate = MutableStateFlow(false)

    override suspend fun setAutoCheckUpdate(enabled: Boolean) {
        autoCheckUpdate.value = enabled
    }

    override val autoDownloadPolicy = MutableStateFlow(AutoDownloadPolicy.OFF)

    override suspend fun setAutoDownloadPolicy(policy: AutoDownloadPolicy) {
        autoDownloadPolicy.value = policy
    }

    override val runMode = MutableStateFlow(RunMode.BACKGROUND)

    override suspend fun setRunMode(mode: RunMode) {
        runMode.value = mode
    }

    override val overlayControlMode = MutableStateFlow(OverlayControlMode.FLOAT_BALL)

    override suspend fun setOverlayControlMode(mode: OverlayControlMode) {
        overlayControlMode.value = mode
    }

    override val screenSaverEnabled = MutableStateFlow(false)

    override suspend fun setScreenSaverEnabled(enabled: Boolean) {
        screenSaverEnabled.value = enabled
    }

    override val closeAppAfterTask = MutableStateFlow(false)

    override suspend fun setCloseAppAfterTask(enabled: Boolean) {
        closeAppAfterTask.value = enabled
    }

    override val shutdownOnTaskEnd = MutableStateFlow(ShutdownOnTaskEnd.OFF)

    override suspend fun setShutdownOnTaskEnd(mode: ShutdownOnTaskEnd) {
        shutdownOnTaskEnd.value = mode
    }

    override val touchPreviewEnabled = MutableStateFlow(true)

    override suspend fun setTouchPreviewEnabled(enabled: Boolean) {
        touchPreviewEnabled.value = enabled
    }

    override val resolutionPreset = MutableStateFlow(ResolutionPresets.builtIn.first())

    override suspend fun setResolutionPreset(preset: ResolutionPreset) {
        resolutionPreset.value = preset
    }

    override val virtualDisplayBackend = MutableStateFlow(VirtualDisplayBackend.LEGACY)

    override suspend fun setVirtualDisplayBackend(backend: VirtualDisplayBackend) {
        virtualDisplayBackend.value = backend
    }

    override val debugMode = MutableStateFlow(false)

    override suspend fun setDebugMode(enabled: Boolean) {
        debugMode.value = enabled
    }

    override val saveOnError = MutableStateFlow(true)

    override suspend fun setSaveOnError(enabled: Boolean) {
        saveOnError.value = enabled
    }

    override val themeStyle = MutableStateFlow(ThemeStyle.DEFAULT)

    override suspend fun setThemeStyle(style: ThemeStyle) {
        themeStyle.value = style
    }

    override val uiScale = MutableStateFlow(UiScale.AUTO)

    override suspend fun setUiScale(scale: Int) {
        uiScale.value = scale
    }

    override val wakeUnlockType = MutableStateFlow(UnlockCredential.TYPE_SWIPE)

    override suspend fun setWakeUnlockType(type: String) {
        wakeUnlockType.value = type
    }

    override val wakeCredential = MutableStateFlow("")

    override suspend fun setWakeCredential(credential: String) {
        wakeCredential.value = credential.filter(Char::isDigit)
    }

    override val runDurationLimitEnabled = MutableStateFlow(false)

    override suspend fun setRunDurationLimitEnabled(enabled: Boolean) {
        runDurationLimitEnabled.value = enabled
    }

    override val runDurationLimitMinutes = MutableStateFlow(RunDurationLimit.DEFAULT_MINUTES)

    override suspend fun setRunDurationLimitMinutes(minutes: Int) {
        runDurationLimitMinutes.value = RunDurationLimit.normalize(minutes)
    }

    override val telemetryEnabled = MutableStateFlow(true)

    override suspend fun setTelemetryEnabled(enabled: Boolean) {
        telemetryEnabled.value = enabled
    }

    override val updateChannel = MutableStateFlow(UpdateChannel.STABLE)

    override suspend fun setUpdateChannel(channel: UpdateChannel) {
        updateChannel.value = channel
    }

    override val mirrorchyanCdk = MutableStateFlow("")

    override suspend fun setMirrorchyanCdk(cdk: String) {
        mirrorchyanCdk.value = cdk.trim()
    }

    override val scheduleAppBlacklist = MutableStateFlow<Set<String>>(emptySet())

    override suspend fun setScheduleAppBlacklisted(packageName: String, blacklisted: Boolean) {
        scheduleAppBlacklist.value =
            if (blacklisted) scheduleAppBlacklist.value + packageName else scheduleAppBlacklist.value - packageName
    }

    override val updateSource = MutableStateFlow(UpdateSource.MIRRORCHYAN)

    override suspend fun setUpdateSource(source: UpdateSource) {
        updateSource.value = source
    }

    override val pipOnHome = MutableStateFlow(true)

    override suspend fun setPipOnHome(enabled: Boolean) {
        pipOnHome.value = enabled
    }
}
