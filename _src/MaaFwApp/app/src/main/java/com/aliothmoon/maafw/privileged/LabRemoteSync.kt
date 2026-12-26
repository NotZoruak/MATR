package com.aliothmoon.maafw.privileged

import com.aliothmoon.maafw.MaaDispatchers
import com.aliothmoon.maafw.settings.LabSettingsManager
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.launch
import timber.log.Timber

/** 实验室开关变化或特权服务重连时同步下发特权侧实验开关 */
class LabRemoteSync(
    private val labSettings: LabSettingsManager,
    private val servicePort: PrivilegedServicePort,
    private val scope: CoroutineScope,
) {
    private var job: Job? = null

    fun start() {
        if (job?.isActive == true) return
        job = scope.launch(MaaDispatchers.IO) {
            combine(labSettings.remoteEnabledIds, servicePort.serviceState) { ids, state ->
                ids to (if (state == PrivilegedServiceState.Connected) servicePort.serviceOrNull() else null)
            }.collect { (ids, service) ->
                if (service != null) {
                    runCatching { service.setLabFlags(ids.toTypedArray()) }
                        .onFailure { Timber.w(it, "sync lab flags failed") }
                }
            }
        }
    }
}
