package com.aliothmoon.maafw.schedule

import android.app.AlarmManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.content.SharedPreferences
import android.os.Build
import android.os.SystemClock
import androidx.core.content.edit
import com.aliothmoon.maafw.BuildConfig
import com.aliothmoon.maafw.root.ScheduleWakePlan
import kotlinx.coroutines.channels.BufferOverflow
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import timber.log.Timber
import java.time.Instant
import java.time.ZoneId
import java.time.ZonedDateTime

/**
 * 把 [ScheduleStrategy] 翻成系统闹钟
 *
 * 一条策略同一时刻只挂一个闹钟，requestCode 由 id 推导，重复注册即覆盖
 * 闹钟不自续：每次触发由 [ScheduleExecutionService] 在发起执行前调 [scheduleNext] 接上下一环，
 * 服务起不来时由 [ScheduleReceiver] 兜底补注册——否则链一断就再也不响；
 * 规则暂时读不出时走 [scheduleRetry]，重试用尽仍读不出走 [scheduleReconnect]，读得出再接回正常链
 */
class ScheduleAlarmManager internal constructor(
    private val context: Context,
    private val onReconcileJobSync: (Boolean) -> Unit,
) {
    constructor(context: Context) : this(
        context = context,
        onReconcileJobSync = { enabled -> ScheduleReconcileJobService.sync(context, enabled) },
    )

    private val alarmManager = context.getSystemService(Context.ALARM_SERVICE) as AlarmManager

    /**
     * 闹钟链的账本：每条规则最近投递的原定时刻、挂着的那发重试、正常链挂上的触发点、
     * 最近一次闹钟到达的原定时刻，以及判出来还没取走的漏触发
     *
     * AlarmManager 查不出挂着的是哪一发，进程一换就只剩这里。不进 [ScheduleStrategyStore]：
     * 这本账恰恰要在规则还没读出来的时候可用
     */
    private val ledger = context.getSharedPreferences(LEDGER_NAME, Context.MODE_PRIVATE)

    /**
     * 进程启动的重排与闹钟拉起的那次投递常常同时在跑：先读到重试、再在投递记账之后把它挂回去，
     * 就会顶掉投递刚接上的下一环。读账到挂闹钟这一段与 [markDelivered] 互斥
     */
    private val ledgerLock = Any()

    private fun missedGraceMs(): Long = missedGraceMs(context)

    private val _missedQueued = MutableSharedFlow<Unit>(
        extraBufferCapacity = 1,
        onBufferOverflow = BufferOverflow.DROP_OLDEST,
    )

    /** 漏触发入队即发，由应用进程取走补记（[drainMissed]） */
    val missedQueued: SharedFlow<Unit> = _missedQueued.asSharedFlow()

    private val _rescheduleCount = MutableStateFlow(0)

    /** 闹钟重排、增删改与巡检计数，供定时唤醒守护进程同步最新计划 */
    val rescheduleCount: StateFlow<Int> = _rescheduleCount.asStateFlow()

    /** [rebooted]：触发点之后设备重启过，可能到点时就是关机的 */
    data class MissedTrigger(val strategyId: String, val scheduledTimeMs: Long, val rebooted: Boolean)

    /** 增量巡检单条启用策略的结论 */
    internal enum class ReconcileAction {
        /** 未来正常待触发，或刚过点仍在宽限期内等待延迟投递，不动 */
        KEEP,

        /** 未挂载、确认漏触发、已触发未续排或 PendingIntent 丢失，需补挂 */
        REPAIR,
    }

    fun scheduleNext(strategy: ScheduleStrategy, afterEpochMs: Long = 0L): Boolean {
        if (!strategy.enabled) return false
        val next = computeNextTrigger(strategy, afterEpochMs)
        if (next == null) {
            Timber.d("Strategy %s has no next trigger; not scheduling", strategy.id)
            clearPendingRetry(strategy.id)
            arm(strategy.id, 0L)
            return false
        }
        val triggerMs = next.toInstant().toEpochMilli()
        // 没挂上也要撤掉旧触发点，否则过期后会被误报成漏触发
        val registered = register(strategy.id, scheduledTimeMs = triggerMs, triggerMs = triggerMs)
        arm(strategy.id, if (registered) triggerMs else 0L)
        if (registered) onReconcileJobSync(true)
        _rescheduleCount.update { it + 1 }
        Timber.i("Strategy %s next trigger %s", strategy.id, next)
        return registered
    }

    /**
     * 规则暂时读不出来时，[RETRY_DELAY_MS] 后再投一次同一个原定时刻
     *
     * 原定时刻不变，requestId 就不变：重试与迟到的原投递撞上也只会跑一次。
     * 与正常闹钟共用一个槽位，重试成功后由 [scheduleNext] 接回正常的下一环
     *
     * @param retryCount 本次投递已经是第几次重试
     * @return false 表示已到上限、本次放弃
     */
    fun scheduleRetry(strategyId: String, scheduledTimeMs: Long, retryCount: Int): Boolean {
        if (retryCount >= MAX_RETRY_COUNT) {
            Timber.w("Strategy %s gave up after %d retries", strategyId, retryCount)
            return false
        }
        register(
            strategyId,
            scheduledTimeMs = scheduledTimeMs,
            triggerMs = System.currentTimeMillis() + RETRY_DELAY_MS,
            retryCount = retryCount + 1,
        )
        Timber.i("Strategy %s retry #%d in %dms", strategyId, retryCount + 1, RETRY_DELAY_MS)
        return true
    }

    /**
     * 重试用尽而规则文件仍读不出：算不出下一环，只能每 [RECONNECT_DELAY_MS] 来看一眼
     *
     * 这一发只接链不跑，原定那一次已经放弃；读到规则后以 [scheduledTimeMs] 为界接回 [scheduleNext]
     */
    fun scheduleReconnect(strategyId: String, scheduledTimeMs: Long) {
        register(
            strategyId,
            scheduledTimeMs = scheduledTimeMs,
            triggerMs = System.currentTimeMillis() + RECONNECT_DELAY_MS,
            retryCount = RECONNECT_RETRY_COUNT,
        )
        Timber.i("Strategy %s waits for rules, check again in %dms", strategyId, RECONNECT_DELAY_MS)
    }

    /**
     * 闹钟到了，在 [ScheduleReceiver.onReceive] 第一行记，抢在进程启动的重排之前落盘，
     * 否则晚到的投递会被当成漏触发
     *
     * 不复用 [markDelivered]：那一笔故意等规则读出来才记，提前记会让挂着的重试在重排时被判不可续
     */
    fun markFired(strategyId: String, scheduledTimeMs: Long) {
        if (scheduledTimeMs <= 0L) return
        synchronized(ledgerLock) {
            markFired(context, strategyId, scheduledTimeMs)
            if (hasPendingMissedLocked()) _missedQueued.tryEmit(Unit)
        }
    }

    /** 这一次已投递、即将发起；整批重排以它为界，见 [resyncAfterEpochMs] */
    fun markDelivered(strategyId: String, scheduledTimeMs: Long) {
        if (scheduledTimeMs <= 0L) return
        synchronized(ledgerLock) {
            ledger.edit(commit = true) { putLong(DELIVERED_PREFIX + strategyId, scheduledTimeMs) }
        }
    }

    /** 换上新触发点前，旧的过了宽限还没到就记进漏触发队列；宽限期内被换下的先暂存到 parked:；[scheduledTimeMs] 为 0 即撤掉 */
    private fun arm(strategyId: String, scheduledTimeMs: Long) {
        synchronized(ledgerLock) {
            val now = System.currentTimeMillis()
            val grace = missedGraceMs()
            synchronized(settleLock) {
                val armed = ledger.getLong(ARMED_PREFIX + strategyId, 0L)
                val fired = ledger.getLong(FIRED_PREFIX + strategyId, 0L)
                ledger.edit(commit = true) {
                    val displaced = armed.takeIf { it in 1..now && fired < it }
                    settleParked(ledger, strategyId, now, grace, displaced = displaced)
                    if (scheduledTimeMs > 0L) putLong(ARMED_PREFIX + strategyId, scheduledTimeMs)
                    else remove(ARMED_PREFIX + strategyId)
                }
            }
            if (hasPendingMissedLocked()) _missedQueued.tryEmit(Unit)
        }
    }

    /** 时间往回拨后不把响过的那几次再交给守护进程 */
    fun planStartMs(strategyId: String, nowMs: Long): Long =
        maxOf(nowMs, resyncAfterEpochMs(lastDelivered(strategyId), nowMs))

    /** (fromMs, toMs] 内还没启动服务的触发时刻，守护进程重推计划时保留 */
    fun pendingTriggers(strategyId: String, fromMs: Long, toMs: Long): List<Long> = synchronized(ledgerLock) {
        val times = buildSet {
            add(ledger.getLong(ARMED_PREFIX + strategyId, 0L))
            addAll(ledger.triggerTimes(REPLACED_PREFIX + strategyId))
            addAll(ledger.triggerTimes(PARKED_PREFIX + strategyId))
            add(ledger.getLong(FIRED_PREFIX + strategyId, 0L))
        }
        times.filter { it in (fromMs + 1)..toMs && ScheduleTriggerClaim.startedBy(context, strategyId, it) == null }
    }

    /** 是否有尚未取走上报的漏触发记录 */
    fun hasPendingMissed(): Boolean = synchronized(ledgerLock) { hasPendingMissedLocked() }

    private fun hasPendingMissedLocked(): Boolean = ledger.all.keys.any { it.startsWith(MISSED_PREFIX) }

    /** 同步定期巡检 Job 的启停状态 */
    fun syncReconcileJob(hasEnabledStrategies: Boolean) {
        onReconcileJobSync(hasEnabledStrategies)
    }

    /** 取走漏触发队列；同一触发点后来到了的（晚于重排）在此剔除 */
    fun drainMissed(): List<MissedTrigger> = synchronized(ledgerLock) {
        val entries = ledger.all.filterKeys { it.startsWith(MISSED_PREFIX) }
        if (entries.isEmpty()) return emptyList()
        ledger.edit(commit = true) { entries.keys.forEach(::remove) }
        entries.mapNotNull { (key, rebooted) ->
            val body = key.removePrefix(MISSED_PREFIX)
            val id = body.substringBeforeLast(MISSED_SEP)
            val time = body.substringAfterLast(MISSED_SEP).toLongOrNull() ?: return@mapNotNull null
            if (ledger.getLong(FIRED_PREFIX + id, 0L) == time) return@mapNotNull null
            MissedTrigger(id, time, rebooted as? Boolean ?: false)
        }.sortedBy { it.scheduledTimeMs }
    }

    /** @return 闹钟有没有挂上 */
    private fun register(strategyId: String, scheduledTimeMs: Long, triggerMs: Long, retryCount: Int = 0): Boolean {
        // 先记账再挂：挂上了却没记住，整批重排时这发重试会被正常的下一环顶掉
        if (retryCount > 0) {
            ledger.edit(commit = true) {
                putString(RETRY_PREFIX + strategyId, PendingRetry(scheduledTimeMs, retryCount, triggerMs).encode())
            }
        } else {
            clearPendingRetry(strategyId)
        }
        revokeTrigger(strategyId)
        val pendingIntent = buildTriggerIntent(strategyId, scheduledTimeMs, retryCount)

        try {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S && !alarmManager.canScheduleExactAlarms()) {
                registerWithoutExactPermission(triggerMs, pendingIntent)
            } else {
                alarmManager.setExactAndAllowWhileIdle(AlarmManager.RTC_WAKEUP, triggerMs, pendingIntent)
            }
        } catch (e: SecurityException) {
            // 检查与调用之间权限被撤：系统随后杀进程、清闹钟，下次进程启动会重排，这里不能把调用方带崩
            Timber.e(e, "Strategy %s alarm rejected: exact alarm permission revoked", strategyId)
            return false
        } catch (e: IllegalStateException) {
            // 部分 ROM 给单个 app 的闹钟数设了上限，超了直接抛
            Timber.e(e, "Strategy %s alarm rejected by the system", strategyId)
            return false
        }
        return true
    }

    /**
     * 没有 SCHEDULE_EXACT_ALARM 时的退路
     *
     * setAlarmClock 在 12+ 同样要这项权限，调了直接抛，不能拿它兜底。电池白名单里的 app 仍被允许
     * setExact…，先试它；白名单也没有只能退成 inexact：可能被 Doze 推迟，广播起前台服务也不在豁免内，
     * 健康卡会把这两项都标出来
     */
    private fun registerWithoutExactPermission(triggerMs: Long, pendingIntent: PendingIntent) {
        try {
            alarmManager.setExactAndAllowWhileIdle(AlarmManager.RTC_WAKEUP, triggerMs, pendingIntent)
        } catch (e: SecurityException) {
            Timber.w("Exact alarm not allowed; falling back to an inexact alarm")
            alarmManager.setAndAllowWhileIdle(AlarmManager.RTC_WAKEUP, triggerMs, pendingIntent)
        }
    }

    /** API 31 起用户可单独关掉精确闹钟；关了只能靠电池白名单维持准点，否则退成可能延后的闹钟 */
    fun canScheduleExact(): Boolean =
        Build.VERSION.SDK_INT < Build.VERSION_CODES.S || alarmManager.canScheduleExactAlarms()

    /** 31 以下没有那个系统开关页，入口要藏掉，否则点了什么也不会发生 */
    fun hasExactAlarmToggle(): Boolean = Build.VERSION.SDK_INT >= Build.VERSION_CODES.S

    /**
     * 编辑保存后换上新规则的闹钟
     *
     * 挂着的重试原样留着（连同旧触发点）：它补的是规则读不出时错过的那一次，投递时读到的就是新规则，
     * 那次投递再接上下一环。重试与正常闹钟共用一个槽位，留它就不能同时排下一环。没有可续的重试才撤了重排
     */
    fun replace(strategy: ScheduleStrategy) {
        if (!strategy.enabled) {
            cancel(strategy.id)
            return
        }
        synchronized(ledgerLock) {
            val retry = pendingRetry(strategy.id)
            if (retry != null && retry.isResumable(lastDelivered(strategy.id), System.currentTimeMillis())) {
                Timber.i("Strategy %s keeps pending retry #%d across the edit", strategy.id, retry.retryCount)
                return
            }
            cancel(strategy.id)
            scheduleNext(strategy)
        }
    }

    /** 禁用、删除、改规则：撤掉槽位与挂着的重试，旧触发点也不再算漏触发 */
    fun cancel(strategyId: String) {
        synchronized(ledgerLock) {
            cancelSlot(strategyId)
            synchronized(settleLock) {
                val keys = listOf(ARMED_PREFIX, PARKED_PREFIX, REPLACED_PREFIX).map { it + strategyId }.filter(ledger::contains)
                if (keys.isNotEmpty()) ledger.edit { keys.forEach(::remove) }
            }
        }
        _rescheduleCount.update { it + 1 }
    }

    /** 只撤闹钟与重试；整批重排紧接着要拿旧触发点判漏触发，不能连它一起撤 */
    private fun cancelSlot(strategyId: String) {
        revokeTrigger(strategyId)
        clearPendingRetry(strategyId)
    }

    /**
     * 连 PendingIntent 一起作废，不能只原地改 extras：被 ROM 冻结扣住的闹钟放出来时才取 extras，
     * 改过就会带着下一次的时刻送来，当场多跑一轮，下一次也被记成跑过
     */
    private fun revokeTrigger(strategyId: String) {
        val pendingIntent = pendingTrigger(strategyId) ?: return
        alarmManager.cancel(pendingIntent)
        pendingIntent.cancel()
    }

    /** 规则确定已不在（删了，或规则文件损坏被重置）：撤掉槽位，账也一起清 */
    fun forget(strategyId: String) {
        synchronized(ledgerLock) {
            cancel(strategyId)
            val keys = listOf(DELIVERED_PREFIX + strategyId, FIRED_PREFIX + strategyId).filter(ledger::contains)
            if (keys.isNotEmpty()) ledger.edit { keys.forEach(::remove) }
        }
    }

    /**
     * 整批重排，只在规则读盘之后调
     *
     * - 停用的先撤：禁用与删除都会留下孤儿闹钟
     * - 挂着的重试原样接回：触发日志写了「将重试」，不能被正常的下一环顶掉
     * - 正常的下一环以最近已投递的原定时刻为界，时间往回拨也不会把响过的那次再挂一遍
     * - 账上有、规则表里没有的是删掉或规则文件重置后的孤儿，撤掉
     * - [holdLate] 留着晚到的那条不动，调用方须接着跑 [patrol]：压着的闹钟常随进程启动一起放出来
     */
    fun rescheduleAll(strategies: List<ScheduleStrategy>, holdLate: Boolean = false) {
        val now = System.currentTimeMillis()
        val grace = missedGraceMs()
        strategies.forEach { strategy ->
            if (!strategy.enabled) {
                cancel(strategy.id)
                return@forEach
            }
            synchronized(ledgerLock) {
                val delivered = lastDelivered(strategy.id)
                val retry = pendingRetry(strategy.id)
                if (retry != null && retry.isResumable(delivered, now)) {
                    settleParked(strategy.id, now)
                    register(strategy.id, retry.scheduledTimeMs, retry.resumeAt(now), retry.retryCount)
                    Timber.i("Strategy %s keeps pending retry #%d", strategy.id, retry.retryCount)
                } else if (holdLate && isLate(strategy.id, now, grace)) {
                    Timber.i("Strategy %s has a late trigger, leaving its alarm to the patrol", strategy.id)
                } else {
                    cancelSlot(strategy.id)
                    scheduleNext(strategy, resyncAfterEpochMs(delivered, now))
                }
            }
        }
        synchronized(ledgerLock) {
            val known = strategies.mapTo(HashSet()) { it.id }
            ledgerStrategyIds().filterNot { it in known }.forEach { orphan ->
                Timber.w("Strategy %s no longer exists; cancelling its alarm", orphan)
                forget(orphan)
            }
            if (hasPendingMissedLocked()) _missedQueued.tryEmit(Unit)
            ScheduleTriggerClaim.prune(context, known)
        }
        onReconcileJobSync(strategies.any { it.enabled })
        _rescheduleCount.update { it + 1 }
    }

    /**
     * 重复送达的那一发不再起服务，续排补在这里，否则链断在这一环
     *
     * 时间往回拨后重存规则就会这样。守护进程先到的那种多半已经续上，挂着重试或更晚的触发点就不动
     */
    fun resumeChain(strategy: ScheduleStrategy, deliveredMs: Long) {
        synchronized(ledgerLock) {
            if (pendingRetry(strategy.id) != null) return
            if (ledger.getLong(ARMED_PREFIX + strategy.id, 0L) > deliveredMs) return
            scheduleNext(strategy, deliveredMs)
        }
    }

    /**
     * 巡检入口
     *
     * 被省电压住的闹钟常在这些时刻一起放出来，马上判会抢在广播前把它撤掉、误报成漏触发。
     * 有过了宽限还没到的就先等 [LATE_DELIVERY_WAIT_MS]；[strategies] 等完再取，期间规则可能改过
     */
    suspend fun patrol(strategies: () -> List<ScheduleStrategy>): Int {
        if (hasLateTrigger(strategies())) delay(LATE_DELIVERY_WAIT_MS)
        return reconcile(strategies())
    }

    private fun hasLateTrigger(strategies: List<ScheduleStrategy>): Boolean = synchronized(ledgerLock) {
        val now = System.currentTimeMillis()
        val grace = missedGraceMs()
        strategies.any { it.enabled && isLate(it.id, now, grace) }
    }

    /** 过了宽限但还可能送达；之后重启过的不算，闹钟已被系统清掉 */
    private fun isLate(strategyId: String, nowMs: Long, graceMs: Long): Boolean {
        val armed = ledger.getLong(ARMED_PREFIX + strategyId, 0L)
        val fired = ledger.getLong(FIRED_PREFIX + strategyId, 0L)
        return isMissed(armed, fired, nowMs, graceMs) && !rebootedSince(armed, nowMs)
    }

    /**
     * 无害增量自愈巡检，生产路径走 [patrol]：只修未挂载、过期未触发、已触发未续排或 PendingIntent 丢失的启用策略
     * 正常待触发、挂着可续重试且闹钟仍在、以及 [missedGraceMs] 宽限期内的延迟闹钟保持不动，避免误杀在途触发
     */
    internal fun reconcile(strategies: List<ScheduleStrategy>): Int {
        val now = System.currentTimeMillis()
        val grace = missedGraceMs()
        var repaired = 0
        strategies.forEach { strategy ->
            synchronized(ledgerLock) {
                if (!strategy.enabled) {
                    if (ledger.contains(ARMED_PREFIX + strategy.id) ||
                        ledger.contains(PARKED_PREFIX + strategy.id) ||
                        ledger.contains(REPLACED_PREFIX + strategy.id) ||
                        ledger.contains(RETRY_PREFIX + strategy.id)
                    ) {
                        cancel(strategy.id)
                    }
                    return@forEach
                }
                settleParked(strategy.id, now)
                val delivered = lastDelivered(strategy.id)
                val retry = pendingRetry(strategy.id)
                if (retry != null && retry.isResumable(delivered, now)) {
                    // 外壳重试与正常闹钟共用单槽位：闹钟还在就不动，被系统清了再按原重试恢复
                    if (!hasPendingTrigger(strategy.id)) {
                        Timber.i(
                            "Schedule reconcile restores pending retry #%d for strategy %s",
                            retry.retryCount,
                            strategy.id,
                        )
                        if (register(strategy.id, retry.scheduledTimeMs, retry.resumeAt(now), retry.retryCount)) {
                            repaired++
                        }
                    }
                    return@forEach
                }
                val armedMs = ledger.getLong(ARMED_PREFIX + strategy.id, 0L)
                val firedMs = ledger.getLong(FIRED_PREFIX + strategy.id, 0L)
                val hasPending = armedMs > now && hasPendingTrigger(strategy.id)
                if (reconcileAction(armedMs, firedMs, now, hasPending, grace) == ReconcileAction.REPAIR) {
                    Timber.i(
                        "Schedule reconcile repairs strategy %s (armed=%d, fired=%d, now=%d, hasPending=%s)",
                        strategy.id,
                        armedMs,
                        firedMs,
                        now,
                        hasPending,
                    )
                    cancelSlot(strategy.id)
                    val afterMs = resyncAfterEpochMs(maxOf(delivered ?: 0L, firedMs).takeIf { it > 0L }, now)
                    if (scheduleNext(strategy, afterMs)) {
                        repaired++
                    }
                }
            }
        }
        synchronized(ledgerLock) {
            val known = strategies.mapTo(HashSet()) { it.id }
            ledgerStrategyIds().filterNot { it in known }.forEach { orphan ->
                Timber.w("Strategy %s no longer exists; cancelling its alarm", orphan)
                forget(orphan)
            }
            if (hasPendingMissedLocked()) _missedQueued.tryEmit(Unit)
            ScheduleTriggerClaim.prune(context, known)
        }
        onReconcileJobSync(strategies.any { it.enabled })
        _rescheduleCount.update { it + 1 }
        return repaired
    }

    private fun hasPendingTrigger(strategyId: String): Boolean = pendingTrigger(strategyId) != null

    private fun pendingTrigger(strategyId: String): PendingIntent? {
        val intent = Intent(ACTION_SCHEDULE_TRIGGER).apply {
            setClassName(context, ScheduleReceiver::class.java.name)
        }
        return PendingIntent.getBroadcast(
            context,
            requestCode(strategyId),
            intent,
            PendingIntent.FLAG_NO_CREATE or PendingIntent.FLAG_IMMUTABLE,
        )
    }

    fun computeNextTrigger(strategy: ScheduleStrategy, afterEpochMs: Long = 0L): ZonedDateTime? =
        nextTriggerOf(strategy, systemNow(), afterEpochMs)

    private fun lastDelivered(strategyId: String): Long? =
        ledger.getLong(DELIVERED_PREFIX + strategyId, 0L).takeIf { it > 0L }

    private fun pendingRetry(strategyId: String): PendingRetry? =
        PendingRetry.decode(ledger.getString(RETRY_PREFIX + strategyId, null))

    private fun clearPendingRetry(strategyId: String) {
        if (ledger.contains(RETRY_PREFIX + strategyId)) {
            ledger.edit { remove(RETRY_PREFIX + strategyId) }
        }
    }

    private fun settleParked(strategyId: String, nowMs: Long) {
        synchronized(settleLock) {
            if (!ledger.contains(PARKED_PREFIX + strategyId) && !ledger.contains(REPLACED_PREFIX + strategyId)) return
            ledger.edit(commit = true) { settleParked(ledger, strategyId, nowMs, missedGraceMs()) }
        }
    }

    private fun ledgerStrategyIds(): Set<String> =
        ledger.all.keys.mapNotNullTo(HashSet()) { key ->
            when {
                key.startsWith(DELIVERED_PREFIX) -> key.removePrefix(DELIVERED_PREFIX)
                key.startsWith(RETRY_PREFIX) -> key.removePrefix(RETRY_PREFIX)
                key.startsWith(ARMED_PREFIX) -> key.removePrefix(ARMED_PREFIX)
                key.startsWith(PARKED_PREFIX) -> key.removePrefix(PARKED_PREFIX)
                key.startsWith(REPLACED_PREFIX) -> key.removePrefix(REPLACED_PREFIX)
                key.startsWith(FIRED_PREFIX) -> key.removePrefix(FIRED_PREFIX)
                else -> null
            }
        }

    private fun buildTriggerIntent(
        strategyId: String,
        scheduledTimeMs: Long,
        retryCount: Int = 0,
    ): PendingIntent {
        val intent = Intent(ACTION_SCHEDULE_TRIGGER).apply {
            setClassName(context, ScheduleReceiver::class.java.name)
            putExtra(EXTRA_STRATEGY_ID, strategyId)
            putExtra(EXTRA_SCHEDULED_TIME, scheduledTimeMs)
            putExtra(EXTRA_RETRY_COUNT, retryCount)
        }
        return PendingIntent.getBroadcast(
            context,
            requestCode(strategyId),
            intent,
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )
    }

    /** PendingIntent 只按 requestCode + Intent 过滤器区分，extras 不参与——同一策略必须落同一个码 */
    private fun requestCode(strategyId: String): Int = strategyId.hashCode() and 0x7FFFFFFF

    companion object {
        /** 跟 applicationId 走：分包出去的两个包装同一台设备时，同名 action 会让闹钟广播串到对方 */
        const val ACTION_SCHEDULE_TRIGGER = BuildConfig.APPLICATION_ID + ".SCHEDULE_TRIGGER"
        const val EXTRA_STRATEGY_ID = "strategy_id"
        const val EXTRA_SCHEDULED_TIME = "scheduled_time"
        const val EXTRA_RETRY_COUNT = "retry_count"
        const val MAX_RETRY_COUNT = 3
        const val RETRY_DELAY_MS = 60_000L

        /** 慢速接链那一发的 retryCount；超出快速重试的计数段，收到它就知道只接链不跑 */
        const val RECONNECT_RETRY_COUNT = MAX_RETRY_COUNT + 1
        const val RECONNECT_DELAY_MS = 15 * 60_000L

        /** 重排时还接回挂着的重试的时限，按原定时刻算 */
        const val RETRY_RESUME_WINDOW_MS = 60 * 60_000L

        /** 盖过重试（3 × 60 秒）和冷启动的投递延迟 */
        const val MISSED_GRACE_MS = 10 * 60_000L

        /** 压着的闹钟放出来到 [markFired] 落盘的余量 */
        const val LATE_DELIVERY_WAIT_MS = 10_000L

        /** 守护进程补触发得更晚，等它的窗口过完再判漏；本次开机还没推过计划时它不在，不等 */
        fun missedGraceMs(daemonEnabled: Boolean): Long =
            if (daemonEnabled) ScheduleWakePlan.MAX_CATCHUP_MS else MISSED_GRACE_MS

        private fun missedGraceMs(context: Context): Long = missedGraceMs(
            ScheduleDaemonEntry.isEnabled(context) && ScheduleDaemonEntry.planSyncedThisBoot(context) != false,
        )

        /** 挂上的触发点过了宽限、闹钟还没到过它，就是被漏掉了 */
        fun isMissed(armedMs: Long, firedMs: Long, nowMs: Long, graceMs: Long): Boolean =
            armedMs > 0L && armedMs + graceMs < nowMs && firedMs < armedMs

        // 独立于 ledgerLock：[ScheduleTriggerClaim] 持自己的锁进来，账本那边持 ledgerLock 时又会回调它，
        // 共用一把就是互相等；持这把锁时不许再调出去
        private val settleLock = Any()

        /** 认领时也走这里，可能早于 Application.onCreate，不依赖 Koin */
        fun markFired(context: Context, strategyId: String, scheduledTimeMs: Long) {
            if (scheduledTimeMs <= 0L) return
            val ledger = context.getSharedPreferences(LEDGER_NAME, Context.MODE_PRIVATE)
            synchronized(settleLock) {
                ledger.edit(commit = true) {
                    settleParked(ledger, strategyId, System.currentTimeMillis(), missedGraceMs(context), firingMs = scheduledTimeMs)
                    remove("$MISSED_PREFIX$strategyId$MISSED_SEP$scheduledTimeMs")
                    putLong(FIRED_PREFIX + strategyId, scheduledTimeMs)
                }
            }
        }

        fun firedAt(context: Context, strategyId: String): Long =
            context.getSharedPreferences(LEDGER_NAME, Context.MODE_PRIVATE).getLong(FIRED_PREFIX + strategyId, 0L)

        /** 认领了却没把服务拉起来：退回认领前，迟到的闹钟仍可补上，都没到就照常记漏触发 */
        fun undoFired(context: Context, strategyId: String, scheduledTimeMs: Long, previousFiredMs: Long) {
            val ledger = context.getSharedPreferences(LEDGER_NAME, Context.MODE_PRIVATE)
            synchronized(settleLock) {
                if (ledger.getLong(FIRED_PREFIX + strategyId, 0L) != scheduledTimeMs) return
                ledger.edit(commit = true) {
                    if (previousFiredMs > 0L) putLong(FIRED_PREFIX + strategyId, previousFiredMs)
                    else remove(FIRED_PREFIX + strategyId)
                    // 已被下一环换下的，认领时从 parked: 里划掉了，放回去
                    if (ledger.getLong(ARMED_PREFIX + strategyId, 0L) != scheduledTimeMs) {
                        val key = PARKED_PREFIX + strategyId
                        putTriggerTimes(key, ledger.triggerTimes(key) + scheduledTimeMs)
                    }
                }
            }
        }

        private fun rebootedSince(timeMs: Long, nowMs: Long): Boolean = nowMs - SystemClock.elapsedRealtime() > timeMs

        /** 旧账本每条策略只存一个 Long。多时刻用集合，读取旧数据后随下次变更迁移。 */
        private fun SharedPreferences.triggerTimes(key: String): Set<Long> {
            if (!contains(key)) return emptySet()
            return when (val value = all[key]) {
                is Long -> setOf(value)
                is Set<*> -> value.mapNotNullTo(mutableSetOf()) { (it as? String)?.toLongOrNull() }
                else -> emptySet()
            }
        }

        private fun SharedPreferences.Editor.putTriggerTimes(key: String, times: Set<Long>) {
            if (times.isEmpty()) remove(key) else putStringSet(key, times.mapTo(mutableSetOf()) { it.toString() })
        }

        /** 只消去确切到达的时刻。与换槽或认领同一笔提交，避免进程退出时丢掉已判漏的记录。 */
        private fun SharedPreferences.Editor.settleParked(
            ledger: SharedPreferences,
            strategyId: String,
            nowMs: Long,
            graceMs: Long,
            firingMs: Long = 0L,
            displaced: Long? = null,
        ) {
            val parked = ledger.triggerTimes(PARKED_PREFIX + strategyId)
            val replaced = ledger.triggerTimes(REPLACED_PREFIX + strategyId)
            if (parked.isEmpty() && replaced.isEmpty() && displaced == null) return
            val fired = ledger.getLong(FIRED_PREFIX + strategyId, 0L)
            val pending = parked.toMutableSet()
            if (displaced != null) pending.add(displaced)
            pending.remove(firingMs)
            pending.remove(fired)
            val missed = pending.filterTo(mutableSetOf()) { it + graceMs < nowMs }
            for (time in missed) {
                val rebooted = rebootedSince(time, nowMs)
                Timber.w("Strategy %s missed its trigger at %d, rebooted since: %s", strategyId, time, rebooted)
                putBoolean("$MISSED_PREFIX$strategyId$MISSED_SEP$time", rebooted)
            }
            pending.removeAll(missed)
            if (pending != parked) putTriggerTimes(PARKED_PREFIX + strategyId, pending)

            // 已报漏的时刻只在守护进程还来得及补跑时保留。
            val catchup = (replaced + missed).filterTo(mutableSetOf()) {
                it != firingMs && it != fired && it > nowMs - ScheduleWakePlan.MAX_CATCHUP_MS
            }
            if (catchup != replaced) putTriggerTimes(REPLACED_PREFIX + strategyId, catchup)
        }

        /** 校验该时刻是否仍匹配当前策略排期（过滤守护进程持有的过期旧计划） */
        fun isTriggerTime(
            strategy: ScheduleStrategy,
            timeMs: Long,
            zone: ZoneId = ZoneId.systemDefault(),
        ): Boolean = when (strategy.scheduleType) {
            ScheduleType.FIXED_TIME -> {
                val date = Instant.ofEpochMilli(timeMs).atZone(zone).toLocalDate()
                date.dayOfWeek in strategy.daysOfWeek && strategy.executionTimes.any {
                    ZonedDateTime.of(date, it, zone).toInstant().toEpochMilli() == timeMs
                }
            }

            ScheduleType.INTERVAL -> {
                val start = strategy.startTimeMs
                val intervalMs = ((strategy.intervalDays ?: 0) * 24L + (strategy.intervalHours ?: 0)) * 3_600_000L
                start != null && intervalMs > 0L && timeMs >= start && (timeMs - start) % intervalMs == 0L
            }
        }

        internal fun reconcileAction(
            armedMs: Long,
            firedMs: Long,
            nowMs: Long,
            hasPendingIntent: Boolean,
            graceMs: Long,
        ): ReconcileAction = when {
            armedMs <= 0L -> ReconcileAction.REPAIR
            isMissed(armedMs, firedMs, nowMs, graceMs) -> ReconcileAction.REPAIR
            armedMs <= nowMs && firedMs >= armedMs -> ReconcileAction.REPAIR
            armedMs > nowMs && !hasPendingIntent -> ReconcileAction.REPAIR
            else -> ReconcileAction.KEEP
        }

        private const val LEDGER_NAME = "schedule_alarm_ledger"
        private const val DELIVERED_PREFIX = "delivered:"
        private const val RETRY_PREFIX = "retry:"
        private const val ARMED_PREFIX = "armed:"
        private const val PARKED_PREFIX = "parked:"
        private const val FIRED_PREFIX = "fired:"

        /** 已记漏触发且还在补跑窗口内的旧触发点，只留给守护进程补触发 */
        private const val REPLACED_PREFIX = "replaced:"

        /** 漏触发队列，"missed:<id>@<原定时刻>" → 是否重启过 */
        private const val MISSED_PREFIX = "missed:"
        private const val MISSED_SEP = '@'
    }
}

