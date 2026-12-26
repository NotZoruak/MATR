package com.aliothmoon.maafw.update

import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.constant.MiscConstants
import com.aliothmoon.maafw.i18n.uiTextFromFramework
import com.aliothmoon.maafw.i18n.uiTextOf
import com.aliothmoon.maafw.util.HttpClientHelper
import com.aliothmoon.maafw.util.int
import com.aliothmoon.maafw.util.long
import com.aliothmoon.maafw.util.parseJsonObject
import com.aliothmoon.maafw.util.readBody
import com.aliothmoon.maafw.util.string
import timber.log.Timber
import kotlin.coroutines.cancellation.CancellationException

/**
 * MirrorChyan 的 `/api/resources/{rid}/latest`：检查与解析共用端点与解析，
 * 但各自是小用例——检查只比版本，解析只出下载端点
 */
internal class MirrorChyanLatestApi(
    private val helper: HttpClientHelper,
) {

    internal data class Latest(
        val version: String,
        val url: String?,
        val sha256: String?,
        val releaseNote: String?,
        /** Unix 秒，只在带 cdk 的请求里返回 */
        val cdkExpiredTime: Long? = null,
    )

    /**
     * body 业务码优先于 HTTP 状态：MirrorChyan 用 404 + `{"code":8001}` 表示「资源不存在」，
     * 先看状态码会把 8001 吞成 HTTP 失败，上游失去兜底机会
     */
    suspend fun latest(
        rid: String,
        channel: UpdateChannel,
        abi: AndroidAbi,
        currentVersion: String,
        cdk: String?,
    ): UpdateSourceOutcome<Latest> {
        val resp = helper.get(
            apiUrl(rid),
            buildMap {
                put("channel", channel.name.lowercase())
                put("current_version", currentVersion)
                put("os", "android")
                abi.mirrorArch.takeIf(String::isNotEmpty)?.let { put("arch", it) }
                put("user_agent", MiscConstants.UA)
                cdk?.trim()?.takeIf(String::isNotBlank)?.let {
                    put("cdk", it)
                }
            }
        )
        val sc = resp.code
        val body = resp.readBody()
        val root = parseJsonObject(body)
        val bodyCode = root?.int("code")
        if (bodyCode != null && bodyCode != 0) {
            val reason = businessFailure(bodyCode)
            Timber.e("latest api error code=%d msg=%s", bodyCode, root.string("msg"))
            // 已知业务码用固定文案；未知码把服务端 msg 原样透出
            return UpdateSourceOutcome.Failed(
                reason,
                detail = root.string("msg")
                    .takeIf { reason == UpdateCheckFailure.UNKNOWN }
                    ?.let(::uiTextFromFramework),
            )
        }
        if (!sc.isSuccess()) {
            val serverMessage = root?.string("msg")
            return UpdateSourceOutcome.Failed(
                UpdateCheckFailure.HTTP,
                detail = serverMessage?.let(::uiTextFromFramework)
                    ?: uiTextOf(R.string.update_detail_http_status, sc),
            )
        }
        if (root == null || bodyCode == null) {
            return UpdateSourceOutcome.Failed(UpdateCheckFailure.INVALID_RESPONSE)
        }
        val data = root["data"] as? kotlinx.serialization.json.JsonObject
            ?: return UpdateSourceOutcome.Failed(UpdateCheckFailure.INVALID_RESPONSE)
        val version = data.string("version_name")
            ?: return UpdateSourceOutcome.Failed(UpdateCheckFailure.INVALID_RESPONSE)
        return UpdateSourceOutcome.Ok(
            Latest(
                version = version,
                url = data.string("url"),
                sha256 = data.string("sha256"),
                releaseNote = data.string("release_note"),
                cdkExpiredTime = data.long("cdk_expired_time")?.takeIf { it > 0 },
            ),
        )
    }

    /** 业务码全集对齐 MaaMeow 的 UpdateError.fromCode；7xxx 只会出现在带 CDK 的 resolve 阶段 */
    private fun businessFailure(code: Int): UpdateCheckFailure = when (code) {
        7001 -> UpdateCheckFailure.CDK_EXPIRED
        7002 -> UpdateCheckFailure.CDK_INVALID
        7003 -> UpdateCheckFailure.CDK_QUOTA_EXHAUSTED
        7004 -> UpdateCheckFailure.CDK_MISMATCHED
        7005 -> UpdateCheckFailure.CDK_BLOCKED
        8001 -> UpdateCheckFailure.RESOURCE_NOT_FOUND
        8002 -> UpdateCheckFailure.INVALID_OS
        8003 -> UpdateCheckFailure.INVALID_ARCH
        8004 -> UpdateCheckFailure.INVALID_CHANNEL
        else -> UpdateCheckFailure.UNKNOWN
    }

    private fun Int.isSuccess(): Boolean = this in 200..299

    private fun apiUrl(rid: String): String = "https://mirrorchyan.com/api/resources/$rid/latest"
}

