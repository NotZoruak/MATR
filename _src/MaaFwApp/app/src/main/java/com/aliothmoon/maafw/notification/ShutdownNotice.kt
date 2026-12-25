package com.aliothmoon.maafw.notification

import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.os.Build
import androidx.core.app.NotificationCompat
import androidx.core.content.ContextCompat
import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.i18n.UiText
import com.aliothmoon.maafw.i18n.uiTextOf
import timber.log.Timber

/** 关机倒计时与失败通知；取消动作按应用包名动态隔离（适配 .dev 与 profile 包） */
class ShutdownNotice(
    context: Context,
    private val renderText: (UiText) -> String,
) {
    private val appContext = context.applicationContext
    private val manager by lazy { appContext.getSystemService(NotificationManager::class.java) }
    private val cancelAction = "${appContext.packageName}.action.CANCEL_SHUTDOWN"
    private var receiver: BroadcastReceiver? = null

    /** @return false 时通知没弹出来，也就没有取消入口 */
    fun showCountdown(countdownMs: Long, onCancel: () -> Unit): Boolean {
        unregister()
        if (!canShow()) return false
        receiver = object : BroadcastReceiver() {
            override fun onReceive(context: Context, intent: Intent) = onCancel()
        }.also {
            ContextCompat.registerReceiver(
                appContext,
                it,
                IntentFilter(cancelAction),
                ContextCompat.RECEIVER_NOT_EXPORTED,
            )
        }
        val cancel = PendingIntent.getBroadcast(
            appContext,
            NOTIFY_ID,
            Intent(cancelAction).setPackage(appContext.packageName),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
        )
        return post(
            builder(R.string.shutdown_countdown_title, R.string.shutdown_countdown_text)
                .setWhen(System.currentTimeMillis() + countdownMs)
                .setShowWhen(true)
                .setUsesChronometer(true)
                .setChronometerCountDown(true)
                // 13 及以下的常驻通知划不掉，与「划掉也会取消」对不上
                .setOngoing(Build.VERSION.SDK_INT >= Build.VERSION_CODES.UPSIDE_DOWN_CAKE)
                .setCategory(NotificationCompat.CATEGORY_ALARM)
                .setDeleteIntent(cancel)
                .addAction(0, renderText(uiTextOf(R.string.shutdown_cancel)), cancel),
        )
    }

    fun showFailed() {
        unregister()
        post(
            builder(R.string.shutdown_failed_title, R.string.shutdown_failed_text)
                .setAutoCancel(true)
                .setCategory(NotificationCompat.CATEGORY_ERROR),
        )
    }

    fun dismiss() {
        unregister()
        runCatching { manager?.cancel(NOTIFY_ID) }
    }

    fun dismissStale(): Boolean = runCatching {
        val nm = manager ?: return false
        val stale = nm.activeNotifications.any { it.id == NOTIFY_ID && it.notification.category == NotificationCompat.CATEGORY_ALARM }
        if (stale) nm.cancel(NOTIFY_ID)
        stale
    }.getOrDefault(false)

    private fun canShow(): Boolean {
        val nm = manager ?: return false
        ensureChannel(nm)
        return nm.areNotificationsEnabled() &&
            nm.getNotificationChannel(CHANNEL_ID)?.importance != NotificationManager.IMPORTANCE_NONE
    }

    private fun ensureChannel(nm: NotificationManager) = nm.createNotificationChannel(
        NotificationChannel(
            CHANNEL_ID,
            renderText(uiTextOf(R.string.shutdown_channel_name)),
            NotificationManager.IMPORTANCE_HIGH,
        ).apply { description = renderText(uiTextOf(R.string.shutdown_channel_desc)) },
    )

    private fun builder(titleRes: Int, textRes: Int): NotificationCompat.Builder {
        val text = renderText(uiTextOf(textRes))
        return NotificationCompat.Builder(appContext, CHANNEL_ID)
            .setSmallIcon(R.drawable.ic_notification)
            .setContentTitle(renderText(uiTextOf(titleRes)))
            .setContentText(text)
            .setStyle(NotificationCompat.BigTextStyle().bigText(text))
            .setPriority(NotificationCompat.PRIORITY_HIGH)
            // 单独成组：MIUI 会把它和「任务已结束」折在一起，取消按钮要展开两层才点得到
            .setGroup(CHANNEL_ID)
    }

    private fun post(builder: NotificationCompat.Builder): Boolean {
        val nm = manager ?: return false
        return try {
            ensureChannel(nm)
            nm.notify(NOTIFY_ID, builder.build())
            true
        } catch (e: Exception) {
            Timber.e(e, "ShutdownNotice: notify failed")
            false
        }
    }

    private fun unregister() {
        receiver?.let { runCatching { appContext.unregisterReceiver(it) } }
        receiver = null
    }

    private companion object {
        const val CHANNEL_ID = "device_shutdown"
        const val NOTIFY_ID = 9008
    }
}
