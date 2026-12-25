package com.aliothmoon.maafw;

import android.view.Surface;
import com.aliothmoon.maafw.ITouchEventCallback;
import com.aliothmoon.maafw.IMaaRunnerCallback;
import com.aliothmoon.maafw.ITextInputSink;

/**
 * 特权进程的服务面（docs/privileged-runtime.md §6）
 *
 * transaction id 必须显式写死且只增不改：app 升级后旧特权进程可能仍存活，
 * 双方按 transaction code 通信，改动方法顺序会错位
 * destroy() 的 16777114 是 Shizuku user service 的保留 id
 */
interface RemoteService {

    oneway void destroy() = 16777114;

    // ── 生命周期 ──
    void exit() = 1;

    String version() = 2;

    int pid() = 3;

    /** app 侧上报自己的 pid，特权进程据此做 /proc 看门狗，app 消失即自杀 */
    oneway void heartbeat(int appPid) = 4;

    /**
     * piRoot 是解包后的 PI 根目录绝对路径
     * logDir 交给 MaaFramework 落 maa.log 与 Screencap 动作的产物；不设时它按进程 CWD 算，特权进程的 CWD 不可写
     */
    boolean setup(String piRoot, String logDir, boolean isDebug) = 5;

    // ── 显示 ──
    boolean setVirtualDisplayMode(int mode) = 10;

    void setVirtualDisplayResolution(int width, int height, int dpi) = 11;

    /** 返回 display id，失败返回 -1 */
    int startVirtualDisplay() = 12;

    void stopVirtualDisplay() = 13;

    boolean isAppOnVirtualDisplay(String packageName) = 14;

    boolean moveAppToVirtualDisplay(String packageName) = 15;

    oneway void setForceFullscreenOnVirtualDisplay(boolean enabled) = 16;

    oneway void setDisplayPower(boolean on) = 17;

    /**
     * 强改**主屏**分辨率；前台模式要求主屏是 16:9，这是唯一的改法
     * 与 setVirtualDisplayResolution 不是一回事：那个改的是后台虚拟屏，改完只影响虚拟屏上的应用
     */
    boolean setForcedDisplaySize(int width, int height) = 18;

    /** 撤掉 setForcedDisplaySize，主屏回到出厂分辨率 */
    boolean clearForcedDisplaySize() = 19;

    // ── 预览 ──
    // 主线程不等远端，同一 binder 上的 oneway 按序送达；后补的 oneway，旧进程多写的 reply 被丢弃，线格式兼容
    oneway void setMonitorSurface(in Surface surface) = 20;

    oneway void setTouchCallback(ITouchEventCallback callback) = 21;

    // ── 预览上的手动操作 ──

    /**
     * contact 是 0..15 的手指槽位，与 MotionEvent 的 pointer id 同义
     * 单指版本占的 30..32 作废不复用：同 id 换签名会让挺过升级的旧进程拿两个 int 解三个 int
     */
    oneway void touchDown(int x, int y, int contact) = 33;

    oneway void touchMove(int x, int y, int contact) = 34;

    oneway void touchUp(int x, int y, int contact) = 35;

    // ── 代授权限 ──

    /**
     * 用特权身份给 app 自己授权，省掉用户逐个点系统页
     *
     * permissions 与返回值都是 PrivilegedGrant 的位掩码，返回实际授到的那些
     * 用位掩码而不是 Parcelable：Parcelable 的线格式跟着 Kotlin 类布局走，
     * app 升级但旧特权进程仍存活时会解不出来（同本文件开头的 transaction id 约定）
     */
    int grantPermissions(String packageName, int uid, int permissions) = 41;

    // ── 目标应用 ──
    boolean isPackageInstalled(String packageName) = 40;

    // ── 执行 ──
    oneway void setRunnerCallback(IMaaRunnerCallback callback) = 50;

    /** payload 是 RunPlanPayload 的 JSON；立即返回是否受理，进度与结果走回调 */
    boolean startRun(String runPlanJson) = 51;

    /** 幂等；未在跑时也返回 true */
    boolean stopRun() = 52;

    boolean isRunning() = 53;

    /** MaaFramework 版本；未加载返回 null */
    String maaVersion() = 54;

