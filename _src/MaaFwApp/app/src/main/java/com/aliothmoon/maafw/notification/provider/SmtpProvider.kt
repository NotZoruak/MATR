package com.aliothmoon.maafw.notification.provider

import android.content.Context
import androidx.annotation.StringRes
import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.i18n.UiText
import com.aliothmoon.maafw.i18n.uiTextOf
import com.aliothmoon.maafw.notification.NotificationImage
import com.aliothmoon.maafw.notification.NotificationKind
import com.aliothmoon.maafw.notification.NotificationLogLine
import com.aliothmoon.maafw.notification.NotificationSettingsManager
import com.aliothmoon.maafw.notification.toPrefBoolean
import com.aliothmoon.maafw.runner.RunLogKind
import jakarta.activation.DataHandler
import jakarta.mail.Authenticator
import jakarta.mail.Message
import jakarta.mail.PasswordAuthentication
import jakarta.mail.Session
import jakarta.mail.Transport
import jakarta.mail.internet.InternetAddress
import jakarta.mail.internet.MimeBodyPart
import jakarta.mail.internet.MimeMessage
import jakarta.mail.internet.MimeMultipart
import jakarta.mail.util.ByteArrayDataSource
import timber.log.Timber
import java.time.LocalDateTime
import java.time.format.DateTimeFormatter
import java.util.Date
import java.util.Locale
import java.util.Properties

/**
 * SMTP 发信；唯一不走 HTTP 的渠道
 *
 * `Transport.send` 是阻塞的，靠调用方（[com.aliothmoon.maafw.notification.ExternalNotificationService]）
 * 已经在 IO 上跑来兜住。超时全部显式给死：默认是无限等，服务器不回时整条发送协程会一直挂着
 */
