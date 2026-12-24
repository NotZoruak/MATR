package com.aliothmoon.maafw.schedule

import android.content.Context
import com.aliothmoon.maafw.MaaDispatchers
import com.aliothmoon.maafw.domain.UnlockGesture
import com.aliothmoon.maafw.domain.UnlockGestureJson
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import timber.log.Timber
import java.io.File

/** 解锁 hook 只要 JSON 与录制时间，抽出来好在单测里换掉 */
interface UnlockGestureReader {
    /** 没录过返回空串 */
    suspend fun readJson(): String

    /** 录制落盘的时刻；没录过或读不到为 null */
    suspend fun recordedAtMs(): Long?
}

/**
 * 录制的解锁手势（移植自 MaaMeow）
 *
 * 单独落文件而不进 DataStore：轨迹有几 KB，塞进 AppSettings 会让每次设置变更都跟着解析一遍；
 * 落在 app 私有目录也顺带保证它不会随配置导出——轨迹等价于锁屏凭证，
 * 同理 backup_rules / data_extraction_rules 把这个目录排除在系统备份之外。
 * 特权进程读不到这个目录，回放时由 app 把 JSON 经 binder 递过去
 */
class UnlockGestureStore(private val context: Context) : UnlockGestureReader {

    private val scope = CoroutineScope(SupervisorJob() + MaaDispatchers.IO)
    private val writeMutex = Mutex()

    private val gestureFile: File
        get() = File(File(context.filesDir, DIR_NAME), FILE_NAME)

    private val _gesture = MutableStateFlow<UnlockGesture?>(null)

    /** 已录制的手势；未录制为 null */
    val gesture: StateFlow<UnlockGesture?> = _gesture.asStateFlow()

    init {
        scope.launch { _gesture.value = read() }
    }

    /**
     * 先写临时文件再改名：写到一半被杀，盘上留的仍是上一份完整轨迹
     *
     * 写失败不更新 [gesture]：否则界面显示已录、回放也从内存拿，进程一死才发现盘上没有
     * @return 是否落盘成功
     */
    suspend fun save(gesture: UnlockGesture): Boolean {
        val saved = writeMutex.withLock {
            withContext(MaaDispatchers.IO) {
                runCatching {
                    val file = gestureFile
                    file.parentFile?.mkdirs()
                    val tmp = File(file.parentFile, "$FILE_NAME.tmp")
                    tmp.writeText(UnlockGestureJson.encodeToString(UnlockGesture.serializer(), gesture))
                    check(tmp.renameTo(file)) { "rename to ${file.name} failed" }
                }.onFailure { Timber.e(it, "save unlock gesture failed") }.isSuccess
            }
        }
        if (saved) _gesture.value = gesture
        return saved
    }

    suspend fun clear() {
        writeMutex.withLock {
            withContext(MaaDispatchers.IO) {
                runCatching { gestureFile.delete() }
                    .onFailure { Timber.w(it, "clear unlock gesture failed") }
            }
        }
        _gesture.value = null
    }

    override suspend fun readJson(): String = withContext(MaaDispatchers.IO) {
        val gesture = _gesture.value ?: read() ?: return@withContext ""
        UnlockGestureJson.encodeToString(UnlockGesture.serializer(), gesture)
    }

    /** 轨迹里不存录制时间，取文件修改时间：写盘是 tmp + rename，写失败不动旧文件，与内存那份对得上 */
    override suspend fun recordedAtMs(): Long? = withContext(MaaDispatchers.IO) {
        gestureFile.takeIf { it.isFile }?.lastModified()?.takeIf { it > 0 }
    }

    private suspend fun read(): UnlockGesture? = withContext(MaaDispatchers.IO) {
        val file = gestureFile
        if (!file.isFile) return@withContext null
        val text = runCatching { file.readText() }.getOrElse {
            Timber.w(it, "unlock gesture unreadable")
            return@withContext null
        }
        UnlockGesture.parseOrNull(text) { Timber.w(it) }
    }

    private companion object {
        const val DIR_NAME = "unlock"
        const val FILE_NAME = "gesture.json"
    }
}
