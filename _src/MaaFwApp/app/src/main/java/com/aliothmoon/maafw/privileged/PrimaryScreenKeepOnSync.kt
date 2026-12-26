package com.aliothmoon.maafw.privileged

import com.aliothmoon.maafw.MaaDispatchers
import com.aliothmoon.maafw.RemoteService
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.launch
import timber.log.Timber

/** 汇总主屏 FLAG_KEEP_SCREEN_ON 的两个来源（主界面、软件屏保）同步给特权进程，供 HyperOS 防变暗保活判断 */
class PrimaryScreenKeepOnSync(
    private val screenSaverShowing: StateFlow<Boolean>,
    private val servicePort: PrivilegedServicePort,
    private val scope: CoroutineScope,
    private val dispatcher: CoroutineDispatcher = MaaDispatchers.IO,
) {
    private var job: Job? = null
    private val activityKeepOn = MutableStateFlow(false)

    fun setActivityKeepOn(enabled: Boolean) {
        activityKeepOn.value = enabled
    }

    @Synchronized
    fun start() {
        if (job?.isActive == true) return
        val keepOnFlow = combine(activityKeepOn, screenSaverShowing) { activity, saver ->
            activity || saver
        }.distinctUntilChanged()
        job = scope.launch(dispatcher) {
            var lastService: RemoteService? = null
            var lastSent: Boolean? = null
            combine(keepOnFlow, servicePort.serviceState) { keepOn, state ->
                keepOn to (if (state == PrivilegedServiceState.Connected) servicePort.serviceOrNull() else null)
            }.collect { (keepOn, service) ->
                if (service == null) {
                    lastService = null
                    lastSent = null
                    return@collect
                }
                // 新连上且当前未持常亮锁时远端默认就是 false，省掉一次无意义 IPC
                if (lastService == null && !keepOn) {
                    lastService = service
                    lastSent = false
                    return@collect
                }
                if (service === lastService && keepOn == lastSent) return@collect
                val ok = runCatching { service.setPrimaryScreenKeepOn(keepOn) }
                    .onFailure { Timber.w(it, "setPrimaryScreenKeepOn(%s) failed", keepOn) }
                    .isSuccess
                if (ok) {
                    lastService = service
                    lastSent = keepOn
                } else {
                    lastService = null
                    lastSent = null
                }
            }
        }
    }
}
