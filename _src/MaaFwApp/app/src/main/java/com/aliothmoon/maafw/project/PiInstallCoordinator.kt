package com.aliothmoon.maafw.project

import com.aliothmoon.maafw.MaaDispatchers
import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.config.UserConfigurationStore
import com.aliothmoon.maafw.i18n.UiText
import com.aliothmoon.maafw.i18n.uiTextOf
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import androidx.tracing.trace
import timber.log.Timber
import java.util.concurrent.atomic.AtomicInteger

/** PI 解包的可观测状态；除 [Unpacking] 外几档都是一闪而过，留着是为了状态机完整 */
sealed interface PiInstallState {
    data object NotChecked : PiInstallState

    /** 比对标记的那一下；比一个字符串，快到看不见 */
    data object Checking : PiInstallState

    data class Unpacking(
        val done: Int,
        val total: Int,
        val currentPath: String = "",
    ) : PiInstallState {
        val percent: Int get() = if (total > 0) done * 100 / total else 0
    }

    data object Ready : PiInstallState

    /** [message] 是弹窗正文全文，处理建议按失败类型各自带上 */
    data class Failed(val message: UiText) : PiInstallState
}

/**
 * PI 解包的唯一发起点
 *
 * 从 `ProjectSource` 的读取路径里挪出来的：解包是几十 MB 的搬运，藏在 `read("interface.json")`
 * 背后既没有进度可看，失败还会被记成「interface.json 读取失败」——那个文件本身好好的
 *
 * 调用方须先等到 [PiInstallState.Ready] 再去 `ProjectRepository.reload()`
 */
class PiInstallCoordinator(
    private val installer: PiInstaller,
    private val configurationStore: UserConfigurationStore? = null,
    private val diagnostics: PiUnpackDiagnostics? = null,
) {

    private val _state = MutableStateFlow<PiInstallState>(PiInstallState.NotChecked)
    val state: StateFlow<PiInstallState> = _state.asStateFlow()

    // 解包本身在 PiInstaller 里是 @Synchronized 的；这把锁管的是状态迁移不交错
    private val mutex = Mutex()

    /** 已就绪直接返回，标记对不上才真解包 */
    suspend fun ensureInstalled(): Boolean = install(force = false)

    /** 不看标记的重解；设置页手动重来与失败重试都走这条 */
    suspend fun reinstall(): Boolean = install(force = true)

    private suspend fun install(force: Boolean): Boolean = mutex.withLock {
        if (!force && _state.value == PiInstallState.Ready) return@withLock true
        _state.value = PiInstallState.Checking
        try {
            withContext(MaaDispatchers.IO) {
                // 逐条目写状态，几千项的 PI 就是几千次 SessionUiState 重建，而这几秒
                // 恰好是首屏最挤的时候。解包线程池并发调这里，CAS 只放跨档位的那一次过
                val lastPercent = AtomicInteger(-1)
                val onProgress: PiUnpackProgress = { done, total, path ->
                    if (total > 0) {
                        val percent = done * 100 / total
                        val previous = lastPercent.get()
                        if (percent > previous && lastPercent.compareAndSet(previous, percent)) {
                            _state.value = PiInstallState.Unpacking(done, total, path)
                        }
                    } else if (done == 1 || done % 32 == 0) {
                        _state.value = PiInstallState.Unpacking(done, 0, path)
                    }
                }
                // 段名与 StartupBenchmark.PI_UNPACK_SECTION 是一对，改一处要改两处
                val installed = trace(PI_UNPACK_TRACE) {
                    if (force) installer.reinstall(onProgress) else installer.ensureInstalled(onProgress)
                }
                if (configurationStore != null) {
                    RuntimeTimingDefaults.apply(installed, RuntimeTimingDefaults.read(configurationStore))
                }
            }
            _state.value = PiInstallState.Ready
            withContext(MaaDispatchers.IO) { diagnostics?.clear() }
            PiUnpackGeneration.bump()
            true
        } catch (e: CancellationException) {
            // 调用方被取消不是解包失败；不能把 Checking / Unpacking 留在状态流里，否则弹窗会被锁死
            if (_state.value is PiInstallState.Checking || _state.value is PiInstallState.Unpacking) {
                _state.value = PiInstallState.NotChecked
            }
            throw e
        } catch (e: Exception) {
            Timber.e(e, "PI install failed")
            if (e !is PiArchiveException) {
                // 存储正出着问题，调用方又多在主线程
                withContext(MaaDispatchers.IO) {
                    diagnostics?.recordFailure(
                        trigger = if (force) "reinstall" else "ensureInstalled",
                        error = e,
                    )
                }
            }
            _state.value = PiInstallState.Failed(failureMessage(e))
            false
        }
    }

    /** 包坏了重试没用，得让人换包；读归档出错也不是存储空间的事，只有其余失败才让人去查空间 */
    private fun failureMessage(e: Exception): UiText = when {
        e is PiArchiveException && e.corrupt -> uiTextOf(R.string.pi_install_failed_corrupt)
        e is PiArchiveException -> uiTextOf(R.string.pi_install_failed_read, e.message.orEmpty())
        else -> uiTextOf(R.string.pi_install_failed_message, uiTextOf(R.string.pi_install_error, e.message.orEmpty()))
    }

    private companion object {
        const val PI_UNPACK_TRACE = "MaaPiUnpack"
    }
}
