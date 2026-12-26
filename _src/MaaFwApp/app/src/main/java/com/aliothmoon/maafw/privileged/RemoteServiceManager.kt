package com.aliothmoon.maafw.privileged
import com.aliothmoon.maafw.MaaDispatchers

import android.content.Context
import android.os.IBinder
import android.os.Process
import android.os.SystemClock
import android.util.Log
import com.aliothmoon.maafw.RemoteService
import com.aliothmoon.maafw.constant.AppPaths
import com.aliothmoon.maafw.domain.RemoteBackend
import com.aliothmoon.maafw.log.LogCatalog
import com.aliothmoon.maafw.log.NativeLogLib
import com.aliothmoon.maafw.remote.RemoteRuntimePaths
import com.aliothmoon.maafw.root.RootServiceBootstrapRegistry
import com.aliothmoon.maafw.root.userIdOf
import java.io.File
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.TimeoutCancellationException
import kotlinx.coroutines.async
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeout
import kotlinx.coroutines.withTimeoutOrNull
import timber.log.Timber
import java.util.concurrent.TimeoutException
import java.util.concurrent.atomic.AtomicInteger
import java.util.concurrent.atomic.AtomicReference
import kotlin.time.Duration.Companion.milliseconds

/**
 * binder 阻塞取消不掉：超时只是不再等，交给 [onStuck] 善后
 * 判卡在 [scope] 里进行，调用方中途取消也照样善后，此时结果交给 [onAbandoned]
 */
internal suspend fun <R, E : Throwable> awaitOrAbandon(
    scope: CoroutineScope,
    timeoutMs: Long,
    block: () -> R,
    onAbandoned: (E) -> Unit,
    onStuck: suspend () -> E,
): R {
    val pending = scope.async { block() }
    val verdict = scope.async {
        if (withTimeoutOrNull(timeoutMs.milliseconds) { pending.join() } == null) onStuck() else null
    }
    val stuck = try {
        verdict.await()
    } catch (e: CancellationException) {
        scope.launch { runCatching { verdict.await()?.let(onAbandoned) } }
        throw e
    }
    if (stuck != null) throw stuck
    return pending.await()
}

object RemoteServiceManager : PrivilegedServicePort {

    sealed class ServiceState {
        data object Disconnected : ServiceState()
        data object Connecting : ServiceState()
        data object Died : ServiceState()
        data class Connected(val service: RemoteService) : ServiceState()
        data class Error(val exception: Throwable) : ServiceState()
    }

    // 纯兜底：连接器自带超时先行归因，此处按其最坏时长再放余量
    private const val CONNECT_TIMEOUT_GRACE_MS = 2_000L

    /** 连上后这么快就死算「起来就崩」，连续 [MAX_QUICK_DEATHS] 次停止自动重连 */
    private const val QUICK_DEATH_MS = 10_000L
    private const val MAX_QUICK_DEATHS = 3

    // 调用方默认等待须晚于兜底：先于连接器超时就只剩裸超时，launcher 日志尾部等根因全被截胡
    private const val CALLER_WAIT_MARGIN_MS = 1_000L

    private const val DUMP_TIMEOUT_MS = 3_000L

    // 状态迁移（boundBackend / currentBinder / _state）统一在此锁内完成
    private val lock = Any()

    private val currentBinder = AtomicReference<IBinder>()
    private var currentDeathRecipient: BindingDeathRecipient? = null // guarded by lock
    private val _state = MutableStateFlow<ServiceState>(ServiceState.Disconnected)

    private val timeoutScope = CoroutineScope(MaaDispatchers.Default + SupervisorJob())

    // 卡住的调用挂在这，不拖住调用方
    private val callScope = CoroutineScope(MaaDispatchers.IO + SupervisorJob())
    private val connectAttempt = AtomicInteger(0)

    private val connectors: Map<RemoteBackend, RemoteServiceConnectorBackend> = mapOf(
        RemoteBackend.SHIZUKU to ShizukuProcessServiceConnector,
        RemoteBackend.ROOT to RootRemoteServiceConnector
    )

    @Volatile
    private var boundBackend: RemoteBackend? = null

