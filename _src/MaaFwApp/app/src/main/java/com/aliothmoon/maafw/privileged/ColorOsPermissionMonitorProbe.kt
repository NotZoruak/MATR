package com.aliothmoon.maafw.privileged

import com.aliothmoon.maafw.MaaDispatchers
import com.aliothmoon.maafw.domain.RemoteBackend
import com.aliothmoon.maafw.util.ColorOsPermissionMonitor
import com.aliothmoon.maafw.util.Rom
import com.aliothmoon.maafw.util.RomDetector
import com.aliothmoon.maafw.util.RomInfo
import kotlinx.coroutines.withContext

/** App 侧 ColorOS 权限监控探针：仅 Shizuku 后端在属性不可读时走 Shizuku 能力兜底 */
internal object ColorOsPermissionMonitorProbe {

    suspend fun detect(
        backend: RemoteBackend,
        rom: Rom = RomDetector.current,
        prop: (String) -> String = RomInfo::systemProperty,
        shizukuGrantDenied: () -> Boolean = ShizukuManager::isGrantRuntimePermissionsDenied,
    ): ColorOsPermissionMonitor.DetectionResult = withContext(MaaDispatchers.IO) {
        ColorOsPermissionMonitor.detect(
            rom = rom,
            prop = prop,
            shizukuGrantDenied = { backend == RemoteBackend.SHIZUKU && shizukuGrantDenied() },
        )
    }
}
