package com.aliothmoon.maafw.privileged

import android.os.IBinder
import android.view.Surface
import com.aliothmoon.maafw.IMaaRunnerCallback
import com.aliothmoon.maafw.ITextInputSink
import com.aliothmoon.maafw.ITouchEventCallback
import com.aliothmoon.maafw.RemoteService
import com.aliothmoon.maafw.constant.VirtualDisplayStatus
import com.aliothmoon.maafw.constant.WakeUnlockResult
import com.aliothmoon.maafw.domain.RemoteBackend
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

/**
 * AIDL 接口的测试替身
 *
 * 直接实现 `RemoteService` 而不是在它外面再包一层「设备动作」接口：那层是纯转发，
 * 而 [PrivilegedServicePort] 已经是特权进程的缝了，再加一道只是把同一条边界描两遍
 *
 * `asBinder()` 返回 null 是安全的——JVM 单测里没人会拿它去 transact
 */
open class FakePrivilegedService : RemoteService {

    var unlockResult: Int = WakeUnlockResult.OK
    var lockAndSleepResult: Int = WakeUnlockResult.OK
    var screenOn: Boolean = true
    var currentGameFps: Float = -1f

    var unlockCalls: MutableList<String> = mutableListOf()
        private set
    var lockAndSleepCount: Int = 0
        private set
    var stopTargetAppCount: Int = 0
        private set

    var saveDisplayFrameResult: Boolean = true
    var savedFramePaths: MutableList<String> = mutableListOf()
        private set

    var runnerCallback: IMaaRunnerCallback? = null
        private set
    var running: Boolean = false
    var setupResult: Boolean = true
    var startRunResult: Boolean = true
    var lastRunPlanJson: String? = null
        private set
    var stopRunCount: Int = 0
        private set

    override fun asBinder(): IBinder? = null

    // ── 本测试关心的 ──

    override fun unlock(credential: String?): Int {
        unlockCalls += credential.orEmpty()
        return unlockResult
    }

    override fun lockAndSleep(): Int {
        lockAndSleepCount++
        return lockAndSleepResult
    }

    override fun stopTargetApp(): Boolean {
        stopTargetAppCount++
        return true
    }

    override fun isScreenOn(): Boolean = screenOn

    override fun getGameFps(): Float = currentGameFps

    var smartResolution: Boolean = false

    override fun isSmartResolutionEnabled(): Boolean = smartResolution

    /** 记下每次断 / 复网的请求，按顺序 */
    val networkingCalls = mutableListOf<Pair<String, Boolean>>()

    override fun setPackageNetworkingEnabled(packageName: String?, enabled: Boolean): Boolean {
        networkingCalls += packageName.orEmpty() to enabled
        return true
    }

    // ── 其余：本测试用不到，保持无副作用的零值 ──

    override fun destroy() = Unit
    override fun exit() = Unit
    override fun version(): String = "fake"
    override fun pid(): Int = 0
    override fun heartbeat(appPid: Int) = Unit
    override fun setup(piRoot: String?, logDir: String?, isDebug: Boolean): Boolean = setupResult

    var saveOnError: Boolean = true
        private set

    var textInputSink: ITextInputSink? = null
        private set

    override fun setTextInputSink(sink: ITextInputSink?) {
        textInputSink = sink
    }

    override fun setSaveOnError(enabled: Boolean): Boolean {
        saveOnError = enabled
        return true
    }
    override fun setVirtualDisplayMode(mode: Int): Boolean = true
    var setVirtualDisplayBackendHandler: ((Int) -> Boolean)? = null
    val setVirtualDisplayBackendCalls = mutableListOf<Int>()
    override fun setVirtualDisplayBackend(mode: Int): Boolean {
        setVirtualDisplayBackendCalls += mode
        return setVirtualDisplayBackendHandler?.invoke(mode) ?: true
    }
    /** 最近一次建屏参数 (width, height, dpi) */
    var lastVirtualDisplayResolution: Triple<Int, Int, Int>? = null