    @Volatile
    private var appContextRef: Context? = null

    @Volatile
    private var backendProviderRef: (() -> RemoteBackend)? = null

    @Volatile
    private var remoteLabFlagsProviderRef: (() -> Set<String>)? = null

    // 拉起进程时的身份（uid），guarded by lock
    private var boundIdentity: Int? = null

    /**
     * 对外只给不带 binder 的投影：[ServiceState.Connected] 揣着 [RemoteService]，
     * 漏出这一层就等于把 IPC 句柄发给了 UI
     */
    override val serviceState: StateFlow<PrivilegedServiceState> = _state
        .map { it.toPrivilegedServiceState() }
        .stateIn(timeoutScope, SharingStarted.Eagerly, PrivilegedServiceState.Disconnected)

    override val currentBackend: RemoteBackend? get() = boundBackend

    // 携带绑定时的 binder，迟到的死亡通知靠身份比对丢弃
    private class BindingDeathRecipient(val binder: IBinder) : IBinder.DeathRecipient {
        override fun binderDied() = onBinderDied(this)
    }

    private val connectorCallbacks = object : RemoteServiceConnectorBackend.Callbacks {
        override fun onConnected(backend: RemoteBackend, binder: IBinder) {
            // 先于 Connected 发布前把特权侧实验开关送达，避免首轮操作读到空集合
            remoteLabFlagsProviderRef?.let { provider ->
                runCatching {
                    RemoteService.Stub.asInterface(binder).setLabFlags(provider().toTypedArray())
                }.onFailure { Timber.w(it, "handshake setLabFlags failed") }
            }
            val service: RemoteService
            synchronized(lock) {
                if (boundBackend != backend) {
                    ServiceBootLogger.event("CB_ON_CONNECTED_STALE", "backend=$backend bound=$boundBackend")
                    Timber.w("Ignoring stale %s connection", backend)
                    // 没人认领的进程不收就成了孤儿
                    runCatching { RemoteService.Stub.asInterface(binder).destroy() }
                    return
                }
                ServiceBootLogger.event("CB_ON_CONNECTED", "backend=$backend")
                clearCurrentBinderLocked()
                val recipient = BindingDeathRecipient(binder)
                try {
                    binder.linkToDeath(recipient, 0)
                } catch (e: Exception) {
                    // binder 送达时已死亡
                    ServiceBootLogger.event("CB_ON_CONNECTED_DEAD", "backend=$backend ${e.message}")
                    Timber.e(e, "RemoteService binder dead on arrival: %s", backend)
                    RootServiceBootstrapRegistry.closeHandshakeFdsForBinder(binder)
                    boundBackend = null
                    _state.value = ServiceState.Error(e)
                    return
                }
                currentBinder.set(binder)
                currentDeathRecipient = recipient
                service = RemoteService.Stub.asInterface(binder)
                _state.value = ServiceState.Connected(service)
                connectedAtMs = SystemClock.elapsedRealtime()
                ServiceBootLogger.event("BINDER_CONNECTED", "backend=$backend linkToDeath ok")
            }
            runCatching { service.heartbeat(Process.myPid()) }
                .onFailure { Timber.w(it, "heartbeat failed") }
            ServiceBootLogger.syncFromRemoteAsync(service)
        }

        override fun onDisconnected(backend: RemoteBackend) {
            synchronized(lock) {
                if (boundBackend != backend) {
                    return
                }
                ServiceBootLogger.event("CB_ON_DISCONNECTED", "backend=$backend")
                Timber.i("RemoteService disconnected: %s", backend)
                // 被动断开由服务进程死亡触发，Connected 态下收敛为 Died 保证终态确定
                val wasConnected = _state.value is ServiceState.Connected
                clearCurrentBinderLocked()?.let { RootServiceBootstrapRegistry.closeHandshakeFdsForBinder(it) }
                boundBackend = null
                if (wasConnected) {
                    noteDeathLocked(backend)
                    ServiceBootLogger.event("STATE_DIED")
                    _state.value = ServiceState.Died
                } else {
                    ServiceBootLogger.event("STATE_DISCONNECTED")
                    _state.value = ServiceState.Disconnected
                }
            }
        }

        override fun onError(backend: RemoteBackend, throwable: Throwable) {
            synchronized(lock) {
                if (boundBackend != backend) {
                    return
                }
                ServiceBootLogger.event("CB_ON_ERROR", "backend=$backend ${throwable.javaClass.simpleName}: ${throwable.message}")
                Timber.e(throwable, "RemoteService connection failed: %s", backend)
                clearCurrentBinderLocked()
                boundBackend = null
                _state.value = ServiceState.Error(throwable)
            }
        }
    }