/** 挂着的一发重试；落盘是为了整批重排时能原样接回 */
internal data class PendingRetry(
    val scheduledTimeMs: Long,
    val retryCount: Int,
    val triggerMs: Long,
) {
    /**
     * 整批重排时还该不该接回
     *
     * - 慢速接链那一档不接：能重排说明规则已读出，正常的下一环就是它要接的
     * - 这一次已经投递过的不接：重试的对象已经跑了
     * - 原定时刻过去太久的不接：关机几小时后开机补跑旧的一次，与系统丢掉错过的闹钟同一口径
     */
    fun isResumable(lastDeliveredMs: Long?, nowMs: Long): Boolean =
        retryCount in 1..ScheduleAlarmManager.MAX_RETRY_COUNT &&
            (lastDeliveredMs == null || scheduledTimeMs > lastDeliveredMs) &&
            nowMs - scheduledTimeMs <= ScheduleAlarmManager.RETRY_RESUME_WINDOW_MS

    /**
     * 还没到点就按原来的投递时刻，时钟往回拨了也不拖过一个重试间隔
     *
     * 已过点的不立即补：多半是这一发正在投递、拉起了本进程才触发的重排，再隔一个间隔，
     * 让那次投递先把槽位换成它自己的下一环
     */
    fun resumeAt(nowMs: Long): Long {
        val latest = nowMs + ScheduleAlarmManager.RETRY_DELAY_MS
        return if (triggerMs > nowMs) minOf(triggerMs, latest) else latest
    }

    fun encode(): String = "$scheduledTimeMs,$retryCount,$triggerMs"

    companion object {
        fun decode(raw: String?): PendingRetry? {
            val parts = raw?.split(',')?.takeIf { it.size == 3 } ?: return null
            return PendingRetry(
                scheduledTimeMs = parts[0].toLongOrNull() ?: return null,
                retryCount = parts[1].toIntOrNull() ?: return null,
                triggerMs = parts[2].toLongOrNull() ?: return null,
            )
        }
    }
}