internal class MirrorChyanUpdateClient(
    private val api: MirrorChyanLatestApi,
) : UpdateSourceClient {

    override val source: UpdateSource = UpdateSource.MIRRORCHYAN

    override suspend fun check(request: UpdateCheckRequest): UpdateCheckResult = try {
        val rid = request.mirrorchyanRid?.trim()?.takeIf(String::isNotBlank)
            ?: return UpdateCheckResult.SourceFailed(source, UpdateCheckFailure.MISSING_CONFIGURATION)
        val currentVersion = UpdateVersion.parse(request.currentVersion)
            ?: return UpdateCheckResult.SourceFailed(
                source,
                UpdateCheckFailure.VERSION_INVALID,
                detail = uiTextFromFramework(request.currentVersion),
            )
        val latest = when (val outcome = latestWithUniversalFallback(rid, request.channel, request.abi, request.currentVersion, cdk = null)) {
            is UpdateSourceOutcome.Failed -> return UpdateCheckResult.SourceFailed(source, outcome.reason, detail = outcome.detail)
            is UpdateSourceOutcome.Ok -> outcome.value
        }
        val latestVersion = UpdateVersion.parse(latest.version)
            ?: return UpdateCheckResult.SourceFailed(
                source,
                UpdateCheckFailure.VERSION_INVALID,
                detail = uiTextFromFramework(latest.version),
            )
        if (latestVersion <= currentVersion) {
            UpdateCheckResult.UpToDate(source, latest.version)
        } else {
            UpdateCheckResult.UpdateAvailable(source, UpdateInfo(version = latest.version, releaseNotes = latest.releaseNote))
        }
    } catch (e: CancellationException) {
        throw e
    } catch (e: Exception) {
        Timber.tag("UpdateCheck").w(e, "%s check failed", source)
        UpdateCheckResult.SourceFailed(source, UpdateCheckFailure.NETWORK)
    }

    override suspend fun resolve(request: UpdateResolveRequest): UpdateResolveResult = try {
        val rid = request.mirrorchyanRid?.trim()?.takeIf(String::isNotBlank)
            ?: return UpdateResolveResult.Failed(source, UpdateCheckFailure.MISSING_CONFIGURATION)
        // 无 CDK 时服务端不回 url，会被误报成 NO_MATCHING_ASSET，发请求前拦下
        if (request.mirrorchyanCdk.isNullOrBlank()) {
            return UpdateResolveResult.Failed(source, UpdateCheckFailure.CDK_REQUIRED)
        }
        val outcome = latestWithUniversalFallback(
            rid,
            request.channel,
            request.abi,
            request.currentVersion,
            cdk = request.mirrorchyanCdk
        )
        val latest = when (outcome) {
            is UpdateSourceOutcome.Failed ->
                return UpdateResolveResult.Failed(source, outcome.reason, outcome.detail)
            is UpdateSourceOutcome.Ok -> outcome.value
        }
        // 下载地址是不带扩展名的令牌链接，不能按 .apk 后缀认；产物已由 os/arch 过滤，下载后再校验 sha256
        val url = latest.url
            ?: return UpdateResolveResult.Failed(source, UpdateCheckFailure.NO_MATCHING_ASSET)
        UpdateResolveResult.Resolved(
            ResolvedUpdate(source = source, version = latest.version, downloadUrl = url, sha256 = latest.sha256),
        )
    } catch (e: CancellationException) {
        throw e
    } catch (e: Exception) {
        Timber.tag("UpdateResolve").w(e, "%s resolve failed", source)
        UpdateResolveResult.Failed(source, UpdateCheckFailure.NETWORK)
    }

    /**
     * 先匿名问出最新版本号，再带 CDK、把 current_version 写成它问一次：已是最新时服务端不签发下载地址，
     * 按第三方实测（Mirror酱 官方文档没写）不占当日下载次数，又能拿到 cdk_expired_time
     */
    suspend fun verifyCdk(request: CdkVerifyRequest): CdkVerification = try {
        val rid = request.mirrorchyanRid?.trim()?.takeIf(String::isNotBlank)
        val cdk = request.cdk.trim()
        if (rid == null || cdk.isEmpty()) {
            CdkVerification.Unverified
        } else {
            when (val latest = latestWithUniversalFallback(rid, request.channel, request.abi, request.currentVersion, cdk = null)) {
                is UpdateSourceOutcome.Failed -> {
                    Timber.tag("UpdateCheck").i("%s cdk precheck failed: %s", source, latest.reason)
                    CdkVerification.Unverified
                }

                is UpdateSourceOutcome.Ok -> when (
                    val outcome = latestWithUniversalFallback(rid, request.channel, request.abi, latest.value.version, cdk)
                ) {
                    is UpdateSourceOutcome.Ok -> {
                        if (outcome.value.url != null) Timber.tag("UpdateCheck").w("%s cdk check was handed a download url", source)
                        CdkVerification.Valid(outcome.value.cdkExpiredTime)
                    }

                    is UpdateSourceOutcome.Failed ->
                        if (outcome.reason in CDK_REJECTIONS) CdkVerification.Rejected(outcome.reason) else CdkVerification.Unverified
                }
            }
        }
    } catch (e: CancellationException) {
        throw e
    } catch (e: Exception) {
        Timber.tag("UpdateCheck").w(e, "%s cdk check failed", source)
        CdkVerification.Unverified
    }

    /** 给 GitHub 源定版本号；出什么错都返回 null，不把 Mirror酱 的错报给选了 GitHub 的用户 */
    suspend fun latestRelease(
        rid: String?,
        channel: UpdateChannel,
        abi: AndroidAbi,
        currentVersion: String,
    ): MirrorChyanLatestApi.Latest? {
        val id = rid?.trim()?.takeIf(String::isNotBlank) ?: return null
        return try {
            when (val outcome = latestWithUniversalFallback(id, channel, abi, currentVersion, cdk = null)) {
                is UpdateSourceOutcome.Ok -> outcome.value
                is UpdateSourceOutcome.Failed -> {
                    Timber.tag("UpdateCheck").i("%s precheck skipped: %s", source, outcome.reason)
                    null
                }
            }
        } catch (e: CancellationException) {
            throw e
        } catch (e: Exception) {
            Timber.tag("UpdateCheck").w(e, "%s precheck failed", source)
            null
        }
    }

    /**
     * 服务端按 os/arch 精确匹配，不回退通用包；单 ABI 包那一架构下架后只剩 universal 时，
     * 再不带 arch 问一次。重试仍失败就报第一次的原因，那才是这个包自己的情况
     */
    private suspend fun latestWithUniversalFallback(
        rid: String,
        channel: UpdateChannel,
        abi: AndroidAbi,
        currentVersion: String,
        cdk: String?,
    ): UpdateSourceOutcome<MirrorChyanLatestApi.Latest> {
        val outcome = api.latest(rid, channel, abi, currentVersion, cdk)
        if (abi == AndroidAbi.UNIVERSAL) return outcome
        if (outcome !is UpdateSourceOutcome.Failed || outcome.reason !in ARCH_MISSING) return outcome
        Timber.tag("UpdateCheck").i("%s has no %s package, retrying as universal", source, abi)
        return api.latest(rid, channel, AndroidAbi.UNIVERSAL, currentVersion, cdk)
            .takeIf { it is UpdateSourceOutcome.Ok } ?: outcome
    }

    private companion object {
        val ARCH_MISSING = setOf(UpdateCheckFailure.RESOURCE_NOT_FOUND, UpdateCheckFailure.INVALID_ARCH)
        val CDK_REJECTIONS = setOf(
            UpdateCheckFailure.CDK_EXPIRED,
            UpdateCheckFailure.CDK_INVALID,
            UpdateCheckFailure.CDK_QUOTA_EXHAUSTED,
            UpdateCheckFailure.CDK_MISMATCHED,
            UpdateCheckFailure.CDK_BLOCKED,
        )
    }
}
