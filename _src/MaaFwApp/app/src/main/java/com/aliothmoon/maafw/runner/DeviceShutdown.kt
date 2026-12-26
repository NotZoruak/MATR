package com.aliothmoon.maafw.runner

import com.aliothmoon.maafw.domain.RunMode
import com.aliothmoon.maafw.domain.ShutdownOnTaskEnd
import com.aliothmoon.maafw.notification.ShutdownNotice
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.TimeoutCancellationException
import kotlinx.coroutines.async
import kotlinx.coroutines.cancelChildren
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.filterNotNull
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.selects.select
import kotlinx.coroutines.withTimeout
import timber.log.Timber
import kotlin.contracts.ExperimentalContracts
import kotlin.contracts.contract

/**
 * 后台模式任务自动结束后倒计时关机
 *
 * 发起请求之前随时可以打断：点取消、档位改回 OFF、开了新一轮、有定时在排队；手动停止与主动断开不关机，但仍消耗 ONCE
 * 发起关机前等外发推送冲刷并占用 [RunLauncher] 投递闸门，失败或宽限期满仍未关机时发通知并放锁
 */
class DeviceShutdown(
    private val acquireWakeLock: (Long) -> (() -> Unit),
    private val runnerState: StateFlow<RunnerState>,
    private val hasWaitersFlow: StateFlow<Boolean>,
    private val withShutdownGuard: suspend (suspend () -> Boolean) -> Boolean?,
    private val awaitPendingNotifications: suspend (Long) -> Unit,
    /** 连接服务可能挂起，发 IPC 前再检查一次。null 表示请求已取消。 */
    private val requestRemoteShutdown: suspend (canProceed: () -> Boolean) -> Boolean?,
    private val notice: ShutdownNotice,
    /** 已折算实验室开关，未开启时恒为 OFF */
    private val mode: () -> ShutdownOnTaskEnd,
    private val modeChanges: Flow<ShutdownOnTaskEnd>,
    private val setMode: suspend (ShutdownOnTaskEnd) -> Unit,
    private val scope: CoroutineScope,
    private val elapsedRealtimeMs: () -> Long,
    private val countdownMs: Long = COUNTDOWN_MS,
    private val notifyFlushTimeoutMs: Long = NOTIFY_FLUSH_TIMEOUT_MS,
    private val ipcTimeoutMs: Long = IPC_TIMEOUT_MS,
    private val shutdownGraceMs: Long = SHUTDOWN_GRACE_MS,
) {
    @Volatile
    private var job: Job? = null

    fun armedFor(reason: RunEndReason, stoppedAtLimit: Boolean, runMode: RunMode): Boolean {
        if (!endedInBackground(reason, runMode)) return false
        if (endedByUser(reason, stoppedAtLimit)) return false
        if (hasWaitersFlow.value) return false
        return mode() != ShutdownOnTaskEnd.OFF
    }

    fun onRunEnded(reason: RunEndReason, stoppedAtLimit: Boolean, runMode: RunMode) {
        if (!endedInBackground(reason, runMode)) return
        if (armedFor(reason, stoppedAtLimit, runMode)) {
            if (job?.isActive != true) job = scope.launch { run() }
            return
        }
        scope.launch { consumeOnce() }
    }

    /** 上个进程死在倒计时里，取消按钮已失效：撤掉通知，「仅本次」随之作废 */
    suspend fun discardInterruptedCountdown() {
        if (!notice.dismissStale()) return
        Timber.w("DeviceShutdown: previous process died during the countdown, discarded")
        consumeOnce()
    }

    /** 准备阶段就失败的一轮没跑过任务，不算结束 */
    @OptIn(ExperimentalContracts::class)
    private fun endedInBackground(reason: RunEndReason, runMode: RunMode): Boolean {
        contract { returns(true) implies (reason is RunEndReason.Ran) }
        return runMode == RunMode.BACKGROUND && reason is RunEndReason.Ran &&
            (reason.result as? ExecutionResult.Failed)?.stage != FailureStage.PREPARING
    }

    private fun endedByUser(reason: RunEndReason.Ran, stoppedAtLimit: Boolean): Boolean = when (val result = reason.result) {
        is ExecutionResult.Cancelled -> !stoppedAtLimit
        is ExecutionResult.Failed -> result.stage == FailureStage.DISCONNECTED
        else -> false
    }

    /** 返回消费前的档位，区分主动关闭和这里消费「仅本次」写下的 OFF。 */
    private suspend fun consumeOnce(): ShutdownOnTaskEnd {
        val selected = mode()
        if (selected == ShutdownOnTaskEnd.ONCE) setMode(ShutdownOnTaskEnd.OFF)
        return selected
    }

    private suspend fun run() {
        val cancelled = MutableStateFlow(false)
        val countdownEnd = elapsedRealtimeMs() + countdownMs
        val requestDeadline = countdownEnd + notifyFlushTimeoutMs + MAX_OVERSHOOT_MS
        // 通知是唯一的取消入口，发不出去就不关
        if (!notice.showCountdown(countdownMs) { cancelled.value = true }) {
            Timber.w("DeviceShutdown: countdown notification unavailable, skipped")
            notice.dismiss()
            consumeOnce()
            return
        }
        Timber.i("DeviceShutdown: countdown started")
        val releaseWakeLock = runCatching { acquireWakeLock(WAKE_TIMEOUT_MS) }.getOrDefault {}
        var failed = false
        try {
            val proceed = countDown(cancelled, countdownEnd)
            val selected = consumeOnce()
            if (!proceed || selected == ShutdownOnTaskEnd.OFF) return

            // 推送、偏好落盘和重连都可能挂起。取到远端之后、真正请求关机之前仍能取消。
            fun canProceed(): Boolean = !cancelled.value && elapsedRealtimeMs() <= requestDeadline &&
                !runnerState.value.phase.isBusy && !hasWaitersFlow.value &&
                (selected == ShutdownOnTaskEnd.ONCE || mode() != ShutdownOnTaskEnd.OFF)

            if (!canProceed()) return
            val attempted = withShutdownGuard {
                val accepted = invokeShutdown(::canProceed) ?: return@withShutdownGuard false
                if (accepted) {
                    // 关机成功时进程会先被杀，等不到这里
                    delay(shutdownGraceMs)
                    Timber.w("DeviceShutdown: accepted but device still running")
                }
                true
            }
            if (attempted == null) Timber.i("DeviceShutdown: launch gate busy, aborted")
            // 只有发起过关机、到这里进程却仍在运行时才发失败通知。
            failed = attempted == true
        } finally {
            if (failed) notice.showFailed() else notice.dismiss()
            runCatching { releaseWakeLock() }
        }
    }

    private suspend fun countDown(cancelled: StateFlow<Boolean>, countdownEnd: Long): Boolean = coroutineScope {
        val interruption = combine(cancelled, runnerState, hasWaitersFlow, modeChanges) { byUser, runner, waiting, current ->
            when {
                byUser -> "cancelled"
                current == ShutdownOnTaskEnd.OFF -> "turned off"
                runner.phase.isBusy -> "new run"
                waiting -> "run waiting"
                else -> null
            }
        }
        val interrupted = async { interruption.filterNotNull().first() }
        val elapsed = async {
            delay(countdownMs)
            val overshoot = elapsedRealtimeMs() - countdownEnd
            // 进程被冻结时计时照走，一解冻就到点，那时用户多半正拿着手机
            if (overshoot > MAX_OVERSHOOT_MS) return@async "countdown overran by ${overshoot}ms"
            awaitPendingNotifications(notifyFlushTimeoutMs)
            null
        }
        val reason = select {
            interrupted.onAwait { it }
            elapsed.onAwait { it }
        }
        coroutineContext.cancelChildren()
        if (reason != null) Timber.i("DeviceShutdown: aborted, %s", reason)
        reason == null
    }

    private suspend fun invokeShutdown(canProceed: () -> Boolean): Boolean? = try {
        withTimeout(ipcTimeoutMs) { requestRemoteShutdown(canProceed) }
    } catch (e: Exception) {
        if (e is CancellationException && e !is TimeoutCancellationException) throw e
        Timber.w(e, "DeviceShutdown: IPC failed")
        false
    }

    companion object {
        const val COUNTDOWN_MS = 60_000L
        const val NOTIFY_FLUSH_TIMEOUT_MS = 30_000L
        const val IPC_TIMEOUT_MS = 10_000L
        const val SHUTDOWN_GRACE_MS = 60_000L
        const val WAKE_TIMEOUT_MS = 180_000L

        /** 正常调度误差是毫秒级，晚这么多只能是进程被冻结过 */
        const val MAX_OVERSHOOT_MS = 15_000L
    }
}

/** 排在所有收尾挂载物（含 CollapseAfterRunHook）之后，一轮跑完按需启动关机倒计时 */
class DeviceShutdownHook(private val deviceShutdown: () -> DeviceShutdown) : RunEnvHook {

    override val id: String = "device-shutdown"
    override val anchor: Anchor = Anchor.BeforeDispatch
    override val order: Int = HookOrder.DEVICE_SHUTDOWN
    override val gating: Boolean = false

    override suspend fun engage(ctx: RunContext): EngageResult {
        if (ctx.runMode != RunMode.BACKGROUND) return EngageResult.Skipped()
        return EngageResult.Engaged(Release { reason ->
            deviceShutdown().onRunEnded(
                reason = reason,
                stoppedAtLimit = ctx.stoppedAtLimit.get(),
                runMode = ctx.runMode,
            )
        })
    }
}