    fun initialize(
        context: Context,
        backendProvider: () -> RemoteBackend,
        autoConnect: AutoConnectGate,
        debugModeProvider: () -> Boolean = { false },
        remoteLabFlagsProvider: () -> Set<String> = { emptySet() },
    ) {
        appContextRef = context.applicationContext
        backendProviderRef = backendProvider
        remoteLabFlagsProviderRef = remoteLabFlagsProvider
        ServiceBootLogger.init()
        ShizukuManager.initSui(context.packageName)
        RemoteAccessCoordinator.initialize(backendProvider, autoConnect)
        initializeConnectors(context)
        // 提权进程是 shell 域，写不了 App 内部文件，日志环直接放外置 debug/logcat/remote
        val remoteLogDir = File(AppPaths.DEBUG_DIR, LogCatalog.REMOTE.dir)
        RootServiceBootstrapRegistry.setRemoteLogProvider {
            runCatching {
                val fds = LogCatalog.REMOTE.openAppend(remoteLogDir)
                RootServiceBootstrapRegistry.RemoteLogHandshake(
                    fds = fds,
                    maxSegmentBytes = LogCatalog.REMOTE.segmentBytes,
                    minPriority = if (debugModeProvider()) Log.VERBOSE else Log.WARN,
                    tzOffsetSec = NativeLogLib.currentTzOffsetSeconds(),
                )
            }.onFailure { Timber.w(it, "open remote log ring fds failed") }.getOrNull()
        }
        RootServiceBootstrapRegistry.setRemoteLogLevelProvider { if (debugModeProvider()) Log.VERBOSE else Log.WARN }
    }

    /** 连接器只要 applicationContext；PermissionManager 构造期「已授权即 bind」早于 [initialize]，须先注入 */
    fun initializeConnectors(context: Context) {
        appContextRef = context.applicationContext
        RootRemoteServiceConnector.initialize(context)
        ShizukuProcessServiceConnector.initialize(context)
    }

    /** 特权服务没连上时经当前后端的 spawner 读暂存目录里的日志尾部，刚崩完来导日志多半是这个状态 */
    fun readRuntimeLogTailsFallback(extraNames: List<String>, maxBytes: Int = 65_536): Map<String, String> = runCatching {
        val backend = backendProviderRef?.invoke() ?: return@runCatching emptyMap()
        val pkg = appContextRef?.packageName ?: return@runCatching emptyMap()
        val spawner = when (backend) {
            RemoteBackend.SHIZUKU -> ShizukuSpawner
            RemoteBackend.ROOT -> SuSpawner
        }
        val userId = userIdOf(Process.myUid())
        buildMap {
            for (name in listOf(RemoteRuntimePaths.launchLogName(backend)) + extraNames) {
                val file = RemoteRuntimePaths.bootLogFile(name, pkg, userId)
                spawner.readFileTail(file.path, maxBytes)?.let { put(name, it) }
            }
        }
    }.getOrDefault(emptyMap())

    /** 谁发起的连接，排查反复重连 */
    private fun bindCaller(): String = Throwable().stackTrace
        .firstOrNull {
            it.className.substringBefore('$') != RemoteServiceManager::class.java.name &&
                !it.className.startsWith("kotlin")
        }
        ?.let { "${it.className.substringAfterLast('.')}.${it.methodName}:${it.lineNumber}" }
        ?: "?"