    /**
     * MaaGlobalOption_SaveOnError：节点出错时把现场截图落到 logDir/on_error
     * app 每轮 setup 后现读设置再调；框架核心默认 false，不设就永远不存
     */
    boolean setSaveOnError(boolean enabled) = 55;

    /** 看门狗状态：0=IDLE / 1=WATCHING / 2=APP_DIED（目标 app 是否仍在虚拟屏上） */
    int watchdogState() = 60;

    /** 看门狗当下盯着的包名；没有目标时为空串。运行日志要把它写进那句提示里 */
    String watchdogTargetPackage() = 61;

    // ── 亮屏与解锁 ──

    /**
     * 亮屏并解除锁屏；credential 是纯数字 PIN，无凭证锁屏传空串
     * 返回值见 WakeUnlockResult。整段在特权进程内同步完成——息屏后 app 侧协程会被挂起
     */
    int unlock(String credential) = 70;

    /** 设置页自测：先上锁息屏再解一次 */
    int testUnlock(String credential) = 71;

    /** 上锁并息屏；跑完自动熄屏用它 */
    int lockAndSleep() = 72;

    /**
     * 强停虚拟屏上的目标应用；包名取自看门狗运行期反推的那个
     * 放在特权侧而不是让 app 传包名：外壳不维护包名表，运行期只有这边知道
     */
    boolean stopTargetApp() = 73;

    /** 屏幕当前是否亮着；采「本轮开始时手机是不是醒着」用它 */
    boolean isScreenOn() = 74;

    /**
     * 把 controller 的缓存截图落到 [path]，供 focus 模板的 {image} 用
     *
     * 走文件不回传字节：一张 720p PNG 几百 KB，binder 事务缓冲总共才 1MB
     */
    boolean saveCachedImage(String path) = 75;

    /** 把虚拟屏帧缓冲的当前画面存成 PNG 到 [path]；不经 controller，没在跑任务也能截，帧缓冲为空返回 false */
    boolean saveDisplayFrame(String path) = 85;

    // ── 诊断 ──

    /** 任意包的进程退出记录（跨包要 DUMP，shell 自带），JSON 数组，元素是 ProcessExitRecord */
    String getProcessExitRecords(String packageName, long sinceMs, int maxNum) = 86;

    /** 替被杀的上一个特权进程翻系统日志：只留提到它 pid 或进程名前缀的行 */
    String dumpSystemLog(long sinceMs, long untilMs, int pid, String processPrefix) = 87;

    /** 后台虚拟屏的 flag 档位，0 为完整权限，大于 0 是兼容档，没建屏返回 -1 */
    int getVirtualDisplayFlagTier() = 88;

    /** 显示调用卡死时取线程栈：只留在处理 binder 调用或等锁的线程，带 native 采集收尾停在哪一步；不能加锁 */
    String dumpThreads() = 89;

    /** 同 setDisplayPower，但等做完并回结果：17 号是 oneway，改不了签名 */
    boolean setDisplayPowerSync(boolean on) = 90;

    /**
     * 最近一次唤醒解锁（含自测）的步骤与耗时，不含 PIN 与轨迹
     * sinceElapsedMs 为 App 发起解锁时的 elapsedRealtime，更早开始的返回空串
     */
    String getLastWakeTrace(long sinceElapsedMs) = 91;

    /** 指定屏上可见任务的包名，供定时的应用黑名单判定；判不出返回 null */
    List<String> getVisiblePackages(int displayId) = 92;

    /** 当前帧编码成 JPEG 直接回传（长边缩到 1280）；无帧或失败返回 null。完成推送附图用 */
    byte[] captureFrameJpeg(int quality) = 93;

    /** 预览渲染最小帧间隔（ms）；画中画小窗限频到 20 FPS（50ms），默认 16ms */
    oneway void setPreviewMinIntervalMs(int intervalMs) = 94;

    /** 后台虚拟屏状态快照，VirtualDisplayStatus 的 JSON（含 displayId / flagTier / displayGroupId） */
    String getVirtualDisplayStatusJson() = 95;

    /** 同步特权进程原生日志的最低输出级别（android.util.Log.*） */
    oneway void setLogMinPriority(int priority) = 96;

    /** 同步特权进程原生日志的时区偏移（秒） */
    oneway void setLogTzOffsetSeconds(int offsetSec) = 97;

