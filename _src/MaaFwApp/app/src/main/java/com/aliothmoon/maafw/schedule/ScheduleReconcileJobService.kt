package com.aliothmoon.maafw.schedule

import android.app.job.JobInfo
import android.app.job.JobParameters
import android.app.job.JobScheduler
import android.app.job.JobService
import android.content.ComponentName
import android.content.Context
import com.aliothmoon.maafw.MaaDispatchers
import com.aliothmoon.maafw.privileged.AutoConnectGate
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull
import org.koin.core.context.GlobalContext
import timber.log.Timber

/**
 * 定时任务无人值守自愈巡检（原生 JobScheduler，仅存在启用策略时注册）
 *
 * 当单次精确闹钟被夜间省电/睡眠优化吞掉且用户多日未打开 App 时，
 * 白天系统批处理拉起此 Job 补挂下一轮闹钟并补发漏触发日志与通知
 */
class ScheduleReconcileJobService : JobService() {

    private val scope = CoroutineScope(SupervisorJob() + MaaDispatchers.IO)
    private var runningJob: Job? = null

    override fun onCreate() {
        super.onCreate()
        GlobalContext.getOrNull()?.get<AutoConnectGate>()?.markPatrolStart()
    }

    override fun onStartJob(params: JobParameters): Boolean {
        val koin = GlobalContext.getOrNull()
        if (koin == null) {
            Timber.w("ScheduleReconcileJob: Koin not initialized")
            return false
        }
        runningJob?.cancel()
        runningJob = scope.launch {
            var reschedule = false
            try {
                // 冷启动首次解析会拉起 DataStore 等依赖链，放主线程 onStartJob 易触发后台 ANR
                val store: ScheduleStrategyStore = koin.get()
                val alarms: ScheduleAlarmManager = koin.get()
                val missedReporter: ScheduleMissedReporter = koin.get()
                val loaded = withTimeoutOrNull(LOAD_TIMEOUT_MS) {
                    store.isLoaded.first { it }
                }
                if (loaded == null) {
                    Timber.w("ScheduleReconcileJob: DataStore load timeout, retry later")
                    reschedule = true
                    return@launch
                }
                val repaired = alarms.patrol { store.strategies.value }
                Timber.i("ScheduleReconcileJob: repaired=%d/%d", repaired, store.strategies.value.size)
                if (alarms.hasPendingMissed()) {
                    missedReporter.reportMissed()
                }
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                Timber.w(e, "ScheduleReconcileJob failed")
                reschedule = true
            } finally {
                jobFinished(params, reschedule)
            }
        }
        return true
    }

    override fun onStopJob(params: JobParameters): Boolean {
        runningJob?.cancel()
        runningJob = null
        return true
    }

    override fun onDestroy() {
        scope.cancel()
        super.onDestroy()
    }

    companion object {
        const val JOB_ID = 0x5C4F
        const val PERIODIC_INTERVAL_MS = 6 * 60 * 60_000L
        private const val LOAD_TIMEOUT_MS = 5_000L

        /** 有启用策略时挂定期巡检，全部禁用或删除后撤掉；已存在时不重复注册以免重置周期 */
        fun sync(context: Context, hasEnabledStrategies: Boolean) {
            runCatching {
                val scheduler = context.getSystemService(JobScheduler::class.java) ?: return
                val existing = scheduler.getPendingJob(JOB_ID)
                if (hasEnabledStrategies) {
                    if (existing != null) return
                    val result = scheduleJob(context, scheduler, persisted = true)
                    Timber.i("ScheduleReconcileJob scheduled: result=%d", result)
                } else if (existing != null) {
                    scheduler.cancel(JOB_ID)
                    Timber.i("ScheduleReconcileJob cancelled: no enabled strategies")
                }
            }.onFailure { Timber.w(it, "ScheduleReconcileJob sync failed") }
        }

        private fun scheduleJob(context: Context, scheduler: JobScheduler, persisted: Boolean): Int =
            try {
                scheduler.schedule(buildJobInfo(context, persisted))
            } catch (e: RuntimeException) {
                if (!persisted) throw e
                Timber.w(e, "ScheduleReconcileJob persisted schedule rejected, fallback non-persisted")
                scheduler.schedule(buildJobInfo(context, persisted = false))
            }

        private fun buildJobInfo(context: Context, persisted: Boolean): JobInfo =
            JobInfo.Builder(
                JOB_ID,
                ComponentName(context, ScheduleReconcileJobService::class.java),
            )
                .setPeriodic(PERIODIC_INTERVAL_MS)
                .setPersisted(persisted)
                .build()
    }
}