    private fun onBinderDied(recipient: BindingDeathRecipient) {
        synchronized(lock) {
            if (currentBinder.get() !== recipient.binder) {
                ServiceBootLogger.event("BINDER_DIED_STALE")
                return
            }
            ServiceBootLogger.event("BINDER_DIED")
            Timber.w("RemoteService binder died")
            clearCurrentBinderLocked()
            RootServiceBootstrapRegistry.closeHandshakeFdsForBinder(recipient.binder)
            val diedBackend = boundBackend
            boundBackend = null
            noteDeathLocked(diedBackend)
            ServiceBootLogger.event("STATE_DIED")
            _state.value = ServiceState.Died
        }
    }

    private var connectedAtMs = 0L
    private var quickDeaths = 0
    private var quickDeathBackend: RemoteBackend? = null

    private fun noteDeathLocked(backend: RemoteBackend?) {
        quickDeaths = if (SystemClock.elapsedRealtime() - connectedAtMs < QUICK_DEATH_MS) quickDeaths + 1 else 0
        quickDeathBackend = backend
    }

    private fun clearCurrentBinderLocked(): IBinder? {
        val binder = currentBinder.getAndSet(null)
        val recipient = currentDeathRecipient
        currentDeathRecipient = null
        if (binder != null && recipient != null) {
            runCatching {
                binder.unlinkToDeath(recipient, 0)
            }.onFailure {
                Timber.w(it, "unlinkToDeath failed")
            }
        }
        return binder
    }

    /** [force] 为用户手动重连：清掉「起来就崩」的计数再试 */
    override fun bind(force: Boolean) {
        val access = RemoteAccessCoordinator.refresh()
        val backend = access.configuredBackend
        synchronized(lock) {
            // 熔断只针对出事的那个后端，换了后端或手动重连重新计数
            if (force || backend != quickDeathBackend) {
                quickDeaths = 0
            } else if (quickDeaths >= MAX_QUICK_DEATHS) {
                ServiceBootLogger.event("BIND_REFUSED", "quickDeaths=$quickDeaths caller=${bindCaller()}")
                Timber.e("Elevated service died right after connecting %d times, auto reconnect stopped", quickDeaths)
                _state.value = ServiceState.Error(
                    IllegalStateException("elevated service exited right after connecting $quickDeaths times in a row"),
                )
                return
            }
        }
        if (!access.isGranted(backend)) {
            synchronized(lock) {
                // Shizuku 只负责拉起，运行中的服务有自己的 binder 和死亡监听。
                if (backend == RemoteBackend.SHIZUKU && !access.shizukuAvailable &&
                    boundBackend == backend && _state.value is ServiceState.Connected &&
                    currentBinder.get()?.isBinderAlive == true
                ) return
                val exception = RemoteAccessException(backend, access.failureOf(backend))
                ServiceBootLogger.event("BIND_DENIED", "backend=$backend ${exception.failure}")
                Timber.w(exception)
                // 已起的进程不收掉就成了孤儿，之后的死亡还会回写状态
                unbindLocked()
                _state.value = ServiceState.Error(exception)
            }
            return
        }

        val identity = spawnIdentity(backend)
        val attempt: Int
        synchronized(lock) {
            if (_state.value is ServiceState.Connecting && boundBackend == backend) {
                ServiceBootLogger.event("BIND_SKIP", "already connecting backend=$backend")
                return
            }
            // Shizuku / su 重启不影响已经拉起的进程；授权一恢复就重绑会把在跑的那一轮打断。
            // 身份变了（adb 起的 Shizuku 换成 root 起的）才重起，旧进程的权限不对
            if (_state.value is ServiceState.Connected && boundBackend == backend &&
                currentBinder.get()?.isBinderAlive == true &&
                (identity == null || identity == boundIdentity)
            ) {
                ServiceBootLogger.event("BIND_SKIP", "already connected backend=$backend uid=$identity")
                Timber.i("Keep connected %s service (uid=%d)", backend, identity)
                return
            }

            if (boundBackend != null) {
                Timber.i("Unbinding old service before binding new one")
                unbindLocked()
            }

            boundBackend = backend
            boundIdentity = identity
            attempt = connectAttempt.incrementAndGet()
            ServiceBootLogger.event("BIND", "backend=$backend attempt=$attempt caller=${bindCaller()}")
            _state.value = ServiceState.Connecting
            ServiceBootLogger.event("CONNECTING", "backend=$backend attempt=$attempt")
            connectors.getValue(backend).connect(connectorCallbacks)
        }
        startConnectTimeout(attempt, backend)
    }

