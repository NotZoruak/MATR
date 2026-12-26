package com.aliothmoon.maafw.constant

/**
 * 采集与注入的目标屏，由用户在设置里选（[com.aliothmoon.maafw.domain.RunMode]）
 *
 * PRIMARY 采主屏：不建虚拟屏，尺寸跟着设备旋转走，预览里的手动触摸不接管（用户直接摸真屏即可）
 * BACKGROUND 建虚拟屏：尺寸由用户选的 ResolutionPreset 决定，目标应用被拉到该屏上
 */
object DisplayMode {
    const val PRIMARY = 1
    const val BACKGROUND = 2
}

/** 后台虚拟屏的建屏后端；外壳仅提供 Legacy 与 VDM（Android 14+）两档，默认 Legacy */
object VirtualDisplayBackendMode {
    const val LEGACY = 1
    const val VDM = 2
}
