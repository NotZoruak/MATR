package com.aliothmoon.maafw.remote.internal

import android.annotation.SuppressLint
import android.app.ActivityManager
import android.app.ActivityOptions
import android.content.ComponentName
import android.content.Intent
import android.os.Build
import android.os.IBinder
import android.os.SystemClock
import android.view.Display
import com.aliothmoon.maafw.constant.AndroidVersions
import com.aliothmoon.maafw.third.FakeContext
import com.aliothmoon.maafw.third.Ln
import com.aliothmoon.maafw.third.wrappers.ServiceManager
import java.util.concurrent.ConcurrentHashMap

@SuppressLint("BlockedPrivateApi", "PrivateApi", "DiscouragedPrivateApi")
object ActivityUtils {

    // android.app.WindowConfiguration.WINDOWING_MODE_FULLSCREEN
    private const val WINDOWING_MODE_FULLSCREEN = 1

    // android.app.ActivityManager.START_SUCCESS .. START_SWITCHES_CANCELED - 1
    private const val START_SUCCESS = 0
    private const val START_SWITCHES_CANCELED = 100

    // getAppDisplayId：包名无任何运行中任务
    private const val DISPLAY_NO_TASK = -2

    // 启动后等待任务出现在目标屏的窗口
    private const val APP_PIN_TIMEOUT_MS = 10_000L
    private const val APP_PIN_POLL_INTERVAL_MS = 500L

    // 拉回操作后等系统完成 reparent 的时间
    private const val REPIN_SETTLE_MS = 1_000L

    @Volatile
    var forceFullscreenOnVirtualDisplay: Boolean = false

    private val setLaunchWindowingMode by lazy {
        runCatching {
            ActivityOptions::class.java
                .getDeclaredMethod("setLaunchWindowingMode", Int::class.javaPrimitiveType)
                .also { it.isAccessible = true }
        }.onFailure { Ln.w("setLaunchWindowingMode: reflection failed", it) }.getOrNull()
    }

    /**
     * 以 shell 身份启动指定 Intent 的 Activity，绕过 BAL 限制。
     * [forceFullscreen] 为 true 时无视用户设置强制 FULLSCREEN 窗口模式（用于漂移拉回重试）。
     */
    @JvmStatic
    @JvmOverloads
    fun startActivity(intent: Intent, displayId: Int = 0, forceFullscreen: Boolean = false): Boolean {
        val am = ServiceManager.getActivityManager()
        try {
            val launchOptions = ActivityOptions.makeBasic()
            if (displayId != Display.DEFAULT_DISPLAY) {
                launchOptions.launchDisplayId = displayId
                if (forceFullscreenOnVirtualDisplay || forceFullscreen) {
                    runCatching {
                        setLaunchWindowingMode?.invoke(launchOptions, WINDOWING_MODE_FULLSCREEN)
                    }.onFailure {
                        Ln.e("invoke setLaunchWindowingMode failed", it)
                    }
                }
            }
            val ret = try {
                am.startActivity(intent, launchOptions.toBundle())
            } catch (e: Exception) {
                Ln.w("startActivity failed, returning -1", e)
                -1
            }
            if (!isStartResultSuccessful(ret)) {
                Ln.w("startActivity returned $ret for ${intent.component?.flattenToShortString()} (display=$displayId), fallback to am command")
                return startViaAmCommand(intent, displayId)
            }
            Ln.i("startActivity ok: ${intent.component?.flattenToShortString()} display=$displayId ret=$ret")
            return true
        } catch (e: Exception) {
            Ln.w("startActivity failed, fallback to am command", e)
            return startViaAmCommand(intent, displayId)
        }
    }

    /**
     * PI 的 StartApp 允许把 package 写成 `包名/Activity` 的 component 全名（M9A 的 startup.json 即是），
     * 官方 adb controller 原样塞进 am start 所以两种都能用；走 PackageManager 与包名比对的地方必须先拆
     * 拆不出来时原样返回，让调用方按纯包名走既有失败路径
     */
    @JvmStatic
    fun packageNameOf(spec: String): String = componentOf(spec)?.packageName ?: spec