    private fun spawnIdentity(backend: RemoteBackend): Int? = when (backend) {
        RemoteBackend.SHIZUKU -> ShizukuManager.serverUid()
        RemoteBackend.ROOT -> 0
    }

    private fun startConnectTimeout(attempt: Int, backend: RemoteBackend) {
        val timeoutMs = fallbackTimeoutMs(backend)
        timeoutScope.launch {
            delay(timeoutMs)
            synchronized(lock) {
                if (connectAttempt.get() != attempt ||
                    _state.value !is ServiceState.Connecting ||
                    boundBackend != backend
                ) {
                    return@launch
                }
                ServiceBootLogger.event(
                    "CONNECT_TIMEOUT",
                    "still CONNECTING after ${timeoutMs}ms (backend=$backend attempt=$attempt) — service process likely failed to start or did not return binder, see ${RemoteRuntimePaths.launchLogName(backend)}"
                )
                runCatching {
                    connectors.getValue(backend).disconnect(currentBinder.get())
                }.onFailure {
                    Timber.w(it, "disconnect after connect timeout failed")
                }
                clearCurrentBinderLocked()
                boundBackend = null
                _state.value = ServiceState.Error(
                    TimeoutException("connect timeout after ${timeoutMs}ms (backend=$backend)")
                )
            }
        }
    }

    private fun fallbackTimeoutMs(backend: RemoteBackend): Long =
        connectors.getValue(backend).worstCaseConnectMs + CONNECT_TIMEOUT_GRACE_MS

    /** [timeoutMs] 为 null 时按当前后端推算默认等待 */
    private fun defaultWaitMs(backend: RemoteBackend): Long =
        fallbackTimeoutMs(backend) + CALLER_WAIT_MARGIN_MS

    private fun unbindLocked() {
        val backend = boundBackend ?: return
        connectors.getValue(backend).disconnect(currentBinder.get())
        clearCurrentBinderLocked()
        boundBackend = null
    }

    override fun unbind() {
        synchronized(lock) {
            if (_state.value == ServiceState.Disconnected && boundBackend == null) {
                return
            }
            unbindLocked()
            // 主动解绑不覆盖待消费的 Died 信号
            if (_state.value != ServiceState.Died) {
                ServiceBootLogger.event("STATE_DISCONNECTED")
                _state.value = ServiceState.Disconnected
            }
        }
    }

    private fun unbindIf(binder: IBinder) {
        synchronized(lock) {
            if (currentBinder.get() !== binder) return
            unbind()
        }
    }

    // 线程栈只进 service_bind_debug.log，不发 PI 作者的 Sentry。调用方走了就没人要这个结论，判卡时已经记过
    override suspend fun <R> callOrRestart(
        service: RemoteService,
        call: String,
        timeoutMs: Long,
        block: (RemoteService) -> R,
    ): R = awaitOrAbandon<R, RemoteCallStuckException>(callScope, timeoutMs, { block(service) }, onAbandoned = {}) {
        val dump = withTimeoutOrNull(DUMP_TIMEOUT_MS.milliseconds) {
            callScope.async { runCatching { service.dumpThreads() }.getOrNull() }.await()
        }
        ServiceBootLogger.event("CALL_STUCK", "call=$call after ${timeoutMs}ms" + dump?.let { "\n$it" }.orEmpty())
        Timber.e("Remote call %s stuck for %dms, restarting privileged process", call, timeoutMs)
        unbindIf(service.asBinder())
        RemoteCallStuckException(call, dump)
    }

