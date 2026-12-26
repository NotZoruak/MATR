package com.aliothmoon.maafw.ui.components

import android.webkit.JsPromptResult
import android.webkit.JsResult
import android.webkit.WebChromeClient
import android.webkit.WebView
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.material3.OutlinedTextField
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.theme.MaaIcons
import okhttp3.HttpUrl.Companion.toHttpUrlOrNull

/** 接管网页脚本的弹窗：不接管时 WebView 弹系统对话框，圆角与颜色都不跟应用主题 */
internal class WebPageDialogs : WebChromeClient() {
    class Request(
        url: String,
        /** null 表示网页要拦住离开 */
        val message: String?,
        private val result: JsResult,
        val cancellable: Boolean = true,
        /** 非 null 时是 prompt 输入框的初值 */
        val input: String? = null,
    ) {
        val origin: String = url.toHttpUrlOrNull()?.origin() ?: url

        fun reply(text: String?) = when {
            text == null -> result.cancel()
            result is JsPromptResult -> result.confirm(text)
            else -> result.confirm()
        }
    }

    var current by mutableStateOf<Request?>(null)
        private set

    override fun onJsAlert(view: WebView, url: String, message: String, result: JsResult) =
        show(Request(url, message, result, cancellable = false))

    override fun onJsConfirm(view: WebView, url: String, message: String, result: JsResult) =
        show(Request(url, message, result))

    override fun onJsPrompt(
        view: WebView, url: String, message: String, defaultValue: String?, result: JsPromptResult,
    ) = show(Request(url, message, result, input = defaultValue.orEmpty()))

    override fun onJsBeforeUnload(view: WebView, url: String, message: String?, result: JsResult) =
        show(Request(url, null, result))

    /** [text] 为 null 是取消；连点两下时第二下不能落到网页紧接着弹出的下一个上 */
    fun reply(request: Request, text: String?) {
        if (current !== request) return
        current = null
        request.reply(text)
    }

    /** 不回复的话网页脚本一直停在弹窗那一句 */
    fun cancel() {
        current?.let { reply(it, null) }
    }

    private fun show(request: Request): Boolean {
        cancel()
        current = request
        return true
    }
}

@Composable
internal fun WebPageDialog(dialogs: WebPageDialogs) {
    val request = dialogs.current ?: return
    var input by remember(request) { mutableStateOf(request.input.orEmpty()) }
    MaaPromptDialog(
        title = request.origin,
        message = request.message ?: stringResource(R.string.web_action_leave),
        icon = MaaIcons.Info,
        confirmText = stringResource(R.string.dialog_confirm),
        onConfirm = { dialogs.reply(request, input) },
        onDismissRequest = { dialogs.reply(request, null) },
        dismissText = if (request.cancellable) stringResource(R.string.dialog_cancel) else null,
        dismissOnOutsideClick = true,
        content = {
            if (request.input != null) {
                OutlinedTextField(
                    value = input,
                    onValueChange = { input = it },
                    singleLine = true,
                    modifier = Modifier.fillMaxWidth().textFieldHeightCap(),
                )
            }
        },
    )
}
