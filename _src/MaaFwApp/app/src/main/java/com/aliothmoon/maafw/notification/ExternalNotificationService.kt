package com.aliothmoon.maafw.notification

import com.aliothmoon.maafw.MaaDispatchers
import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.i18n.UiText
import com.aliothmoon.maafw.i18n.uiTextOf
import com.aliothmoon.maafw.notification.provider.NotificationProvider
import com.aliothmoon.maafw.notification.provider.NotificationSendResult
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.async
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.asSharedFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull
import timber.log.Timber
import java.util.concurrent.CopyOnWriteArraySet

/**
 * 把一条消息投给全部已启用的推送渠道
 *
 */
class ExternalNotificationService(
    private val settingsManager: NotificationSettingsManager,
    providerList: List<NotificationProvider>,
    private val scope: CoroutineScope,
) {

    private val providers = providerList.associateBy(NotificationProvider::id)
    private val pendingSends = CopyOnWriteArraySet<Job>()

    private val _feedbackMessages = MutableSharedFlow<UiText>(extraBufferCapacity = 16)
    val feedbackMessages: SharedFlow<UiText> = _feedbackMessages.asSharedFlow()

    fun send(
        title: String,
        content: String,
        image: NotificationImage? = null,
        logs: List<NotificationLogLine> = emptyList(),
        kind: NotificationKind? = null,
    ) {
        val job = scope.launch(MaaDispatchers.IO) {
            dispatch(title, content, logs = logs, kind = kind, isTest = false, image = image)
        }
        pendingSends += job
        job.invokeOnCompletion { pendingSends -= job }
    }

    /** 等待在途的外发推送结束（关机前冲刷）；超时不抛异常 */
    suspend fun awaitPendingSends(timeoutMs: Long) {
        val snapshot = pendingSends.toList()
        if (snapshot.isEmpty()) return
        withTimeoutOrNull(timeoutMs) {
            snapshot.forEach { it.join() }
        }
    }

    /** 已启用的渠道里有能发图的，截图才有去处 */
    suspend fun hasImageChannel(): Boolean =
        settingsManager.current().enabledProviderIds().any { providers[it]?.supportsImage == true }

    fun sendTest(title: String, content: String) {
        scope.launch(MaaDispatchers.IO) {
            dispatch(title, content, logs = emptyList(), kind = null, isTest = true, image = null)
        }
    }

    private suspend fun dispatch(
        title: String,
        body: String,
        logs: List<NotificationLogLine>,
        kind: NotificationKind?,
        isTest: Boolean,
        image: NotificationImage?,
    ) {
        val enabledIds = settingsManager.current().enabledProviderIds()
        if (enabledIds.isEmpty()) {
            if (isTest) _feedbackMessages.tryEmit(uiTextOf(R.string.notification_feedback_no_channel))
            return
        }

        val prefixedTitle = "$TITLE_PREFIX $title"

        // 各渠道并发发：一个慢或超时不该拖住后面的，带结束截图时每家还要传一两百 KB。结果仍按启用顺序报
        val sent = coroutineScope {
            enabledIds.mapNotNull { id ->
                val provider = providers[id]
                if (provider == null) {
                    // 渠道被下架或 id 改过，盘上留着旧值；跳过而不是报错，别让一个陈旧条目挡住其余渠道
                    Timber.w("unknown notification provider: %s", id)
                    return@mapNotNull null
                }
                id to async { sendOne(id, provider, prefixedTitle, body, logs, kind, image) }
            }.map { (id, result) -> id to result.await() }
        }

        for ((id, result) in sent) {
            when (result) {
                NotificationSendResult.Success ->
                    if (isTest) {
                        _feedbackMessages.tryEmit(
                            uiTextOf(R.string.notification_feedback_send_success, id),
                        )
                    }

                is NotificationSendResult.Failed -> {
                    Timber.w("notification provider %s failed", id)
                    emitFailure(id, result.message)
                }

                // 网络抖动只在测试时报：自动推送里报它等于每次断网都弹一次
                is NotificationSendResult.Transient -> {
                    Timber.w("notification provider %s transient failure", id)
                    if (isTest) emitFailure(id, result.message)
                }
            }
        }
    }

    private suspend fun sendOne(
        id: String,
        provider: NotificationProvider,
        title: String,
        body: String,
        logs: List<NotificationLogLine>,
        kind: NotificationKind?,
        image: NotificationImage?,
    ): NotificationSendResult = runCatching {
        provider.send(title, body, logs, kind, image)
    }.getOrElse {
        Timber.e(it, "notification provider %s threw", id)
        NotificationSendResult.Transient(uiTextOf(R.string.notification_err_network))
    }

    private fun emitFailure(id: String, message: UiText) {
        _feedbackMessages.tryEmit(
            uiTextOf(R.string.common_with_detail, uiTextOf(R.string.notification_feedback_send_failed, id), message),
        )
    }

    private companion object {
        /** 多个应用共用一条推送渠道时，看得出这条是谁发的 */
        const val TITLE_PREFIX = "[MaaFwApp]"
    }
}