    suspend fun getInstance(timeoutMs: Long? = null): RemoteService {
        serviceOrNull()?.let { return it }

        bind()
        val waitMs =
            timeoutMs ?: defaultWaitMs(boundBackend ?: RemoteAccessCoordinator.configuredBackend())
        return try {
            withTimeout(waitMs) {
                // 连接中进程就死了会落到 Disconnected，不能干等到超时
                _state.first { it !is ServiceState.Connecting }
                    .let { currentState ->
                        when (currentState) {
                            is ServiceState.Connected -> currentState.service
                            is ServiceState.Error -> throw currentState.exception
                            else -> throw IllegalStateException("elevated service exited while connecting: $currentState")
                        }
                    }
            }
        } catch (e: TimeoutCancellationException) {
            ServiceBootLogger.event("GET_INSTANCE_TIMEOUT", "after ${waitMs}ms state=${_state.value}")
            throw e
        }
    }

    override fun serviceOrNull(): RemoteService? {
        val current = _state.value
        return if (current is ServiceState.Connected) current.service else null
    }

    /** 当前已连接的后端；未连接返回 null */
    fun connectedBackendOrNull(): RemoteBackend? =
        if (_state.value is ServiceState.Connected) boundBackend else null


    // 整体切到 IO：授权刷新与 getInstance 里的 bind 都是同步 binder 调用，调用方忘了切就是 ANR
    override suspend fun <R> useService(action: suspend (RemoteService) -> R): R = withContext(MaaDispatchers.IO) {
        ensureAccess()?.let { throw RemoteAccessException(it.backend, it.failure) }
        val service = getInstance()
        action(service)
    }

    override suspend fun connect(): ServiceConnectResult = withContext(MaaDispatchers.IO) { connectOnIo() }

    private suspend fun connectOnIo(): ServiceConnectResult {
        ensureAccess()?.let { return it }
        val backend = boundBackend ?: RemoteAccessCoordinator.configuredBackend()
        return try {
            getInstance()
            ServiceConnectResult.Connected
        } catch (e: TimeoutCancellationException) {
            // 等连接超时与调用方自己的超时是同一个异常类型，外层取消了就别吞
            currentCoroutineContext().ensureActive()
            ServiceConnectResult.Failed(backend, e)
        } catch (e: CancellationException) {
            throw e
        } catch (e: Exception) {
            ServiceConnectResult.Failed(backend, e)
        }
    }

    /** 未授权先请求一次；就绪返回 null，并把绑定切到当前后端 */
    private suspend fun ensureAccess(): ServiceConnectResult.NotReady? {
        // 已连着当前后端就直接用：Shizuku / su 停了，它拉起的进程照样活着，停止与新一轮都还能走
        if (serviceOrNull() != null && boundBackend == RemoteAccessCoordinator.configuredBackend()) return null

        var accessState = RemoteAccessCoordinator.refresh()
        var backend = accessState.configuredBackend
        if (!accessState.isGranted(backend)) {
            val granted = RemoteAccessCoordinator.request(backend)
            accessState = RemoteAccessCoordinator.refresh()
            backend = accessState.configuredBackend
            if (!granted || !accessState.isGranted(backend)) {
                return ServiceConnectResult.NotReady(backend, accessState.failureOf(backend))
            }
        }

        if (boundBackend != null && boundBackend != backend) {
            Timber.i("Rebinding remote service from %s to %s", boundBackend, backend)
            unbind()
        }
        return null
    }
}

/** 只在未授权时有意义：没在跑也就谈不上授权，两者分开报 */
private fun RemoteAccessState.failureOf(backend: RemoteBackend): RemoteAccessFailure =
    if (isAvailable(backend)) RemoteAccessFailure.NOT_GRANTED else RemoteAccessFailure.UNAVAILABLE

private fun RemoteServiceManager.ServiceState.toPrivilegedServiceState() = when (this) {
    is RemoteServiceManager.ServiceState.Connected -> PrivilegedServiceState.Connected
    RemoteServiceManager.ServiceState.Connecting -> PrivilegedServiceState.Connecting
    RemoteServiceManager.ServiceState.Died -> PrivilegedServiceState.Died
    RemoteServiceManager.ServiceState.Disconnected -> PrivilegedServiceState.Disconnected
    is RemoteServiceManager.ServiceState.Error -> PrivilegedServiceState.Error
}
