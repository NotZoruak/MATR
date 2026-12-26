package com.aliothmoon.maafw.notification.provider

import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.i18n.UiText
import com.aliothmoon.maafw.notification.NotificationSettings
import com.aliothmoon.maafw.notification.NotificationSettingsManager
import com.aliothmoon.maafw.util.HttpClientHelper
import io.mockk.coEvery
import io.mockk.coVerify
import io.mockk.mockk
import io.mockk.slot
import kotlinx.coroutines.runBlocking
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.Protocol
import okhttp3.Request
import okhttp3.Response
import okhttp3.ResponseBody.Companion.toResponseBody
import org.junit.Assert.assertEquals
import org.junit.Test

class ServerChanProviderTest {

    private fun send(client: HttpClientHelper, sendKey: String) = runBlocking {
        val manager = mockk<NotificationSettingsManager> {
            coEvery { current() } returns NotificationSettings(serverChanSendKey = sendKey)
        }
        ServerChanProvider(client, manager).send("t", "c")
    }

    private fun okResponse(url: String, body: String = """{"code":0}""") = Response.Builder()
        .request(Request.Builder().url(url).build())
        .protocol(Protocol.HTTP_1_1)
        .code(200)
        .message("OK")
        .body(body.toResponseBody("application/json; charset=utf-8".toMediaType()))
        .build()

    @Test
    fun routesBySendKeyPrefix() {
        val cases = mapOf(
            "scx-12345-AbCdEf" to "https://12345.max.ft07.com/scx-12345-AbCdEf.send",
            "scx-12345678901234567890-AbCdEf" to
                "https://12345678901234567890.max.ft07.com/scx-12345678901234567890-AbCdEf.send",
            " \tscx-12345-AbCdEf\n " to "https://12345.max.ft07.com/scx-12345-AbCdEf.send",
            "sctp12345tAbCdEf" to "https://12345.push.ft07.com/send/sctp12345tAbCdEf.send",
            "SCT12345TAbCdEf" to "https://sctapi.ftqq.com/SCT12345TAbCdEf.send",
            "SCX-12345-AbCdEf" to "https://sctapi.ftqq.com/SCX-12345-AbCdEf.send",
        )
        for ((key, expected) in cases) {
            val client = mockk<HttpClientHelper>()
            val url = slot<String>()
            coEvery { client.postForm(capture(url), any(), any()) } answers { okResponse(url.captured) }

            assertEquals(key, NotificationSendResult.Success, send(client, key))
            assertEquals(key, expected, url.captured)
        }
    }

    @Test
    fun rejectsMalformedScxKeyWithoutSending() {
        val badKeys = listOf(
            "scx-0123-abc",
            "scx-abc-def",
            "scx-1-",
            "scx-1",
            "scx--abc",
            "scx-123456789012345678901-abc",
            "scx-1-abc\ndef",
        )
        for (key in badKeys) {
            val client = mockk<HttpClientHelper>()
            val result = send(client, key)

            val msg = (result as NotificationSendResult.Failed).message as UiText.Resource
            assertEquals(key, R.string.notification_err_serverchan_scx_fmt, msg.resId)
            coVerify(exactly = 0) { client.postForm(any(), any(), any()) }
        }
    }
}
