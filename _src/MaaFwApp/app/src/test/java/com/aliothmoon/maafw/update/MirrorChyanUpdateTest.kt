package com.aliothmoon.maafw.update

import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.i18n.uiTextFromFramework
import com.aliothmoon.maafw.i18n.uiTextOf
import okhttp3.HttpUrl.Companion.toHttpUrl
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class MirrorChyanUpdateTest {

    private fun api(gateway: RecordingHttpClientHelper) =
        MirrorChyanLatestApi(helper = gateway.mock)

    private fun client(gateway: RecordingHttpClientHelper) = MirrorChyanUpdateClient(api(gateway))

    private fun checkRequest(
        currentVersion: String = "1.0.0",
        channel: UpdateChannel = UpdateChannel.STABLE,
        abi: AndroidAbi = AndroidAbi.ARM64,
    ) = UpdateCheckRequest(
        source = UpdateSource.MIRRORCHYAN,
        currentVersion = currentVersion,
        mirrorchyanRid = "M9A",
        channel = channel,
        abi = abi,
    )

    private fun resolveRequest(
        currentVersion: String = "1.0.0",
        channel: UpdateChannel = UpdateChannel.STABLE,
        abi: AndroidAbi = AndroidAbi.ARM64,
        mirrorchyanCdk: String? = null,
    ) = UpdateResolveRequest(
        source = UpdateSource.MIRRORCHYAN,
        currentVersion = currentVersion,
        mirrorchyanRid = "M9A",
        channel = channel,
        abi = abi,
        mirrorchyanCdk = mirrorchyanCdk,
    )

    private val apkPayload = """
        {
          "code": 0,
          "msg": "ok",
          "data": {
            "version_name": "v1.1.0",
            "url": "https://example.com/M9A-v1.1.0.apk",
            "sha256": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
            "release_note": "Fixed things"
          }
        }
    """.trimIndent()

    /** 第二次请求把 current_version 写成最新版本：已是最新时服务端不签发下载地址，不占下载次数 */
    @Test
    fun `verify cdk asks as the latest version and reads the expiry`() = runBlocking {
        val gateway = RecordingHttpClientHelper(
            FakeHttpResponse(200, apkPayload),
            FakeHttpResponse(200, """{"code":0,"data":{"version_name":"v1.1.0","cdk_expired_time":1900000000}}"""),
        )

        val result = client(gateway).verifyCdk(
            CdkVerifyRequest(cdk = "abc", currentVersion = "1.0.0", abi = AndroidAbi.ARM64, mirrorchyanRid = "M9A"),
        )

        assertEquals(CdkVerification.Valid(1_900_000_000L), result)
        val (anonymous, withCdk) = gateway.requests.map { it.first.toHttpUrl() }
        assertNull(anonymous.queryParameter("cdk"))
        assertEquals("abc", withCdk.queryParameter("cdk"))
        assertEquals("v1.1.0", withCdk.queryParameter("current_version"))
    }

    @Test
    fun `verify cdk separates rejections from network trouble`() = runBlocking {
        val latest = """{"code":0,"data":{"version_name":"v1.1.0"}}"""
        val rejected = RecordingHttpClientHelper(
            FakeHttpResponse(200, latest),
            FakeHttpResponse(403, """{"code":7002,"msg":"invalid"}"""),
        )
        val request = CdkVerifyRequest(cdk = "abc", currentVersion = "1.0.0", abi = AndroidAbi.ARM64, mirrorchyanRid = "M9A")
        assertEquals(CdkVerification.Rejected(UpdateCheckFailure.CDK_INVALID), client(rejected).verifyCdk(request))

        val down = RecordingHttpClientHelper(FakeHttpResponse(500, "oops"))
        assertEquals(CdkVerification.Unverified, client(down).verifyCdk(request))
    }

    @Test
    fun `check reports version and release note without url`() = runBlocking {
        val gateway = RecordingHttpClientHelper(FakeHttpResponse(200, apkPayload))

        assertEquals(
            UpdateCheckResult.UpdateAvailable(
                source = UpdateSource.MIRRORCHYAN,
                info = UpdateInfo(version = "v1.1.0", releaseNotes = "Fixed things"),
            ),
            client(gateway).check(checkRequest()),
        )
        // 检查永远匿名：cdk 不进 query
        assertEquals(null, gateway.requests.single().first.toHttpUrl().queryParameter("cdk"))
    }

    @Test
    fun `check sends android query`() = runBlocking {
        val gateway = RecordingHttpClientHelper(
            FakeHttpResponse(200, """{"code":0,"data":{"version_name":"1.0.0"}}"""),
        )

        client(gateway).check(checkRequest())

        val parsedUrl = gateway.requests.single().first.toHttpUrl()
        assertEquals("M9A", parsedUrl.pathSegments[2])
        assertEquals("stable", parsedUrl.queryParameter("channel"))
        assertEquals("1.0.0", parsedUrl.queryParameter("current_version"))
        assertEquals("android", parsedUrl.queryParameter("os"))
        assertEquals("arm64", parsedUrl.queryParameter("arch"))
        assertEquals("MaaFwApp", parsedUrl.queryParameter("user_agent"))
    }

    @Test
    fun `same version is up to date`() = runBlocking {
        val gateway = RecordingHttpClientHelper(
            FakeHttpResponse(200, """{"code":0,"data":{"version_name":"1.0.0","url":"https://example.com/app.apk"}}"""),
        )

        assertEquals(
            UpdateCheckResult.UpToDate(UpdateSource.MIRRORCHYAN, "1.0.0"),
            client(gateway).check(checkRequest()),
        )
    }

    @Test
    fun `missing rid fails before network`() = runBlocking {
        val gateway = RecordingHttpClientHelper()

        val result = client(gateway).check(checkRequest().copy(mirrorchyanRid = " "))

        assertEquals(
            UpdateCheckResult.SourceFailed(UpdateSource.MIRRORCHYAN, UpdateCheckFailure.MISSING_CONFIGURATION),
            result,
        )
        assertTrue(gateway.requests.isEmpty())
    }

    @Test
    fun `resource business error maps to resource not found`() = runBlocking {
        val gateway = RecordingHttpClientHelper(
            FakeHttpResponse(200, """{"code":8001,"msg":"resource not found"}"""),
        )

        assertEquals(
            UpdateCheckResult.SourceFailed(
                UpdateSource.MIRRORCHYAN,
                UpdateCheckFailure.RESOURCE_NOT_FOUND,
            ),
            client(gateway).check(checkRequest(abi = AndroidAbi.UNIVERSAL)),
        )
    }

    @Test
    fun `http 404 with business code 8001 still maps to resource not found`() = runBlocking {
        val gateway = RecordingHttpClientHelper(
            FakeHttpResponse(404, """{"code":8001,"msg":"resource not found"}"""),
        )

        assertEquals(
            UpdateCheckResult.SourceFailed(
                UpdateSource.MIRRORCHYAN,
                UpdateCheckFailure.RESOURCE_NOT_FOUND,
            ),
            client(gateway).check(checkRequest(abi = AndroidAbi.UNIVERSAL)),
        )
    }

    @Test
    fun `http failure without business code keeps http reason`() = runBlocking {
        val gateway = RecordingHttpClientHelper(FakeHttpResponse(502, "Bad Gateway"))

        assertEquals(
            UpdateCheckResult.SourceFailed(
                UpdateSource.MIRRORCHYAN,
                UpdateCheckFailure.HTTP,
                detail = uiTextOf(R.string.update_detail_http_status, 502),
            ),
            client(gateway).check(checkRequest()),
        )
    }

    @Test
    fun `resolve returns url digest and trimmed cdk`() = runBlocking {
        val gateway = RecordingHttpClientHelper(FakeHttpResponse(200, apkPayload))

        assertEquals(
            UpdateResolveResult.Resolved(
                ResolvedUpdate(
                    source = UpdateSource.MIRRORCHYAN,
                    version = "v1.1.0",
                    downloadUrl = "https://example.com/M9A-v1.1.0.apk",
                    sha256 = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                ),
            ),
            client(gateway).resolve(resolveRequest(mirrorchyanCdk = " cdk-value ")),
        )
        assertEquals(
            "cdk-value",
            gateway.requests.single().first.toHttpUrl().queryParameter("cdk"),
        )
    }

    @Test
    fun `cdk business codes map to specific reasons on resolve`() = runBlocking {
        suspend fun resolveWith(code: Int, msg: String): UpdateResolveResult {
            val gateway = RecordingHttpClientHelper(
                FakeHttpResponse(403, """{"code":$code,"msg":"$msg"}"""),
            )
            return client(gateway).resolve(resolveRequest(mirrorchyanCdk = "cdk-value"))
        }

        assertEquals(
            UpdateResolveResult.Failed(
                UpdateSource.MIRRORCHYAN,
                UpdateCheckFailure.CDK_INVALID,
            ),
            resolveWith(7002, "invalid cdk"),
        )
        assertEquals(
            UpdateResolveResult.Failed(
                UpdateSource.MIRRORCHYAN,
                UpdateCheckFailure.CDK_QUOTA_EXHAUSTED,
            ),
            resolveWith(7003, "quota exhausted"),
        )
        assertEquals(
            UpdateResolveResult.Failed(
                UpdateSource.MIRRORCHYAN,
                UpdateCheckFailure.CDK_EXPIRED,
            ),
            resolveWith(7001, "expired"),
        )
    }

    @Test
    fun `unknown business code carries server message verbatim`() = runBlocking {
        val gateway = RecordingHttpClientHelper(
            FakeHttpResponse(500, """{"code":9999,"msg":"something exploded"}"""),
        )

        assertEquals(
            UpdateCheckResult.SourceFailed(
                UpdateSource.MIRRORCHYAN,
                UpdateCheckFailure.UNKNOWN,
                detail = uiTextFromFramework("something exploded"),
            ),
            client(gateway).check(checkRequest()),
        )
    }

    @Test
    fun `invalid arch business code maps to invalid arch`() = runBlocking {
        val gateway = RecordingHttpClientHelper(
            FakeHttpResponse(400, """{"code":8003,"msg":"invalid arch"}"""),
        )

        assertEquals(
            UpdateCheckResult.SourceFailed(
                UpdateSource.MIRRORCHYAN,
                UpdateCheckFailure.INVALID_ARCH,
            ),
            client(gateway).check(checkRequest(abi = AndroidAbi.UNIVERSAL)),
        )
    }

    @Test
    fun `extensionless download url resolves`() = runBlocking {
        val gateway = RecordingHttpClientHelper(
            FakeHttpResponse(
                200,
                """{"code":0,"data":{"version_name":"1.1.0","url":"https://mirrorchyan.com/api/resources/download/token","sha256":"abc"}}""",
            ),
        )

        assertEquals(
            UpdateResolveResult.Resolved(
                ResolvedUpdate(
                    source = UpdateSource.MIRRORCHYAN,
                    version = "1.1.0",
                    downloadUrl = "https://mirrorchyan.com/api/resources/download/token",
                    sha256 = "abc",
                ),
            ),
            client(gateway).resolve(resolveRequest(mirrorchyanCdk = "cdk-value")),
        )
    }

    @Test
    fun `resolve without url has no matching asset`() = runBlocking {
        val gateway = RecordingHttpClientHelper(
            FakeHttpResponse(200, """{"code":0,"data":{"version_name":"1.1.0"}}"""),
        )

        assertEquals(
            UpdateResolveResult.Failed(
                UpdateSource.MIRRORCHYAN,
                UpdateCheckFailure.NO_MATCHING_ASSET,
            ),
            client(gateway).resolve(resolveRequest(mirrorchyanCdk = "cdk-value")),
        )
    }

    @Test
    fun `resolve without cdk fails before network`() = runBlocking {
        val gateway = RecordingHttpClientHelper()

        assertEquals(
            UpdateResolveResult.Failed(UpdateSource.MIRRORCHYAN, UpdateCheckFailure.CDK_REQUIRED),
            client(gateway).resolve(resolveRequest(mirrorchyanCdk = " ")),
        )
        assertTrue(gateway.requests.isEmpty())
    }

    @Test
    fun `malformed data maps to invalid response`() = runBlocking {
        val gateway = RecordingHttpClientHelper(FakeHttpResponse(200, """{"code":0,"data":""}"""))

        assertEquals(
            UpdateCheckResult.SourceFailed(
                UpdateSource.MIRRORCHYAN,
                UpdateCheckFailure.INVALID_RESPONSE,
            ),
            client(gateway).check(checkRequest()),
        )
    }

    @Test
    fun `universal package query omits arch`() = runBlocking {
        val gateway = RecordingHttpClientHelper(
            FakeHttpResponse(200, """{"code":0,"data":{"version_name":"1.0.0"}}"""),
        )

        client(gateway).check(checkRequest(abi = AndroidAbi.UNIVERSAL))

        assertEquals(null, gateway.requests.single().first.toHttpUrl().queryParameter("arch"))
    }

    @Test
    fun `abi package retries as universal when its arch has no package`() = runBlocking {
        val gateway = RecordingHttpClientHelper(
            FakeHttpResponse(404, """{"code":8001,"msg":"resource not found"}"""),
            FakeHttpResponse(200, apkPayload),
        )

        assertEquals(
            UpdateResolveResult.Resolved(
                ResolvedUpdate(
                    source = UpdateSource.MIRRORCHYAN,
                    version = "v1.1.0",
                    downloadUrl = "https://example.com/M9A-v1.1.0.apk",
                    sha256 = "a".repeat(64),
                ),
            ),
            client(gateway).resolve(resolveRequest(mirrorchyanCdk = "cdk")),
        )
        val (first, second) = gateway.requests.map { it.first.toHttpUrl().queryParameter("arch") }
        assertEquals("arm64", first)
        assertEquals(null, second)
    }

    @Test
    fun `failed universal retry reports the abi package reason`() = runBlocking {
        val gateway = RecordingHttpClientHelper(
            FakeHttpResponse(400, """{"code":8003,"msg":"invalid arch"}"""),
            FakeHttpResponse(404, """{"code":8001,"msg":"resource not found"}"""),
        )

        assertEquals(
            UpdateCheckResult.SourceFailed(UpdateSource.MIRRORCHYAN, UpdateCheckFailure.INVALID_ARCH),
            client(gateway).check(checkRequest()),
        )
        assertEquals(2, gateway.requests.size)
    }

    @Test
    fun `universal package does not retry`() = runBlocking {
        val gateway = RecordingHttpClientHelper(
            FakeHttpResponse(404, """{"code":8001,"msg":"resource not found"}"""),
        )

        client(gateway).check(checkRequest(abi = AndroidAbi.UNIVERSAL))

        assertEquals(1, gateway.requests.size)
    }

    @Test
    fun `precheck asks for the latest release anonymously`() = runBlocking {
        val gateway = RecordingHttpClientHelper(FakeHttpResponse(200, apkPayload))

        val latest = client(gateway).latestRelease("rid", UpdateChannel.STABLE, AndroidAbi.UNIVERSAL, "1.0.0")

        assertEquals("v1.1.0", latest?.version)
        assertNull(gateway.requests.single().first.toHttpUrl().queryParameter("cdk"))
    }

    @Test
    fun `precheck gives up quietly`() = runBlocking {
        val notFound = RecordingHttpClientHelper(FakeHttpResponse(404, """{"code":8001,"msg":"resource not found"}"""))
        assertNull(client(notFound).latestRelease("rid", UpdateChannel.STABLE, AndroidAbi.UNIVERSAL, "1.0.0"))

        val broken = RecordingHttpClientHelper()
        assertNull(client(broken).latestRelease("rid", UpdateChannel.STABLE, AndroidAbi.UNIVERSAL, "1.0.0"))

        val noRid = RecordingHttpClientHelper()
        assertNull(client(noRid).latestRelease(" ", UpdateChannel.STABLE, AndroidAbi.UNIVERSAL, "1.0.0"))
        assertTrue(noRid.requests.isEmpty())
    }
}