    override fun setVirtualDisplayResolution(width: Int, height: Int, dpi: Int) {
        lastVirtualDisplayResolution = Triple(width, height, dpi)
    }
    var startVirtualDisplayResult: Int = 1
    override fun startVirtualDisplay(): Int = startVirtualDisplayResult
    var stopVirtualDisplayCount: Int = 0
    override fun stopVirtualDisplay() {
        stopVirtualDisplayCount++
    }
    override fun isAppOnVirtualDisplay(packageName: String?): Boolean = true
    override fun moveAppToVirtualDisplay(packageName: String?): Boolean = true
    override fun setForceFullscreenOnVirtualDisplay(enabled: Boolean) = Unit
    override fun setDisplayPower(on: Boolean) = Unit
    override fun setForcedDisplaySize(width: Int, height: Int): Boolean = true
    override fun clearForcedDisplaySize(): Boolean = true
    override fun setMonitorSurface(surface: Surface?) = Unit
    val previewMinIntervals = mutableListOf<Int>()
    override fun setPreviewMinIntervalMs(intervalMs: Int) {
        previewMinIntervals += intervalMs
    }
    override fun setTouchCallback(callback: ITouchEventCallback?) = Unit
    override fun touchDown(x: Int, y: Int, contact: Int) = Unit
    override fun touchMove(x: Int, y: Int, contact: Int) = Unit
    override fun touchUp(x: Int, y: Int, contact: Int) = Unit
    var injectTextResult: Int = com.aliothmoon.maafw.constant.TextInputResult.OK
    val injectedTexts = mutableListOf<String>()
    override fun injectText(text: String?): Int {
        injectedTexts += text.orEmpty()
        return injectTextResult
    }
    var sendKeyResult: Boolean = true
    val sentKeys = mutableListOf<Int>()
    override fun sendKey(keyCode: Int): Boolean {
        sentKeys += keyCode
        return sendKeyResult
    }
    var grantPermissionsCalls: MutableList<Triple<String, Int, Int>> = mutableListOf()
        private set
    var grantPermissionsError: Throwable? = null

    override fun grantPermissions(packageName: String?, uid: Int, permissions: Int): Int {
        grantPermissionsCalls += Triple(packageName.orEmpty(), uid, permissions)
        grantPermissionsError?.let { throw it }
        return permissions
    }
    override fun isPackageInstalled(packageName: String?): Boolean = true
    override fun setRunnerCallback(callback: IMaaRunnerCallback?) {
        runnerCallback = callback
    }
    override fun startRun(runPlanJson: String?): Boolean {
        if (!startRunResult) return false
        lastRunPlanJson = runPlanJson
        running = true
        return true
    }
    override fun stopRun(): Boolean {
        stopRunCount++
        return true
    }
    override fun isRunning(): Boolean = running
    override fun maaVersion(): String = "fake"
    override fun testUnlock(credential: String?): Int = unlockResult

    /** 手势解锁也记进 [unlockCalls]，加前缀区分走的是哪条 */
    override fun unlockWithGesture(gestureJson: String?): Int {
        unlockCalls += "gesture:" + gestureJson.orEmpty()
        return unlockResult
    }
    override fun testUnlockGesture(gestureJson: String?): Int = unlockResult
    override fun startGestureRecord(timeoutMs: Int) = Unit
    override fun pollGestureRecord(): String = ""
    override fun cancelGestureRecord() = Unit
    override fun watchdogState(): Int = 0
    override fun watchdogTargetPackage(): String = ""

    /** 缓存帧要真 controller 才有；测试里没有可落盘的东西 */
    override fun saveCachedImage(path: String?): Boolean = false

    override fun finishWebView(id: Long, success: Boolean) = Unit

    override fun getProcessExitRecords(packageName: String?, sinceMs: Long, maxNum: Int): String = "[]"

    override fun dumpSystemLog(sinceMs: Long, untilMs: Long, pid: Int, processPrefix: String?): String = ""

    var lastLogMinPriority: Int? = null
    var lastLogTzOffsetSeconds: Int? = null
    val runtimeLogTails = mutableMapOf<String, String>()
    var crashLogDump: String = ""
    var avcDeniedDump: String = ""

    override fun setLogMinPriority(priority: Int) {
        lastLogMinPriority = priority
    }

    override fun setLogTzOffsetSeconds(offsetSec: Int) {
        lastLogTzOffsetSeconds = offsetSec
    }

    override fun readRuntimeLogTail(fileName: String?, maxBytes: Int): String =
        fileName?.let { runtimeLogTails[it] }.orEmpty()

    override fun dumpCrashLog(deadPid: Int, processName: String?, sinceMs: Long): String = crashLogDump

    override fun dumpAvcDenied(packageName: String?, pids: IntArray?): String = avcDeniedDump

    val labFlagUpdates = mutableListOf<Set<String>>()
    override fun setLabFlags(enabledIds: Array<out String>?) {
        labFlagUpdates += enabledIds?.toSet().orEmpty()
    }

    val primaryScreenKeepOnCalls = mutableListOf<Boolean>()
    override fun setPrimaryScreenKeepOn(enabled: Boolean) {
        primaryScreenKeepOnCalls += enabled
    }

    var shutdownResult: Boolean = true
    var shutdownCount: Int = 0
        private set

