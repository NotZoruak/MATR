package com.aliothmoon.maafw.schedule

import android.content.Context
import android.os.Process
import com.aliothmoon.maafw.BuildConfig
import com.aliothmoon.maafw.MaaDispatchers
import com.aliothmoon.maafw.RemoteService
import com.aliothmoon.maafw.domain.LabFeatures
import com.aliothmoon.maafw.privileged.PrivilegedServicePort
import com.aliothmoon.maafw.privileged.PrivilegedServiceState
import com.aliothmoon.maafw.root.ScheduleWakePlan
import com.aliothmoon.maafw.root.userIdOf
import com.aliothmoon.maafw.settings.LabSettingsManager
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.FlowPreview
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.debounce
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.distinctUntilChangedBy
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import timber.log.Timber

/**
 * 在实验室开关开启且提权服务已连接时，将近期触发计划（含刚过点尚未拉起的待补救项）同步给唤醒守护进程
 */
@OptIn(FlowPreview::class)
class ScheduleDaemonSync(
    private val context: Context,
    private val store: ScheduleStrategyStore,
    private val alarmManager: ScheduleAlarmManager,
    private val labSettings: LabSettingsManager,
    private val servicePort: PrivilegedServicePort,
    private val scope: CoroutineScope,
) {
    companion object {
        private const val SYNC_DEBOUNCE_MS = 500L
        const val ENTRIES_PER_STRATEGY = 4
        const val HORIZON_MS = 8 * 24 * 60 * 60_000L
        const val MAX_ENTRIES = 64

        internal fun planEntries(
            strategies: List<ScheduleStrategy>,
            nowMs: Long,
            pending: (ScheduleStrategy) -> List<Long>,
            startAfter: (ScheduleStrategy) -> Long,
            nextAfter: (ScheduleStrategy, Long) -> Long?,
        ): List<ScheduleWakePlan.Entry> {
            val horizon = nowMs + HORIZON_MS
            val entries = ArrayList<ScheduleWakePlan.Entry>()
            strategies.filter { it.enabled && ScheduleWakePlan.Entry.isValidId(it.id) }.forEach { strategy ->
                pending(strategy).forEach { entries += ScheduleWakePlan.Entry(strategy.id, it) }
                var after = startAfter(strategy)
                repeat(ENTRIES_PER_STRATEGY) {
                    val next = nextAfter(strategy, after)
                    if (next == null || next <= after || next > horizon) return@forEach
                    entries += ScheduleWakePlan.Entry(strategy.id, next)
                    after = next
                }
            }
            return entries.sortedBy { it.scheduledTimeMs }.take(MAX_ENTRIES)
        }
    }

    private data class Input(
        val strategies: List<ScheduleStrategy>,
        val loaded: Boolean,
        val enabled: Boolean,
        val service: RemoteService?,
        val rescheduleCount: Int,
    )

    private var job: Job? = null

    /** null 表示未知，首次连上提权服务时即使开关关闭也发送一次空计划以清理残留守护进程 */
    private var daemonMayRun: Boolean? = null

    @Synchronized
    fun start() {
        if (job?.isActive == true) return
        job = scope.launch(MaaDispatchers.IO) {
            labSettings.awaitLoaded()
            combine(
                store.strategies.distinctUntilChangedBy { it.map(::scheduleKey) },
                store.isLoaded,
                labSettings.enabledIds.map { LabFeatures.SCHEDULE_WAKE_DAEMON in it },
                servicePort.serviceState.map { state ->
                    if (state == PrivilegedServiceState.Connected) servicePort.serviceOrNull() else null
                },
                alarmManager.rescheduleCount,
            ) { strategies, loaded, enabled, service, rescheduleCount ->
                Input(strategies, loaded, enabled, service, rescheduleCount)
            }
                .distinctUntilChanged()
                .debounce(SYNC_DEBOUNCE_MS)
                .collect { sync(it) }
        }
    }

    private fun sync(input: Input) {
        ScheduleDaemonEntry.setEnabled(context, input.enabled)
        val service = input.service ?: return
        if (!input.loaded) return
        val now = System.currentTimeMillis()
        val entries = if (input.enabled) {
            planEntries(
                input.strategies,
                now,
                pending = { alarmManager.pendingTriggers(it.id, now - ScheduleWakePlan.MAX_CATCHUP_MS, now) },
                startAfter = { alarmManager.planStartMs(it.id, now) },
                nextAfter = { strategy, after ->
                    alarmManager.computeNextTrigger(strategy, after)?.toInstant()?.toEpochMilli()
                },
            )
        } else {
            emptyList()
        }
        // 已确认守护进程停止后不再重复发送空计划
        if (entries.isEmpty() && daemonMayRun == false) return
        runCatching { service.syncScheduleDaemon(buildPlan(entries).serialize()) }
            .onSuccess { ok ->
                if (ok) {
                    daemonMayRun = entries.isNotEmpty()
                    ScheduleDaemonEntry.markPlanSynced(context, entries.isNotEmpty())
                } else {
                    Timber.w("Schedule daemon sync rejected")
                }
            }
            .onFailure { Timber.w(it, "Sync schedule daemon failed") }
    }

    /** 仅提取排期相关字段，忽略执行结果回写避免重复同步 */
    private fun scheduleKey(s: ScheduleStrategy) = listOf(
        s.id, s.enabled, s.scheduleType, s.daysOfWeek, s.executionTimes,
        s.startTimeMs, s.intervalDays, s.intervalHours,
    )

    private fun buildPlan(entries: List<ScheduleWakePlan.Entry>): ScheduleWakePlan = ScheduleWakePlan(
        BuildConfig.VERSION_CODE.toLong(),
        userIdOf(Process.myUid()),
        context.applicationInfo.sourceDir,
        entries,
    )
}
