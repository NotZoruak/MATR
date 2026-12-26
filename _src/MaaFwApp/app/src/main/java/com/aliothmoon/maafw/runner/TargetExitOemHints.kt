package com.aliothmoon.maafw.runner

import android.os.Build
import androidx.annotation.StringRes
import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.log.TargetExitCause
import com.aliothmoon.maafw.schedule.OemPowerHints
import com.aliothmoon.maafw.util.RomDetector

/** 目标应用进程退出后，按 ROM 与退出分类决定保活指引及提醒通知文案 */
internal object TargetExitOemHints {

    @StringRes
    fun hintResOrGeneric(
        romName: String = RomDetector.current.name,
        manufacturer: String = Build.MANUFACTURER.orEmpty(),
    ): Int = hintResFor(romName, manufacturer) ?: R.string.target_exit_oem_hint_generic

    @StringRes
    fun hintResFor(romName: String, manufacturer: String): Int? =
        OemPowerHints.hintFor(manufacturer = manufacturer, romName = romName)?.targetExitStringRes

    fun shouldShowKeepAliveHint(cause: TargetExitCause?): Boolean = when (cause?.kind) {
        null, TargetExitCause.Kind.BACKGROUND_KILL -> true
        TargetExitCause.Kind.FORCE_STOPPED -> !isManualSwipeClear(cause.tag)
        else -> false
    }

    @StringRes
    fun notificationResFor(cause: TargetExitCause?): Int = when (cause?.kind) {
        TargetExitCause.Kind.BACKGROUND_KILL -> R.string.notification_target_gone_background_kill
        TargetExitCause.Kind.FORCE_STOPPED -> if (isManualSwipeClear(cause.tag)) {
            R.string.notification_target_gone_aborted
        } else {
            R.string.notification_target_gone_background_kill
        }
        TargetExitCause.Kind.LOW_MEMORY -> R.string.notification_target_gone_low_memory
        TargetExitCause.Kind.CRASH -> R.string.notification_target_gone_crash
        else -> R.string.notification_target_gone_aborted
    }

    private fun isManualSwipeClear(tag: String): Boolean =
        tag.contains("single-cleaner", ignoreCase = true)
}
