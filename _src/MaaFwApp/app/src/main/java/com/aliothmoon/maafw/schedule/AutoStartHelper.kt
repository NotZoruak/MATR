package com.aliothmoon.maafw.schedule

import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.SharedPreferences
import android.content.pm.PackageManager
import android.net.Uri
import android.provider.Settings
import androidx.core.content.edit
import com.aliothmoon.maafw.util.Manufacturer
import timber.log.Timber

/**
 * 国产 ROM 自启动设置页引导（移植自 MaaMeow）
 *
 * 各厂商有私有的后台自启动管理，没有标准 API，只能逐个试对应的设置 Activity。
 * 不开自启，开机广播收不到、闹钟拉不起进程，定时就整轮哑掉
 *
 * 决策在 [AutoStartResolution]，本类只做 Intent 解析、打开与提醒记录。
 * 厂商包可见性依赖 manifest 的 `<queries>` 声明
 */
object AutoStartHelper {

    /** [id] 须唯一：同厂商多个候选页要分开取 id，[intentFor] 按 id 取回 */
    data class OemEntry(val id: String, val intent: Intent)

    private val AUTOSTART_INTENTS = listOf(
        // Xiaomi MIUI / HyperOS
        OemEntry(
            "xiaomi",
            component("com.miui.securitycenter", "com.miui.permcenter.autostart.AutoStartManagementActivity"),
        ),
        // OPPO ColorOS
        OemEntry(
            "coloros",
            component("com.coloros.safecenter", "com.coloros.safecenter.startupapp.StartupAppListActivity"),
        ),
        // OPPO 旧版
        OemEntry(
            "oppo",
            component("com.oppo.safe", "com.oppo.safe.permission.startup.StartupAppListActivity"),
        ),
        // OnePlus 并入 ColorOS 前
        OemEntry(
            "oneplus",
            component("com.oneplus.security", "com.oneplus.security.chainlaunch.view.ChainLaunchAppListActivity"),
        ),
        // Vivo OriginOS / FuntouchOS
        OemEntry(
            "vivo",
            component(
                "com.vivo.permissionmanager",
                "com.vivo.permissionmanager.activity.BgStartUpManagerActivity",
            ),
        ),
        // Vivo 旧版 i管家
        OemEntry(
            "vivo_iqoo",
            component("com.iqoo.secure", "com.iqoo.secure.ui.phoneoptimize.BgStartUpManager"),
        ),
        // Huawei EMUI / HarmonyOS
        OemEntry(
            "huawei",
            component(
                "com.huawei.systemmanager",
                "com.huawei.systemmanager.startupmgr.ui.StartupNormalAppListActivity",
            ),
        ),
        // Huawei 旧版 EMUI
        OemEntry(
            "huawei_appcontrol",
            component(
                "com.huawei.systemmanager",
                "com.huawei.systemmanager.appcontrol.activity.StartupAppControlActivity",
            ),
        ),
        OemEntry(
            "huawei_protect",
            component("com.huawei.systemmanager", "com.huawei.systemmanager.optimize.process.ProtectActivity"),
        ),
        // Honor（独立后）
        OemEntry(
            "honor",
            component(
                "com.hihonor.systemmanager",
                "com.hihonor.systemmanager.startupmgr.ui.StartupNormalAppListActivity",
            ),
        ),
        // Samsung（国行智能管理器 + 国际版）
        OemEntry(
            "samsung_cn_autorun",
            component("com.samsung.android.sm_cn", "com.samsung.android.sm.ui.ram.AutoRunActivity"),
        ),
        OemEntry(
            "samsung_cn",
            component("com.samsung.android.sm_cn", "com.samsung.android.sm.ui.battery.BatteryActivity"),
        ),
        OemEntry(
            "samsung",
            component("com.samsung.android.lool", "com.samsung.android.lool.activity.applist.AppListActivity"),
        ),
        // Lenovo ZUI / ZUXOS
        OemEntry(
            "lenovo_autorun",
            component("com.zui.safecenter", "com.lenovo.safecenter.MainTab.LeSafeMainActivity"),
        ),
        OemEntry(
            "lenovo_clean",
            component("com.zui.safecenter", "com.zui.safecenter.clean.CleanActivity"),
        ),
        // Meizu Flyme
        OemEntry(
            "meizu",
            component("com.meizu.safe", "com.meizu.safe.permission.SmartBGActivity"),
        ),
        OemEntry(
            "meizu_appsec",
            Intent("com.meizu.safe.security.SHOW_APPSEC").setPackage("com.meizu.safe"),
        ),
        // ZTE
        OemEntry(
            "zte",
            component("com.zte.heartyservice", "com.zte.heartyservice.autostart.HeartifyAutoStartActivity"),
        ),
        OemEntry(
            "zte_autorun",
            component("com.zte.heartyservice", "com.zte.heartyservice.autorun.AppAutoRunManager"),
        ),
    )

