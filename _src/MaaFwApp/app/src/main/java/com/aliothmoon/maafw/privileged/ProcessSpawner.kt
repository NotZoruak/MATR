package com.aliothmoon.maafw.privileged

import com.aliothmoon.maafw.util.userIdOf
import timber.log.Timber
/** 提权进程的拉起方式（su / Shizuku newProcess），与服务规格解耦 */
interface ProcessSpawner {

    /** 当前通道是否可能以 uid 0 执行；明确为非 root（如 Shizuku adb）时可跳过一次性 uid 0 属主修复 */
    fun mayRunAsRoot(): Boolean = true

    /** 包成完整 shell 命令：后台化（退出状态丢）或前台 exec（可探活） */
    fun wrapCommand(launcherPath: String, invocation: String): String

    /** 执行拉起，失败抛异常；返回探活句柄，拉起方式不支持探活时返回 null */
    fun spawn(command: String): SpawnHandle?

    /** 同步跑完一条命令再返回 stdout，避免与下一次拉起交错；失败抛异常 */
    fun run(command: String): List<String>

    fun killResidual(processName: String) {
        runCatching { run(killByNameCommand(processName)) }
            .onFailure { Timber.w(it, "kill residual %s failed", processName) }
    }

    /** 同名进程及其已运行时长，查不了返回空 */
    fun findProcesses(processName: String): List<ResidualProcess> =
        runCatching { parseProcesses(run(findProcessesCommand(processName))) }
            .onFailure { Timber.w(it, "find %s failed", processName) }
            .getOrDefault(emptyList())

    /** 按 pid 硬杀：被 SIGSTOP 停住的也杀得掉 */
    fun forceKill(pids: List<Int>) {
        runCatching { run(forceKillCommand(pids)) }
            .onFailure { Timber.w(it, "force kill %s failed", pids) }
    }

    /** 回捞特权目录日志文件尾部，不支持或文件不存在时返回 null */
    fun readFileTail(path: String, maxBytes: Int = 32_768): String? =
        runCatching { run(readFileTailCommand(path, maxBytes)).joinToString("\n").ifBlank { null } }
            .getOrNull()
}

data class ResidualProcess(val pid: Int, val elapsed: String)

interface SpawnHandle {

    fun isAlive(): Boolean

    fun exitCode(): Int?
}

class ProcessExitedException(val exitCode: Int?) :
    IllegalStateException("launcher exited early code=${exitCode ?: "?"}")

internal fun shellQuote(value: String): String = "'${value.replace("'", "'\"'\"'")}'"

/**
 * root 执行时把 [dir] 下不归 shell 的条目修回 2000：root 建的目录降到 shell 后写不进去
 * 以 shell 身份执行时没权限也用不着，直接跳过；`-h` 改链接本身，不跟进链接指向的文件
 */
internal fun shellOwnershipRepairCommand(dir: String): String =
    $$"[ \"$(id -u)\" = 0 ] && find $${shellQuote(dir)} ! -user 2000 -exec chown -h 2000:2000 {} + 2>/dev/null"

internal const val EXTERNAL_FILES_REPAIRED_MARKER = "MAAFW_EXT_UID0_REPAIRED"

/** 1736e50d 一次性属主修复的计划删除版本（当前 0.3.x 后两个小版本）；到期由单测提醒整块移除 */
internal const val EXTERNAL_FILES_REPAIR_REMOVABLE_SINCE = "0.5.0"

/**
 * root 拉起时把外部私有目录下遗留的 uid 0 条目修回 App 与 shell 共用可写
 *
 * 旧版 Android 14+ 留 root 时特权进程与 agent child 以 uid 0 写过 pi/debug/、log/；
 * 降到 shell 后既不能改成 2000（App 自己会丢读写删权限），也不能走 /storage/emulated（root 模式的
 * Shizuku 已在 init 命名空间，FUSE 会拦 chown），所以优先走底层 /data/media 并补组写位。
 * 单个条目失败不拖累其余：权限没补上的不 chown，留在 uid 0 等下次 root 拉起再修。
 * 仅在确实以 uid 0 且目标目录存在、复查已无 uid 0 条目时回显 [EXTERNAL_FILES_REPAIRED_MARKER]，由 App 侧据此落一次性标记
 */
internal fun externalFilesRepairCommand(externalFilesDir: String, packageName: String, appUid: Int): String {
    val mediaDir = "/data/media/${userIdOf(appUid)}/Android/data/$packageName/files"
    return $$"[ \"$(id -u)\" = 0 ] && { " +
        $$"d=$${shellQuote(mediaDir)}; [ -d \"$d\" ] || d=$${shellQuote(externalFilesDir)}; " +
        $$"[ -d \"$d\" ] && { " +
        $$"g=$(stat -c %g \"$d\" 2>/dev/null); case \"$g\" in \"\"|0) g=1078 ;; esac; " +
        $$"find \"$d\" -user 0 ! -type l -exec chmod ug+rwX {} + 2>/dev/null; " +
        $$"find \"$d\" -user 0 \\( -type l -o -type d -perm -770 -o ! -type d -perm -660 \\) " +
        $$"-exec chown -h \"$$appUid:$g\" {} + 2>/dev/null; " +
        $$"r=$(find \"$d\" -user 0 2>/dev/null) && [ -z \"$r\" ] && " +
        $$"echo $$EXTERNAL_FILES_REPAIRED_MARKER; }; }"
}

/** ART 收到 SIGTERM 直接退出，不跑 shutdown hook；留下的副作用由 launcher 父进程按恢复日志撤 */
internal fun killByNameCommand(processName: String): String =
    "kill $(pidof ${shellQuote(processName)}) 2>/dev/null"

/** 没有同名进程时 pidof 失败、无输出 */
internal fun findProcessesCommand(processName: String): String =
    "p=$(pidof ${shellQuote(processName)}) && ps -o PID,ETIME -p \${p// /,}"

/** 跳过表头，取 PID 与 ETIME 两列 */
internal fun parseProcesses(lines: List<String>): List<ResidualProcess> = lines.mapNotNull { line ->
    val cols = line.trim().split(Regex("\\s+"))
    val pid = cols.firstOrNull()?.toIntOrNull() ?: return@mapNotNull null
    ResidualProcess(pid, cols.getOrNull(1).orEmpty())
}

internal fun forceKillCommand(pids: List<Int>): String = "kill -9 ${pids.joinToString(" ")} 2>/dev/null"

internal fun readFileTailCommand(path: String, maxBytes: Int): String =
    "tail -c $maxBytes ${shellQuote(path)} 2>/dev/null"
