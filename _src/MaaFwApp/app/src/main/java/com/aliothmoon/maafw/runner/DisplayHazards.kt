package com.aliothmoon.maafw.runner

import android.content.Context
import android.os.Build
import com.aliothmoon.maafw.MaaDispatchers
import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.constant.AndroidVersions
import com.aliothmoon.maafw.constant.VirtualDisplayStatus
import com.aliothmoon.maafw.domain.RunMode
import com.aliothmoon.maafw.i18n.uiTextFormatted
import com.aliothmoon.maafw.i18n.uiTextOf
import com.aliothmoon.maafw.privileged.PrivilegedServicePort
import com.aliothmoon.maafw.util.EyeProtectionDetector
import kotlinx.coroutines.withContext
import timber.log.Timber

/** 会让识别或操作出错的设备设置（对齐 MaaMeow 的启动前检查） */
data class DisplayHazards(
    /** 荣耀「智能分辨率」：降了应用的渲染分辨率，后台虚拟屏上识别会出错 */
    val smartResolution: Boolean = false,
    /** 护眼 / 夜光模式命中的设置项；null = 没开。偏色会影响图像识别 */
    val eyeProtectionSource: String? = null,
    /**
     * 小米没开「USB 调试（安全设置）」：shell 身份的触控注入被系统拦下，
     * 注入照样报成功，表现为「任务点了没反应」
     */
    val adbInputRestricted: Boolean = false,
)

/** 现读，不缓存：两项用户随时会在系统设置里改 */
fun interface DisplayHazardProbe {
    suspend fun read(): DisplayHazards
}

/**
 * 护眼与 adbinput 在 app 里读，智能分辨率问特权进程：前两者 app 读得到；
 * 后者对齐 MaaMeow 走 shell 身份读
 *
 * 只用已有连接，不发起绑定：检查必须零副作用（见 [RunPrecheck]）。没连上就当没开——
 * 手动开跑时特权进程基本都连着，真没连上 Runner 自己会报
 */
class SystemDisplayHazardProbe(
    private val context: Context,
    private val servicePort: PrivilegedServicePort,
) : DisplayHazardProbe {

    override suspend fun read(): DisplayHazards = withContext(MaaDispatchers.IO) {
        val service = servicePort.serviceOrNull()
        val smartResolution = try {
            service?.isSmartResolutionEnabled() == true
        } catch (e: Exception) {
            Timber.w(e, "isSmartResolutionEnabled failed")
            false
        }
        DisplayHazards(
            smartResolution,
            EyeProtectionDetector.detect(context),
            XiaomiAdbInput.isRestricted(),
        )
    }
}

/**
 * 开跑前问一句：先 adbinput（点了没反应最难查）、再智能分辨率（只坑后台模式）、再护眼
 *
 * 都是提醒：定时与悬浮窗没人能点头，照常开跑，由 [DisplayHazardNoticeHook] 记进运行日志
 */
class DisplayHazardPrecheck(private val probe: DisplayHazardProbe) : RunPrecheck {

    override val id: String = ID

    override suspend fun evaluate(ctx: RunContext): Verdict {
        val askAdbInput = ADB_INPUT !in ctx.acknowledged
        val askSmartResolution = ctx.runMode == RunMode.BACKGROUND && SMART_RESOLUTION !in ctx.acknowledged
        val askEyeProtection = EYE_PROTECTION !in ctx.acknowledged
        if (!askAdbInput && !askSmartResolution && !askEyeProtection) return Verdict.Pass

        val hazards = probe.read()
        return when {
            askAdbInput && hazards.adbInputRestricted -> Verdict.NeedsConfirmation(
                ADB_INPUT,
                uiTextOf(R.string.precheck_adb_input_restricted),
                advisory = true,
            )

            askSmartResolution && hazards.smartResolution -> Verdict.NeedsConfirmation(
                SMART_RESOLUTION,
                uiTextOf(R.string.precheck_smart_resolution_enabled),
                advisory = true,
            )

            askEyeProtection && hazards.eyeProtectionSource != null -> Verdict.NeedsConfirmation(
                EYE_PROTECTION,
                uiTextOf(R.string.precheck_eye_protection_enabled),
                advisory = true,
            )

            else -> Verdict.Pass
        }
    }