    /** Android 13+ task FPS callback 只认 taskId；找不到则由调用方走帧计数回退 */
    @JvmStatic
    fun findTaskId(packageName: String): Int? {
        val task = runCatching { findRecentTask(packageName) }.getOrNull() ?: return null
        @Suppress("DEPRECATION")
        return if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) task.taskId else task.id
    }

    private fun componentOf(spec: String): ComponentName? =
        spec.takeIf { it.contains('/') }?.let { ComponentName.unflattenFromString(it) }

    /** API < Q 读不出任务在哪块屏上，只能拿「上次是我们把它拉到这块屏上的」当它占着屏的依据 */
    @Volatile
    private var lastLaunched: Pair<String, Int>? = null

    /** 本进程强停过、之后没再拉起的包 → 停下的时刻（elapsedRealtime） */
    private val forceStoppedAt = ConcurrentHashMap<String, Long>()

    fun millisSinceForceStop(packageName: String): Long =
        forceStoppedAt[packageName]?.let { SystemClock.elapsedRealtime() - it } ?: -1L

    /**
     * 强杀 [packageName]（可以是 component 全名）；它占着 [displayId] 时等画面停稳并把帧缓冲换成黑帧
     *
     * 杀的不是屏上那个应用就不碰帧缓冲：屏上是别人的静止画面，换黑了不会自己回来
     */
    @JvmStatic
    fun forceStop(packageName: String, displayId: Int): Boolean {
        val targetPackage = packageNameOf(packageName)
        val occupiesDisplay = when (val current = getAppDisplayId(targetPackage)) {
            null -> lastLaunched == (targetPackage to displayId)
            else -> current == displayId
        }
        val stopped = runCatching {
            ServiceManager.getActivityManager().forceStopPackage(targetPackage)
        }.onFailure {
            Ln.w("forceStop: failed to force-stop $targetPackage", it)
        }.getOrDefault(false)
        if (stopped) forceStoppedAt[targetPackage] = SystemClock.elapsedRealtime()
        if (stopped && occupiesDisplay) StaleFrameGuard.blankAfterKill(displayId, targetPackage)
        return stopped
    }

    @JvmStatic
    @JvmOverloads
    fun startApp(
        packageName: String,
        displayId: Int,
        forceStop: Boolean = true,
        excludeFromRecents: Boolean = true
    ): Boolean {
        val pm = FakeContext.get().packageManager

        val component = componentOf(packageName)
        val targetPackage = component?.packageName ?: packageName

        val intent = if (component != null) {
            Intent(Intent.ACTION_MAIN)
                .addCategory(Intent.CATEGORY_LAUNCHER)
                .setComponent(component)
        } else {
            pm.getLaunchIntentForPackage(packageName)
                ?: pm.getLeanbackLaunchIntentForPackage(packageName)
        }

        if (intent == null) {
            Ln.w("Cannot create launch intent for app $packageName")
            return false
        }

        var flag = Intent.FLAG_ACTIVITY_NEW_TASK
        if (excludeFromRecents) {
            flag = flag or Intent.FLAG_ACTIVITY_EXCLUDE_FROM_RECENTS
        }
        intent.addFlags(flag)

        // force_stop 只为把主屏上的现有进程挪到目标屏；已在目标屏上运行时只拉到前台。
        // 资源侧常在加载期反复 StartApp 等待进入游戏（ADB 下语义即"已运行则前台化"），
        // 每次都杀会让目标永远停在启动阶段
        if (forceStop) {
            if (getAppDisplayId(targetPackage) == displayId) {
                Ln.i("startApp: $targetPackage already on display $displayId, skip force-stop")
            } else {
                forceStop(targetPackage, displayId)
            }
        }
        Ln.i("startApp ${intent.component?.flattenToShortString()}")

        return startActivity(intent, displayId).also { started ->
            if (started) {
                lastLaunched = targetPackage to displayId
                forceStoppedAt.remove(targetPackage)
                // 冷启动时任务多半还没进 getRunningTasks，这一下常落空，由看门狗巡检与拉回校验补上
                if (excludeFromRecents) excludeFromRecents(targetPackage, displayId)
            }
        }
    }

    @Volatile
    private var recentsExcludedTaskId: Int? = null

    /**
     * 把虚拟屏上的 [packageName] 任务强制排除出最近任务；每个任务只试一次，可随巡检反复调用
     *
     * API 37 起 EXCLUDE_FROM_RECENTS 的任务只要可见就进最近任务，不再要求在主屏，
     * 虚拟屏上的目标应用因此常驻最近任务；任务级强制排除不受可见性影响
     */
    @JvmStatic
    fun excludeFromRecents(packageName: String, displayId: Int) {
        // 主屏模式目标应用就在用户眼前，强制排除会让它从最近任务里消失、切不回去
        if (Build.VERSION.SDK_INT < AndroidVersions.API_37_ANDROID_17 || displayId == Display.DEFAULT_DISPLAY) return
        val apply = applyForceExcludedFromRecents ?: return
        val task = runCatching { findRecentTask(packageName) }.getOrNull() ?: return
        if (getTaskDisplayId(task) != displayId || task.taskId == recentsExcludedTaskId) return
        recentsExcludedTaskId = task.taskId
        runCatching {
            apply(taskTokenField!!.get(task)!!)
            Ln.i("excludeFromRecents: task ${task.taskId} of $packageName excluded")
        }.onFailure { Ln.w("excludeFromRecents: failed for task ${task.taskId}", it) }
    }

    private val taskTokenField by lazy {
        runCatching { ActivityManager.RunningTaskInfo::class.java.getField("token") }
            .onFailure { Ln.w("taskTokenField: reflection failed", it) }.getOrNull()
    }

    // WindowContainerTransaction#setTaskForceExcludedFromRecents 经 IWindowOrganizerController 提交，需 MANAGE_ACTIVITY_TASKS
    private val applyForceExcludedFromRecents: ((Any) -> Unit)? by lazy {
        runCatching {
            if (taskTokenField == null) return@runCatching null
            val atm = activityTaskManager ?: return@runCatching null
            val organizer = atm.javaClass.getMethod("getWindowOrganizerController").invoke(atm)!!
            val wctClass = Class.forName("android.window.WindowContainerTransaction")
            val setExcluded = wctClass.getMethod(
                "setTaskForceExcludedFromRecents",
                Class.forName("android.window.WindowContainerToken"),
                Boolean::class.javaPrimitiveType,
            )
            val applyTransaction = organizer.javaClass.getMethod("applyTransaction", wctClass)
            val block: (Any) -> Unit = { token ->
                val wct = wctClass.getConstructor().newInstance()
                setExcluded.invoke(wct, token, true)
                applyTransaction.invoke(organizer, wct)
            }
            block
        }.onFailure { Ln.w("applyForceExcludedFromRecents: reflection failed", it) }.getOrNull()
    }

    sealed interface DisplayOccupancy {
        data class Occupied(val topPackage: String?) : DisplayOccupancy
        data object Empty : DisplayOccupancy
        data object Unknown : DisplayOccupancy
    }

    /**
     * [displayId] 上有没有任务。API 不支持、任务表为空、有任务读不出 displayId 都算 [DisplayOccupancy.Unknown]：
     * [StaleFrameGuard] 拿 Empty 当「画面已经没人画了」去换黑帧，把判不出当成空了，
     * 一张不再重绘的静止界面就会一直黑下去
     */
    fun probeDisplay(displayId: Int): DisplayOccupancy {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.Q) return DisplayOccupancy.Unknown
        if (taskDisplayIdField == null) return DisplayOccupancy.Unknown
        return runCatching {
            val am = FakeContext.get().getSystemService(ActivityManager::class.java)
                ?: return DisplayOccupancy.Unknown
            @Suppress("DEPRECATION")
            val tasks = am.getRunningTasks(100)
            val displayIds = tasks.map(::getTaskDisplayId)
            val index = displayIds.indexOf(displayId)
            when {
                index >= 0 -> DisplayOccupancy.Occupied(tasks[index].topActivity?.packageName)
                tasks.isEmpty() || displayIds.any { it < 0 } -> DisplayOccupancy.Unknown
                else -> DisplayOccupancy.Empty
            }
        }.onFailure { Ln.w("probeDisplay: failed", it) }.getOrDefault(DisplayOccupancy.Unknown)
    }

    /**
     * 屏上可见任务的包名（分屏、小窗都算）；读不到可见性时只取最上面那个任务，判不出返回 null
     *
     * 14 起 `TaskInfo.isVisible` 公开，之前读隐藏字段
     */
    fun visiblePackages(displayId: Int): List<String>? {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.Q) return null
        if (taskDisplayIdField == null) return null
        return runCatching {
            @Suppress("DEPRECATION")
            val onDisplay = FakeContext.get().getSystemService(ActivityManager::class.java)
                ?.getRunningTasks(100)
                ?.filter { getTaskDisplayId(it) == displayId }
            if (onDisplay.isNullOrEmpty()) return null
            val picked = if (visibilityReadable) onDisplay.filter(::isTaskVisible) else onDisplay.take(1)
            picked.mapNotNull { it.topActivity?.packageName }.distinct()
        }.onFailure { Ln.w("visiblePackages: failed", it) }.getOrNull()
    }

    /**
     * 检查指定包名的应用最近的活动 task 是否运行在给定 displayId 上。
     * API 28 无 TaskInfo.displayId 字段（@hide），宽松返回 true（不拦截）。
     * 任何异常也宽松返回 true，避免误伤。
     */
    fun isAppOnDisplay(packageName: String, targetDisplayId: Int): Boolean {
        return when (getAppDisplayId(packageName)) {
            null -> true // 无法判断，宽松放行
            targetDisplayId -> true
            else -> false
        }
    }

    /**
     * 启动后校验：等待 [packageName] 的任务出现在 [displayId] 上；若发现任务落在其它
     * display（如 One UI / 部分 ROM 会把游戏从虚拟屏挪回主屏，B 服 U8 SDK 二段跳也可能
     * 丢失 launchDisplayId），立即尝试拉回。仅在确认漂移且拉回失败时返回 false。
     */
    @JvmStatic
    @JvmOverloads
    fun ensureAppOnDisplay(
        packageName: String,
        displayId: Int,
        timeoutMs: Long = APP_PIN_TIMEOUT_MS
    ): Boolean {
        val deadline = SystemClock.uptimeMillis() + timeoutMs
        while (true) {
            when (val current = getAppDisplayId(packageName)) {
                null -> return true // 无法判断，宽松放行
                displayId -> return true
                DISPLAY_NO_TASK -> Unit // 任务尚未出现，继续等待
                else -> {
                    Ln.w("ensureAppOnDisplay: $packageName drifted to display $current (expected $displayId), trying to move it back")
                    return repinAppToDisplay(packageName, displayId)
                }
            }
            if (SystemClock.uptimeMillis() >= deadline) {
                Ln.w("ensureAppOnDisplay: no task of $packageName observed within ${timeoutMs}ms, passing leniently")
                return true
            }
            SystemClock.sleep(APP_PIN_POLL_INTERVAL_MS)
        }
    }

    /**
     * 把 [packageName] 的任务拉回 [displayId]：
     * 1. moveRootTaskToDisplay / moveStackToDisplay（hidden API，shell 有 MANAGE_ACTIVITY_TASKS）
     * 2. am display move-stack 命令兜底
     * 3. 重新投放 launch intent（强制 FULLSCREEN），让系统 reparent 现有任务
     */
    @JvmStatic
    fun repinAppToDisplay(packageName: String, displayId: Int): Boolean {
        if (moveAppTaskToDisplay(packageName, displayId)) {
            SystemClock.sleep(REPIN_SETTLE_MS)
            if (isAppOnDisplay(packageName, displayId)) {
                Ln.i("repinAppToDisplay: $packageName moved back to display $displayId")
                return true
            }
        }
        val pm = FakeContext.get().packageManager
        val intent = pm.getLaunchIntentForPackage(packageName)
        if (intent != null) {
            intent.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_EXCLUDE_FROM_RECENTS)
            if (startActivity(intent, displayId, forceFullscreen = true)) {
                SystemClock.sleep(REPIN_SETTLE_MS)
                if (isAppOnDisplay(packageName, displayId)) {
                    Ln.i("repinAppToDisplay: $packageName relaunched onto display $displayId")
                    return true
                }
            }
        }
        Ln.e("repinAppToDisplay: failed to pin $packageName on display $displayId")
        return false
    }

    /**
     * 返回 [packageName] 最近任务所在的 displayId。
     * null = 无法判断（API < Q / 反射失败 / 异常）；[DISPLAY_NO_TASK] = 无运行中任务。
     * 取最近任务而非任意任务：漂移时新任务落在主屏，虚拟屏上可能残留旧任务。
     */
    private fun getAppDisplayId(packageName: String): Int? {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.Q) return null
        if (taskDisplayIdField == null) return null
        return runCatching {
            val task = findRecentTask(packageName) ?: return@runCatching DISPLAY_NO_TASK
            getTaskDisplayId(task).takeIf { it >= 0 }
        }.getOrNull()
    }

    private fun findRecentTask(packageName: String): ActivityManager.RunningTaskInfo? {
        val am = FakeContext.get().getSystemService(ActivityManager::class.java) ?: return null
        @Suppress("DEPRECATION")
        return am.getRunningTasks(100).firstOrNull { task ->
            task.topActivity?.packageName == packageName
                    || task.baseActivity?.packageName == packageName
        }
    }

    private fun moveAppTaskToDisplay(packageName: String, displayId: Int): Boolean {
        val taskId = findTaskId(packageName) ?: run {
            Ln.w("moveAppTaskToDisplay: no running task of $packageName")
            return false
        }
        moveTaskToDisplayMethod?.let { method ->
            runCatching {
                method.invoke(activityTaskManager, taskId, displayId)
                Ln.i("moveAppTaskToDisplay: ${method.name}($taskId, $displayId) invoked")
                return true
            }.onFailure { Ln.w("moveAppTaskToDisplay: ${method.name} failed", it) }
        }
        return moveTaskViaAmCommand(taskId, displayId)
    }

    private val activityTaskManager by lazy {
        runCatching {
            val binder = Class.forName("android.os.ServiceManager")
                .getDeclaredMethod("getService", String::class.java)
                .invoke(null, "activity_task")
            Class.forName("android.app.IActivityTaskManager\$Stub")
                .getMethod("asInterface", IBinder::class.java)
                .invoke(null, binder)
        }.onFailure { Ln.w("activityTaskManager: reflection failed", it) }.getOrNull()
    }

    // API 31+: moveRootTaskToDisplay；API 29/30: moveStackToDisplay
    private val moveTaskToDisplayMethod by lazy {
        val atm = activityTaskManager ?: return@lazy null
        sequenceOf("moveRootTaskToDisplay", "moveStackToDisplay").firstNotNullOfOrNull { name ->
            runCatching {
                atm.javaClass.getMethod(name, Int::class.javaPrimitiveType, Int::class.javaPrimitiveType)
            }.getOrNull()
        } ?: run {
            Ln.w("moveTaskToDisplayMethod: no candidate method found")
            null
        }
    }

    private fun moveTaskViaAmCommand(taskId: Int, displayId: Int): Boolean {
        return try {
            val args = arrayOf("am", "display", "move-stack", taskId.toString(), displayId.toString())
            Ln.i("moveTaskViaAmCommand: exec: ${args.joinToString(" ")}")
            val process = Runtime.getRuntime().exec(args)
            val exitCode = process.waitFor()
            val stderr = process.errorStream.bufferedReader().use { it.readText() }.trim()
            if (stderr.isNotEmpty()) Ln.w("moveTaskViaAmCommand: am stderr: $stderr")
            if (exitCode != 0) {
                Ln.w("moveTaskViaAmCommand: am exited with code $exitCode")
                return false
            }
            true
        } catch (e: Exception) {
            Ln.e("moveTaskViaAmCommand: am command failed", e)
            false
        }
    }

    private val taskDisplayIdField by lazy { taskInfoField("displayId") }

    // 14 起有公开的 isVisible()，之前只能读隐藏字段
    private val taskVisibleField by lazy { taskInfoField("isVisible") }

    private val visibilityReadable: Boolean
        get() = Build.VERSION.SDK_INT >= Build.VERSION_CODES.UPSIDE_DOWN_CAKE || taskVisibleField != null

    private fun taskInfoField(name: String): java.lang.reflect.Field? = runCatching {
        var cls: Class<*>? = ActivityManager.RunningTaskInfo::class.java
        var field: java.lang.reflect.Field? = null
        while (cls != null && field == null) {
            field = runCatching { cls.getDeclaredField(name) }.getOrNull()
            cls = cls.superclass
        }
        field?.also { it.isAccessible = true }
    }.onFailure { Ln.w("taskInfoField($name): reflection failed", it) }.getOrNull()

    private fun getTaskDisplayId(task: ActivityManager.RunningTaskInfo): Int =
        runCatching { taskDisplayIdField?.getInt(task) ?: -1 }.getOrDefault(-1)

    private fun isTaskVisible(task: ActivityManager.RunningTaskInfo): Boolean =
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.UPSIDE_DOWN_CAKE) {
            task.isVisible
        } else {
            runCatching { taskVisibleField?.getBoolean(task) == true }.getOrDefault(false)
        }

    private fun startViaAmCommand(intent: Intent, displayId: Int): Boolean {
        try {
            val intentUri = intent.toUri(Intent.URI_INTENT_SCHEME)
            val args = if (displayId == Display.DEFAULT_DISPLAY) {
                arrayOf("am", "start", intentUri)
            } else {
                arrayOf("am", "start", "--display", displayId.toString(), intentUri)
            }
            Ln.i("startViaAmCommand: displayId=$displayId, exec: ${args.joinToString(" ")}")
            val process = Runtime.getRuntime().exec(args)
            val exitCode = process.waitFor()
            // am start 输出量极小（远小于管道缓冲），先 waitFor 再读不会死锁
            val stdout = process.inputStream.bufferedReader().use { it.readText() }.trim()
            val stderr = process.errorStream.bufferedReader().use { it.readText() }.trim()
            if (stdout.isNotEmpty()) Ln.i("startViaAmCommand: am stdout: $stdout")
            if (stderr.isNotEmpty()) Ln.w("startViaAmCommand: am stderr: $stderr")
            if (exitCode != 0) {
                Ln.w("startViaAmCommand: am exited with code $exitCode")
                return false
            }
            if (isAmStartOutputFailure(stdout, stderr)) {
                Ln.w("startViaAmCommand: am reported failure despite exitCode=0")
                return false
            }
            Ln.i("startViaAmCommand: success (exitCode=0)")
            return true
        } catch (e: Exception) {
            Ln.e("startViaAmCommand: am command fallback failed", e)
            return false
        }
    }

    /** 同 AOSP isStartResultSuccessful：0..99 为成功 */
    internal fun isStartResultSuccessful(result: Int): Boolean =
        result in START_SUCCESS until START_SWITCHES_CANCELED

    /** am start 失败时 exitCode 也可能为 0，按输出兜底 */
    internal fun isAmStartOutputFailure(stdout: String, stderr: String): Boolean =
        "$stdout\n$stderr".lineSequence().any { rawLine ->
            val line = rawLine.trim().lowercase()
            when {
                line.isEmpty() || line.startsWith("starting:") -> false
                line.startsWith("error:") || line.startsWith("error type ") -> true
                line.contains("exception") -> true
                line.contains("activity not started") ->
                    !line.contains("delivered") && !line.contains("brought to the front")
                else -> false
            }
        }
}
