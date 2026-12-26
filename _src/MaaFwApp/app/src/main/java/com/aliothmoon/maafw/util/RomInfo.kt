package com.aliothmoon.maafw.util

import android.os.Build
import java.util.Locale

data class Rom(val name: String, val version: String) {
    val isXiaomi: Boolean get() = name == "hyperos" || name == "miui"
    val isColorOs: Boolean get() = name == "coloros"
    val isMagicOrEmui: Boolean get() = name == "magicos" || name == "harmonyos" || name == "emui"
    val isOriginOs: Boolean get() = name.startsWith("originos") || name.startsWith("funtouch")
}

/**
 * 厂商 ROM 的类型与版本，App 与特权进程两边共用
 *
 * 提权失败、定时不触发、后台被杀多半跟 ROM 有关，Android 版本号分不出是哪家
 */
object RomDetector {

    private const val OTHER = "other"

    /** 系统属性开机后不变，查一次就够 */
    val current: Rom by lazy { detect() }

    /** 顺序有讲究：HyperOS 仍带着 MIUI 的属性，鸿蒙仍带着 EMUI 的属性 */
    fun detect(prop: (String) -> String = RomInfo::systemProperty): Rom {
        prop("ro.mi.os.version.name").ifNotBlank { return Rom("hyperos", it.removePrefix("OS")) }
        prop("ro.miui.ui.version.name").ifNotBlank { return Rom("miui", it) }
        // vivo 的 os.name 在 OriginOS 上仍报 Funtouch，以 display id 为准
        prop("ro.vivo.os.build.display.id").ifNotBlank { return splitNameAndVersion(it) }
        prop("ro.vivo.os.name").ifNotBlank { return Rom(it.lowercase(Locale.ROOT), prop("ro.vivo.os.version")) }
        prop("ro.build.version.oplusrom").ifNotBlank { return Rom("coloros", it) }
        prop("ro.build.version.opporom").ifNotBlank { return Rom("coloros", it) }
        prop("hw_sc.build.platform.version").ifNotBlank { return Rom("harmonyos", it) }
        prop("ro.build.version.magic").ifNotBlank { return Rom("magicos", it.substringAfter('_')) }
        prop("ro.build.version.emui").ifNotBlank { return Rom("emui", it.substringAfter('_')) }
        prop("ro.build.version.oneui").ifNotBlank { return Rom("oneui", oneUiVersion(it)) }
        prop("ro.build.version.zuxos").ifNotBlank { return Rom("zuxos", it) }
        prop("ro.build.version.zui").ifNotBlank { return Rom("zui", it) }
        prop("ro.flyme.version.id").ifNotBlank { return Rom("flyme", it) }
        prop("ro.build.rom.id").ifNotBlank { raw ->
            val lower = raw.lowercase(Locale.ROOT)
            when {
                lower.startsWith("redmagicos") -> return Rom("redmagicos", raw.substringAfter('_', ""))
                lower.startsWith("myos") -> return Rom("myos", raw.substring(4).trimStart('_', ' '))
            }
        }
        return Rom(OTHER, "")
    }

    /** `OriginOS 4` → originos / 4 */
    private fun splitNameAndVersion(display: String): Rom {
        val text = display.trim()
        val version = text.substringAfterLast(' ', "")
        return if (version.firstOrNull()?.isDigit() == true) {
            Rom(text.substringBeforeLast(' ').replace(" ", "").lowercase(Locale.ROOT), version)
        } else {
            Rom(text.replace(" ", "").lowercase(Locale.ROOT), "")
        }
    }

    /** 三星把版本编成一个整数，`60101` 即 6.1.1 */
    private fun oneUiVersion(raw: String): String {
        val code = raw.toIntOrNull() ?: return raw
        return "${code / 10000}.${code / 100 % 100}.${code % 100}"
    }

    private inline fun String.ifNotBlank(block: (String) -> Unit) {
        if (isNotBlank()) block(trim())
    }
}

/** 按厂商、品牌的机型判断，两个进程共用；要分 ROM 和版本用 [RomDetector] */
object Manufacturer {

    // 后台管控激进，定时任务要引导开自启动
    private val RESTRICTIVE = setOf(
        "xiaomi", "redmi", "poco", "blackshark",
        "oppo", "realme", "oneplus",
        "vivo", "iqoo", "huawei", "honor", "samsung",
        "lenovo", "motorola",
        "meizu", "smartisan", "letv", "zte", "nubia",
    )

    private val name: String get() = Build.MANUFACTURER.orEmpty().lowercase(Locale.ROOT)

    fun isSamsung(): Boolean = name == "samsung"

    fun isHonorBrand(): Boolean = Build.BRAND.equals("honor", ignoreCase = true)

    fun isKnownRestrictive(): Boolean = name in RESTRICTIVE
}

/**
 * 读系统属性与小米快捷判定；走反射，app 与特权进程两边都能用
 *
 * 不按 `Build.MANUFACTURER` 判：红米、POCO 与刷了别家 ROM 的小米机都对不上
 */
object RomInfo {

    /** MIUI 或 HyperOS */
    val isXiaomi: Boolean get() = RomDetector.current.isXiaomi

    internal fun isXiaomi(prop: (String) -> String): Boolean = RomDetector.detect(prop).isXiaomi

    private val getter by lazy {
        runCatching { Class.forName("android.os.SystemProperties").getMethod("get", String::class.java) }.getOrNull()
    }

    /** 读不到（没有这个键、反射被拦）一律空串 */
    fun systemProperty(key: String): String =
        runCatching { getter?.invoke(null, key) as? String }.getOrNull().orEmpty()
}