    companion object {
        const val ID = "display-hazard"
        val ADB_INPUT = ConfirmToken("adb-input")
        val SMART_RESOLUTION = ConfirmToken("smart-resolution")
        val EYE_PROTECTION = ConfirmToken("eye-protection")
    }
}

/**
 * 开跑后把仍开着的显示设置与建屏结果记进本轮运行日志
 *
 * 用户点过「仍然启动」也照记：识别出错时翻日志能直接看到原因。
 * 虚拟屏状态（兼容档 / 落入主屏组 0）建屏后才成立，独立于投递前的 [DisplayHazardProbe] 单独探测。
 * 挂 [Anchor.AfterAccepted]：投递之前本轮的日志还没开、虚拟屏也尚未建好
 */
class DisplayHazardNoticeHook(
    private val probe: DisplayHazardProbe,
    private val journal: RunJournal,
    private val virtualDisplayStatus: suspend () -> VirtualDisplayStatus? = { null },
    private val sdkInt: () -> Int = { Build.VERSION.SDK_INT },
) : RunEnvHook {

    override val id: String = "display-hazard-notice"
    override val anchor: Anchor = Anchor.AfterAccepted
    override val order: Int = HookOrder.DISPLAY_HAZARD_NOTICE

    /** 报个信而已 */
    override val gating: Boolean = false

    override suspend fun engage(ctx: RunContext): EngageResult {
        val hazards = probe.read()
        val smartResolution = hazards.smartResolution && ctx.runMode == RunMode.BACKGROUND
        val vdStatus = if (ctx.runMode == RunMode.BACKGROUND) virtualDisplayStatus() else null
        val usingVdm = vdStatus?.usingVdm == true && vdStatus.displayId >= 0
        val compatDisplay = !usingVdm && (vdStatus?.flagTier ?: -1) > 0
        // VDM 各档都有独立显示组，降档只丢焦点或锁屏常解锁，不能照 Legacy 兼容档说「熄屏会暂停」
        val vdmWithoutFocus = usingVdm && !vdStatus.hasOwnFocus
        val vdmLocksWithKeyguard = usingVdm && vdStatus.flagTier >= VDM_FIRST_KEYGUARD_BOUND_TIER
        val group0Display = !compatDisplay && !usingVdm &&
            sdkInt() >= AndroidVersions.API_33_ANDROID_13 &&
            vdStatus != null &&
            vdStatus.displayId >= 0 &&
            vdStatus.displayGroupId == 0
        val displayNotice = compatDisplay || group0Display || vdmWithoutFocus || vdmLocksWithKeyguard
        if (!hazards.adbInputRestricted && !smartResolution && hazards.eyeProtectionSource == null && !displayNotice) {
            return EngageResult.Skipped()
        }

        if (compatDisplay) {
            journal.warn(ctx.executionId, uiTextOf(R.string.run_log_virtual_display_compat))
        } else if (group0Display) {
            journal.warn(ctx.executionId, uiTextOf(R.string.run_log_virtual_display_group0))
        }
        if (vdmWithoutFocus) journal.warn(ctx.executionId, uiTextOf(R.string.run_log_vdm_without_focus))
        if (vdmLocksWithKeyguard) journal.warn(ctx.executionId, uiTextOf(R.string.run_log_vdm_keyguard_bound))
        if (hazards.adbInputRestricted) {
            journal.warn(ctx.executionId, uiTextOf(R.string.run_log_adb_input_restricted))
        }
        if (smartResolution) {
            journal.warn(ctx.executionId, uiTextOf(R.string.run_log_smart_resolution_enabled))
        }
        hazards.eyeProtectionSource?.let { source ->
            journal.warn(
                ctx.executionId,
                uiTextOf(R.string.run_log_eye_protection_enabled, uiTextFormatted(source)),
            )
        }
        // 记了就算挂上，触发日志里能看出这轮报过
        return EngageResult.Engaged(Release { })
    }

    private companion object {
        /** VdmDisplayController.tiers 从这一档起不再锁屏常解锁 */
        const val VDM_FIRST_KEYGUARD_BOUND_TIER = 2
    }
}
