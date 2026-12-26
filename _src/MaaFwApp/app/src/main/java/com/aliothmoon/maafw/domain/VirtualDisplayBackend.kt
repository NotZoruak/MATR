package com.aliothmoon.maafw.domain

import com.aliothmoon.maafw.constant.AndroidVersions
import com.aliothmoon.maafw.constant.VirtualDisplayBackendMode

/** 后台模式虚拟屏建屏方式：Legacy 走 DisplayManager，VDM（Android 14+）走 VirtualDevice 独立显示组 */
enum class VirtualDisplayBackend(val aidlMode: Int) {
    LEGACY(VirtualDisplayBackendMode.LEGACY),
    VDM(VirtualDisplayBackendMode.VDM),
    ;

    /** 换机、云备份会把 VDM 带到没有它的系统上，那里连设置行都不显示，只能按 LEGACY 用 */
    fun effectiveOn(sdkInt: Int): VirtualDisplayBackend = if (sdkInt >= AndroidVersions.API_34_ANDROID_14) this else LEGACY

    companion object {
        fun resolve(raw: String): VirtualDisplayBackend =
            runCatching { valueOf(raw) }.getOrDefault(LEGACY)
    }
}