class SmtpProvider(
    context: Context,
    private val settingsManager: NotificationSettingsManager,
    /** [UiText] → 成品文本；走 [com.aliothmoon.maafw.i18n.LocalizedTextRenderer] 确保遵循应用内语言 */
    private val renderText: (UiText) -> String,
    private val templateProvider: () -> String = {
        context.applicationContext.resources.openRawResource(R.raw.smtp_email_template)
            .use { it.readBytes().decodeToString() }
    },
    private val clock: () -> LocalDateTime = LocalDateTime::now,
) : NotificationProvider {

    private val appContext = context.applicationContext
    private val template by lazy(templateProvider)

    override val id = "SMTP"

    override val supportsImage = true

    override suspend fun send(title: String, content: String): NotificationSendResult =
        send(title, content, emptyList(), kind = null, image = null)

    override suspend fun send(title: String, content: String, image: NotificationImage): NotificationSendResult =
        send(title, content, emptyList(), kind = null, image = image)

    override suspend fun send(
        title: String,
        body: String,
        logs: List<NotificationLogLine>,
        kind: NotificationKind?,
        image: NotificationImage?,
    ): NotificationSendResult {
        if (image == null) return sendInternal(title, body, logs, kind, image = null)
        // 发信异常含附件超限都归 Transient，Failed 只来自配置校验，重试无用
        val result = sendInternal(title, body, logs, kind, image)
        if (result !is NotificationSendResult.Transient) return result
        Timber.w("%s image send failed, retry without image", id)
        return sendInternal(title, body, logs, kind, image = null)
    }

    private suspend fun sendInternal(
        title: String,
        body: String,
        logs: List<NotificationLogLine>,
        kind: NotificationKind?,
        image: NotificationImage?,
    ): NotificationSendResult {
        val settings = settingsManager.current()
        val server = settings.smtpServer.takeIf { it.isNotBlank() }
            ?: return NotificationSendResult.Failed(
                uiTextOf(R.string.notification_err_smtp_server_empty),
            )
        val port = settings.smtpPort.toIntOrNull()
            ?: return NotificationSendResult.Failed(
                uiTextOf(R.string.notification_err_smtp_port_invalid),
            )
        val from = settings.smtpFrom.takeIf { it.isNotBlank() }
            ?: return NotificationSendResult.Failed(
                uiTextOf(R.string.notification_err_smtp_from_empty),
            )
        val to = settings.smtpTo.takeIf { it.isNotBlank() }
            ?: return NotificationSendResult.Failed(
                uiTextOf(R.string.notification_err_smtp_to_empty),
            )
        val useSsl = settings.smtpUseSsl.toPrefBoolean()
        val requireAuthentication = settings.smtpRequireAuthentication.toPrefBoolean()
        val user = settings.smtpUser
        val password = settings.smtpPassword

        if (requireAuthentication && (user.isBlank() || password.isBlank())) {
            return NotificationSendResult.Failed(
                uiTextOf(R.string.notification_err_smtp_auth_empty),
            )
        }

        val properties = Properties().apply {
            put("mail.transport.protocol", "smtp")
            put("mail.smtp.host", server)
            put("mail.smtp.port", port.toString())
            put("mail.smtp.auth", requireAuthentication.toString())
            put("mail.smtp.ssl.enable", useSsl.toString())
            put("mail.smtp.connectiontimeout", CONNECT_TIMEOUT_MS)
            put("mail.smtp.timeout", READ_TIMEOUT_MS)
            put("mail.smtp.writetimeout", READ_TIMEOUT_MS)
        }

        val authenticator = if (requireAuthentication) {
            object : Authenticator() {
                override fun getPasswordAuthentication() = PasswordAuthentication(user, password)
            }
        } else {
            null
        }

        // 主题不能带换行：MIME 头按行分隔，塞进去等于伪造出一个头（header injection）
        val sanitizedTitle = title.replace("\r", "").replace("\n", "")

        return runCatching {
            val html = buildHtmlBody(sanitizedTitle, renderContent(body, logs), kind)
            val session = Session.getInstance(properties, authenticator)
            val message = MimeMessage(session).apply {
                setFrom(InternetAddress(from))
                setRecipients(Message.RecipientType.TO, InternetAddress.parse(to))
                subject = sanitizedTitle
                sentDate = Date()
                if (image == null) {
                    setContent(html, "text/html; charset=UTF-8")
                } else {
                    setContent(
                        MimeMultipart(
                            MimeBodyPart().apply { setContent(html, "text/html; charset=UTF-8") },
                            MimeBodyPart().apply {
                                dataHandler = DataHandler(ByteArrayDataSource(image.bytes, image.mimeType))
                                fileName = image.fileName
                            },
                        ),
                    )
                }
            }
            Transport.send(message)
            NotificationSendResult.Success
        }.getOrElse {
            Timber.e(it, "SMTP send failed")
            NotificationSendResult.Transient(uiTextOf(R.string.notification_err_network))
        }
    }

    /** 正文与占位值一律转义且单遍替换：用户任务名里出现 `<` 或 `{title}` 不会被解析或二次展开 */
    internal fun buildHtmlBody(title: String, content: String, kind: NotificationKind?): String {
        val label = resolveAppLabel()
        val (chipColor, chipTextRes) = when (kind) {
            NotificationKind.TASK_COMPLETE -> "#1f883d" to R.string.notification_email_chip_task_complete
            NotificationKind.TASK_ERROR, NotificationKind.TASK_COMPLETE_WITH_ERRORS ->
                "#d1242f" to R.string.notification_email_chip_task_error
            null -> "#111214" to R.string.notification_email_chip_notification
        }
        val values = mapOf(
            "lang" to escapeHtml(resolveLanguageTag()),
            "pageTitle" to escapeHtml(renderText(uiTextOf(R.string.notification_email_page_title, label))),
            "appLabel" to escapeHtml(label),
            "subtitle" to str(R.string.notification_email_subtitle),
            "chipColor" to chipColor,
            "chipText" to str(chipTextRes),
            "time" to clock().format(TIME_FORMAT),
            "greeting" to str(R.string.notification_email_hello),
            "title" to escapeHtml(title),
            "content" to content,
            "footerLineOne" to escapeHtml(renderText(uiTextOf(R.string.notification_email_footer_line_one, label))),
            "footerLineTwo" to str(R.string.notification_email_footer_line_two),
            "externalNotification" to str(R.string.notification_email_external_notification),
        )
        return TEMPLATE_TOKEN.replace(template) { values[it.groupValues[1]] ?: it.value }
    }

    internal fun renderContent(body: String, logs: List<NotificationLogLine>): String = buildString {
        append(body.toHtmlLines())
        if (logs.isNotEmpty()) {
            append("<br/><br/>")
            logs.forEachIndexed { index, log ->
                if (index > 0) append("<br/>")
                val (cssClass, color) = logStyle(log.kind)
                append("<span class='log-trace' style='color:#6e7681;'>")
                append(escapeHtml(log.formattedTime)).append("&nbsp; </span>")
                append("<span class='").append(cssClass).append("' style='color:").append(color).append(";'>")
                append(log.content.toHtmlLines()).append("</span>")
            }
        }
    }

    private fun resolveAppLabel(): String = runCatching {
        appContext.applicationInfo?.loadLabel(appContext.packageManager)?.toString()?.takeIf { it.isNotBlank() }
    }.getOrNull() ?: renderText(uiTextOf(R.string.app_name))

    private fun resolveLanguageTag(): String = runCatching {
        appContext.resources?.configuration?.locales?.get(0)?.toLanguageTag()
    }.getOrNull()?.takeIf { it.isNotBlank() } ?: Locale.getDefault().toLanguageTag()

    private fun str(@StringRes id: Int): String = escapeHtml(renderText(uiTextOf(id)))

    private fun String.toHtmlLines(): String = escapeHtml(replace("\r", "")).replace("\n", "<br/>")

    internal companion object {
        const val CONNECT_TIMEOUT_MS = "30000"
        const val READ_TIMEOUT_MS = "60000"
        val TEMPLATE_TOKEN = Regex("""\{([a-zA-Z]+)\}""")
        val TIME_FORMAT: DateTimeFormatter = DateTimeFormatter.ofPattern("yyyy-MM-dd HH:mm")

        /** 按 [RunLogKind] 映射浅色内联色，深色由模板 CSS 类覆盖 */
        fun logStyle(kind: RunLogKind): Pair<String, String> = when (kind) {
            RunLogKind.Info -> "log-info" to "#0b7285"
            RunLogKind.Success -> "log-success" to "#1f883d"
            RunLogKind.Warning -> "log-warning" to "#9a6700"
            RunLogKind.Error, RunLogKind.AgentError -> "log-error" to "#cf222e"
            RunLogKind.Focus, RunLogKind.SpecialFocus -> "log-focus" to "#0969da"
            RunLogKind.Agent, RunLogKind.Verbose -> "log-trace" to "#6e7681"
        }

        fun escapeHtml(text: String): String = buildString(text.length) {
            for (c in text) {
                when (c) {
                    '&' -> append("&amp;")
                    '<' -> append("&lt;")
                    '>' -> append("&gt;")
                    '"' -> append("&quot;")
                    '\'' -> append("&#39;")
                    else -> append(c)
                }
            }
        }
    }
}