    override fun shutdown(): Boolean {
        shutdownCount++
        return shutdownResult
    }

    val runtimeLogs = mutableMapOf<String, ByteArray>()

    override fun readRuntimeLogChunk(fileName: String?, offset: Long, maxBytes: Int): ByteArray {
        val data = runtimeLogs[fileName] ?: return ByteArray(0)
        if (offset >= data.size) return ByteArray(0)
        return data.copyOfRange(offset.toInt(), minOf(data.size, offset.toInt() + maxBytes))
    }

    val previewHeldCalls = mutableListOf<Boolean>()

    override fun setPreviewHeld(held: Boolean) {
        previewHeldCalls += held
    }

    val sinceForceStop = mutableMapOf<String, Long>()

    override fun millisSinceForceStop(packageName: String?): Long = sinceForceStop[packageName] ?: -1L

    var syncScheduleDaemonResult: Boolean = true
    val syncedSchedulePlans = mutableListOf<String?>()

    override fun syncScheduleDaemon(plan: String?): Boolean {
        syncedSchedulePlans += plan
        return syncScheduleDaemonResult
    }

    var flagTier: Int = -1
    var virtualDisplayStatus: VirtualDisplayStatus? = null
    override fun getVirtualDisplayFlagTier(): Int = flagTier
    override fun getVirtualDisplayStatusJson(): String = (virtualDisplayStatus
        ?: VirtualDisplayStatus(displayId = if (flagTier >= 0) 1 else -1, flagTier = flagTier)).toWireJson()
    override fun dumpThreads(): String = ""

    var displayPowerSyncResult: Boolean = true
    var displayPowerSyncCalls: MutableList<Boolean> = mutableListOf()
        private set

    var lastWakeTrace: String = ""

    override fun getLastWakeTrace(sinceElapsedMs: Long): String = lastWakeTrace

    /** null = 判不出 */
    var visiblePackages: List<String>? = null

    override fun getVisiblePackages(displayId: Int): List<String>? = visiblePackages

    var frameJpeg: ByteArray? = null

    override fun captureFrameJpeg(quality: Int): ByteArray? = frameJpeg

    override fun setDisplayPowerSync(on: Boolean): Boolean {
        displayPowerSyncCalls += on
        return displayPowerSyncResult
    }

    override fun saveDisplayFrame(path: String?): Boolean {
        savedFramePaths += path.orEmpty()
        return saveDisplayFrameResult
    }
}

/** [service] 为 null 即「特权进程没连上」，收尾路径要走这条 */
class FakePrivilegedServicePort(
    var service: RemoteService? = FakePrivilegedService(),
) : PrivilegedServicePort {

    private val _state = MutableStateFlow(PrivilegedServiceState.Connected)
    override val serviceState: StateFlow<PrivilegedServiceState> = _state.asStateFlow()

    /** 与生产实现一致：断开类状态发出之前后端已经清掉 */
    fun emit(state: PrivilegedServiceState) {
        if (state == PrivilegedServiceState.Died || state == PrivilegedServiceState.Disconnected) currentBackend = null
        _state.value = state
    }

    override var currentBackend: RemoteBackend? = RemoteBackend.SHIZUKU

    var unbindCount = 0

    override fun bind(force: Boolean) = Unit
    override fun unbind() {
        unbindCount++
    }

    override fun serviceOrNull(): RemoteService? = service

    /** 非 null 时 [useService] 先挂在这上面，测 Preparing 窗口 */
    var holdUseService: kotlinx.coroutines.CompletableDeferred<Unit>? = null

    override suspend fun <R> useService(action: suspend (RemoteService) -> R): R {
        holdUseService?.await()
        return action(checkNotNull(service) { "fake service unavailable" })
    }

    /** 非 null 时 [callOrRestart] 遇到同名调用就当它卡死，抛 [RemoteCallStuckException] 而不调 */
    var stuckCall: String? = null

    override suspend fun <R> callOrRestart(
        service: RemoteService,
        call: String,
        timeoutMs: Long,
        block: (RemoteService) -> R,
    ): R {
        if (call == stuckCall) throw RemoteCallStuckException(call, threadDump = null)
        return block(service)
    }

    /** 非 null 时 [connect] 直接交回它；null 时按 [service] 在不在给 Connected / Failed */
    var connectResult: ServiceConnectResult? = null
    var connectCount: Int = 0
        private set

    override suspend fun connect(): ServiceConnectResult {
        connectCount++
        connectResult?.let { return it }
        return if (service != null) {
            ServiceConnectResult.Connected
        } else {
            ServiceConnectResult.Failed(RemoteBackend.SHIZUKU, IllegalStateException("fake service unavailable"))
        }
    }
}