    /** 回捞特权暂存目录下单个日志文件的尾部（受限字节数，UTF-8 安全截断） */
    String readRuntimeLogTail(String fileName, int maxBytes) = 98;

    /** 按已死亡进程 PID 与进程名从 logd 提取原生崩溃 tombstone 块 */
    String dumpCrashLog(int deadPid, String processName, long sinceMs) = 99;

    /** 按需回捞与本应用或指定 PID 相关的 SELinux avc: denied 去重摘要 */
    String dumpAvcDenied(String packageName, in int[] pids) = 100;

    /** 切换后台虚拟屏后端（VirtualDisplayBackendMode.LEGACY / VDM）；已有活跃虚拟屏时拒绝返回 false */
    boolean setVirtualDisplayBackend(int mode) = 101;

    /** 全屏预览手动文本输入：复用 TextInputDispatcher（按键 → 无障碍），返回 TextInputResult 结果码 */
    int injectText(String text) = 102;

    /** 全屏预览手动发送功能键（退格 / 回车 / 返回等），DOWN 失败时仍补 UP 防卡键 */
    boolean sendKey(int keyCode) = 103;

    /** 下发当前已启用的特权侧实验室开关 id 列表 */
    oneway void setLabFlags(in String[] enabledIds) = 104;

    /** App 侧正通过软件屏保 FLAG_KEEP_SCREEN_ON 保持主屏常亮，供 HyperOS 防变暗保活 */
    oneway void setPrimaryScreenKeepOn(boolean enabled) = 105;

    /** 不弹确认直接关机，依赖 shell 自带的 REBOOT 权限；返回关机请求是否成功发出 */
    boolean shutdown() = 106;

    /** 同步定时唤醒守护进程计划（纯文本 ScheduleWakePlan）；空条目将删除计划让守护进程退出 */
    boolean syncScheduleDaemon(String plan) = 107;

    /** 到尾或读不了返回空数组 */
    byte[] readRuntimeLogChunk(String fileName, long offset, int maxBytes) = 108;

    /** 距本进程上次强停该包多少毫秒；没停过或停完又拉起来了返回 -1 */
    long millisSinceForceStop(String packageName) = 109;

    /** App 在前台时置 true：预览停投期间仍给空闲虚拟屏续命，14 / 15 上睡了叫不醒 */
    oneway void setPreviewHeld(boolean held) = 110;

    /** 后台虚拟屏上的目标游戏帧率；未监控返回 -1 */
    float getGameFps() = 76;
    /** app 每轮开始前注册；InputText 里按键打不出来的文本经它交给无障碍写入 */
    oneway void setTextInputSink(ITextInputSink sink) = 77;

    // ── 解锁手势（docs/scheduled-triggers.md）──
    // 录制整段在特权进程里跑：要锁屏、读 /dev/input 原始触摸，app 侧那时多半已被挂起

    /** 开始录制：锁屏息屏 → 亮屏 → 等用户解锁一次；立即返回，结果靠轮询取 */
    oneway void startGestureRecord(int timeoutMs) = 78;

    /** 录制状态快照，GestureRecordResult 的 JSON；终态被读走一次后回到 IDLE */
    String pollGestureRecord() = 79;

    oneway void cancelGestureRecord() = 80;

    /** 按录好的手势解锁；gestureJson 是 UnlockGesture 的 JSON */
    int unlockWithGesture(String gestureJson) = 81;

    /** 设置页自测：先上锁息屏再按手势解一次 */
    int testUnlockGesture(String gestureJson) = 82;

    // ── 系统显示设置 ──

    /** 荣耀「智能分辨率」是否开着（global low_resolution_switch）；开着时后台模式识别会出错 */
    boolean isSmartResolutionEnabled() = 83;

    // ── 运行通知 ──

    /**
     * 断开 / 恢复某个包的联网；只认 com.xiaomi.xmsf，别的包一律拒绝
     *
     * 超级岛的云端鉴权断网即放行，运行通知选「超级岛」时在进度通知期间断开它
     */
    boolean setPackageNetworkingEnabled(String packageName, boolean enabled) = 84;

    /** 项目脚本的结果已经写完，或页面提前结束。 */
    oneway void finishWebView(long id, boolean success) = 111;
}
