package com.aliothmoon.maafw.schedule

import android.os.Build
import androidx.annotation.StringRes
import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.util.RomDetector
import java.util.Locale

/**
 * AOSP 省电白名单之外，国产 ROM 各自的后台功耗与关联启动指引
 *
 * 合并本应用与目标应用的厂商 ROM 识别为单一 9 档枚举，优先按 [RomDetector] 系统属性匹配，
 * 再回落到 `Build.MANUFACTURER`
 */
enum class OemPowerHint(
    @param:StringRes val stringRes: Int,
    @param:StringRes val targetExitStringRes: Int,
) {
    MIUI(R.string.schedule_oem_hint_miui, R.string.target_exit_oem_hint_miui),
    HUAWEI(R.string.schedule_oem_hint_huawei, R.string.target_exit_oem_hint_huawei),
    HONOR(R.string.schedule_oem_hint_honor, R.string.target_exit_oem_hint_honor),
    OPPO(R.string.schedule_oem_hint_oppo, R.string.target_exit_oem_hint_oppo),
    VIVO(R.string.schedule_oem_hint_vivo, R.string.target_exit_oem_hint_vivo),
    SAMSUNG(R.string.schedule_oem_hint_samsung, R.string.target_exit_oem_hint_samsung),
    LENOVO(R.string.schedule_oem_hint_lenovo, R.string.target_exit_oem_hint_lenovo),
    ZTE(R.string.schedule_oem_hint_zte, R.string.target_exit_oem_hint_zte),
    MEIZU(R.string.schedule_oem_hint_meizu, R.string.target_exit_oem_hint_meizu),
}

object OemPowerHints {

    fun current(): OemPowerHint? =
        hintFor(manufacturer = Build.MANUFACTURER.orEmpty(), romName = RomDetector.current.name)

    @StringRes
    fun hintResOrGeneric(): Int = current()?.stringRes ?: R.string.schedule_oem_hint_generic

    /** null = 无需追加 */
    fun hintFor(manufacturer: String, romName: String = ""): OemPowerHint? {
        val rom = romName.trim().lowercase(Locale.ROOT)
        when {
            rom == "hyperos" || rom == "miui" -> return OemPowerHint.MIUI
            rom == "harmonyos" || rom == "emui" -> return OemPowerHint.HUAWEI
            rom == "magicos" -> return OemPowerHint.HONOR
            rom == "coloros" -> return OemPowerHint.OPPO
            rom.startsWith("originos") || rom.startsWith("funtouch") -> return OemPowerHint.VIVO
            rom == "oneui" -> return OemPowerHint.SAMSUNG
            rom == "zui" || rom == "zuxos" -> return OemPowerHint.LENOVO
            rom == "myos" || rom == "redmagicos" -> return OemPowerHint.ZTE
            rom == "flyme" -> return OemPowerHint.MEIZU
        }
        return when (manufacturer.trim().lowercase(Locale.ROOT)) {
            "xiaomi", "redmi", "poco", "blackshark" -> OemPowerHint.MIUI
            "huawei" -> OemPowerHint.HUAWEI
            "honor" -> OemPowerHint.HONOR
            "oppo", "realme", "oneplus" -> OemPowerHint.OPPO
            "vivo", "iqoo" -> OemPowerHint.VIVO
            "samsung" -> OemPowerHint.SAMSUNG
            "lenovo" -> OemPowerHint.LENOVO
            "zte", "nubia" -> OemPowerHint.ZTE
            "meizu" -> OemPowerHint.MEIZU
            else -> null
        }
    }
}