    private fun component(pkg: String, cls: String): Intent =
        Intent().setComponent(ComponentName(pkg, cls))

    /** 命中即停：一台设备只会属于一家厂商，全扫要白做多次跨进程 resolveActivity */
    private fun resolvableOemIds(context: Context): List<String> = listOfNotNull(
        AUTOSTART_INTENTS.firstOrNull { isLaunchable(context, it.intent) }?.id,
    )

    /**
     * 显式组件不看 exported 也能 resolve 到；未导出、或要了本应用没有的权限的厂商页，
     * startActivity 时才抛 SecurityException，所以这里先筛掉
     */
    private fun isLaunchable(context: Context, intent: Intent): Boolean {
        val info = context.packageManager.resolveActivity(intent, 0)?.activityInfo ?: return false
        if (!info.exported) return false
        val permission = info.permission ?: return true
        return context.checkSelfPermission(permission) == PackageManager.PERMISSION_GRANTED
    }

    /** null = 无需引导；跨进程，调用方放在 IO 上 */
    fun resolveTarget(context: Context): AutoStartTarget? =
        AutoStartResolution.select(resolvableOemIds(context), Manufacturer.isKnownRestrictive())

    /**
     * 厂商页的组件名随版本漂移，筛过也可能起不来；起不来退应用详情页，再不行就算了，不能崩
     *
     * @return 有没有打开任何一页
     */
    fun open(context: Context, target: AutoStartTarget): Boolean =
        AutoStartResolution.launchOrder(target).any { candidate ->
            val intent = intentFor(context, candidate) ?: return@any false
            runCatching { context.startActivity(intent) }
                .onFailure { Timber.w(it, "Failed to open auto-start page %s", candidate) }
                .isSuccess
        }

    private fun intentFor(context: Context, target: AutoStartTarget): Intent? = when (target) {
        is AutoStartTarget.Oem -> AUTOSTART_INTENTS.firstOrNull { it.id == target.id }?.intent?.let { base ->
            Intent(base).apply {
                addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
                if (target.id == "meizu_appsec") {
                    putExtra("packageName", context.packageName)
                }
            }
        }
        AutoStartTarget.AppDetails -> Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS).apply {
            data = Uri.fromParts("package", context.packageName, null)
            addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        }
    }

    // ===== 只记「不再提醒」：自启动开没开查不到，问的时机交给调用方（保存规则后） =====

    /**
     * 独立的 SharedPreferences，不进 `AppSettings`：这一项只关乎这台设备的系统设置，
     * 跟着设置导出到别的设备毫无意义
     */
    fun prefs(context: Context): SharedPreferences =
        context.getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE)

    private const val PREFS_NAME = "schedule_autostart"
    private const val PREFS_NEVER_REMIND = "never_remind"

    fun isNeverRemind(prefs: SharedPreferences): Boolean = prefs.getBoolean(PREFS_NEVER_REMIND, false)

    fun markNeverRemind(prefs: SharedPreferences) {
        prefs.edit { putBoolean(PREFS_NEVER_REMIND, true) }
    }
}
