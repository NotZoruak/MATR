package com.aliothmoon.maafw.log

import android.annotation.SuppressLint
import android.util.Log
import com.aliothmoon.maafw.BuildConfig
import timber.log.Timber

/**
 * 统一日志树：经 `android.util.Log` 写入 logcat，同时由 `libmeowlog` 进程内钩子落盘
 *
 * 钩子失效（例如设备拦截）时自动退回 [AppLogWriter.writeDirect]，仍把 W 以上或调试模式全量写入 `app.log`
 */
class AppLogTree(
    private val writer: AppLogWriter,
    private val verbose: () -> Boolean,
) : Timber.DebugTree() {

    override fun createStackElementTag(element: StackTraceElement): String {
        val simple = element.className.substringAfterLast('.')
        val tag = when {
            // 顶层函数编成 XxxKt，匿名类与 lambda 编成 Xxx$1
            simple.endsWith("Kt") -> simple.dropLast(2)
            simple.contains('$') -> simple.substringBefore('$')
            else -> simple
        }
        return tag.take(MAX_TAG_LENGTH)
    }

    override fun isLoggable(tag: String?, priority: Int): Boolean =
        BuildConfig.DEBUG || priority >= Log.WARN || verbose()

    // 带异常时 Timber 已把整条 Caused by 链拼进 message，再转交 t 就是两遍堆栈
    @SuppressLint("LogNotTimber")
    override fun log(priority: Int, tag: String?, message: String, t: Throwable?) {
        val logTag = tag ?: "MaaFw"
        if (priority == Log.ASSERT) Log.wtf(logTag, message) else Log.println(priority, logTag, message)
        if (!NativeLogLib.isLiblogHooked() && (priority >= Log.WARN || verbose())) {
            writer.ensureInitialized()
            if (!NativeLogLib.isLiblogHooked()) {
                writer.writeDirect(priority, logTag, message)
            }
        }
    }

    private companion object {
        const val MAX_TAG_LENGTH = 23
    }
}

class LogTreeHolder(
    private val writer: AppLogWriter,
    private val verbose: () -> Boolean,
) {

    fun setup() {
        writer.setup()
        Timber.uprootAll()
        Timber.plant(AppLogTree(writer, verbose))
    }
}
