package com.aliothmoon.maafw.settings

import com.aliothmoon.maafw.R
import com.aliothmoon.maafw.domain.ControllerDefinition
import com.aliothmoon.maafw.domain.ProjectDefinition
import com.aliothmoon.maafw.domain.ProjectMetadata
import com.aliothmoon.maafw.privileged.FakePermissionGateway
import com.aliothmoon.maafw.project.FakeProjectRepository
import com.aliothmoon.maafw.project.ProjectState
import com.aliothmoon.maafw.i18n.isResource
import com.aliothmoon.maafw.SystemApkInstaller
import com.aliothmoon.maafw.update.AndroidAbi
import com.aliothmoon.maafw.update.AutoDownloadPolicy
import com.aliothmoon.maafw.update.DownloadedUpdate
import com.aliothmoon.maafw.update.OkHttpUpdateDownloader
import com.aliothmoon.maafw.update.ResolvedUpdate
import com.aliothmoon.maafw.update.UpdateChannel
import com.aliothmoon.maafw.update.UpdateCheckFailure
import com.aliothmoon.maafw.update.UpdateCheckRequest
import com.aliothmoon.maafw.update.UpdateCheckResult
import com.aliothmoon.maafw.update.UpdateDownloadResult
import com.aliothmoon.maafw.update.UpdateDownloadFailure
import com.aliothmoon.maafw.update.UpdateInfo
import com.aliothmoon.maafw.update.UpdateResolveRequest
import com.aliothmoon.maafw.update.UpdateResolveResult
import com.aliothmoon.maafw.update.CdkVerification
import com.aliothmoon.maafw.update.CdkVerifyRequest
import com.aliothmoon.maafw.update.UpdateService
import com.aliothmoon.maafw.update.UpdateSource
import io.mockk.coEvery
import io.mockk.mockk
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.delay
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.advanceUntilIdle
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.runTest
import kotlinx.coroutines.test.setMain
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import java.io.File

@OptIn(ExperimentalCoroutinesApi::class)
class SettingsViewModelTest {

    private val dispatcher = UnconfinedTestDispatcher()

    @Before
    fun setUp() {
        Dispatchers.setMain(dispatcher)
    }

    @After
    fun tearDown() {
        Dispatchers.resetMain()
    }

    @Test
    fun `manual check and download follow the selected mirror source`() = runTest {
        val resolvedUpdate = ResolvedUpdate(
            source = UpdateSource.MIRRORCHYAN,
            version = "2.0.0",
            downloadUrl = "https://mirror.example.com/app.apk",
            sha256 = "a".repeat(64),
        )
        val checkSources = mutableListOf<UpdateSource>()
        val checkRequests = mutableListOf<UpdateCheckRequest>()
        val resolveRequests = mutableListOf<UpdateResolveRequest>()
        var downloaded: ResolvedUpdate? = null
        val viewModel = viewModel(
            service = mockk {
                coEvery { verifyCdk(any()) } returns CdkVerification.Unverified
                coEvery { check(any()) } coAnswers {
                    val request = firstArg<UpdateCheckRequest>()
                    checkSources += request.source
                    checkRequests += request
                    UpdateCheckResult.UpdateAvailable(
                        UpdateSource.MIRRORCHYAN,
                        UpdateInfo(version = "2.0.0"),
                    )
                }
                coEvery { resolve(any()) } coAnswers {
                    resolveRequests += firstArg<UpdateResolveRequest>()
                    UpdateResolveResult.Resolved(resolvedUpdate)
                }
            },
            downloader = mockk {
                coEvery { download(any(), any()) } coAnswers {
                    downloaded = firstArg<ResolvedUpdate>()
                    UpdateDownloadResult.Downloaded(
                        DownloadedUpdate(
                            version = resolvedUpdate.version,
                            file = File("update.apk"),
                            sha256 = resolvedUpdate.sha256.orEmpty(),
                        ),
                    )
                }
            },
        )

        viewModel.onIntent(SettingsIntent.SetUpdateChannel(UpdateChannel.BETA))
        viewModel.onIntent(SettingsIntent.SetMirrorchyanCdk("mirror-cdk"))
        viewModel.onIntent(SettingsIntent.CheckUpdate)
        viewModel.onIntent(SettingsIntent.DownloadUpdate)
        advanceUntilIdle()

        // 只有手动那一次；填 CDK 走的是 verifyCdk，不再白发一次检查
        assertEquals(1, checkRequests.size)
        assertEquals(listOf(UpdateSource.MIRRORCHYAN), checkSources)
        assertEquals(UpdateChannel.BETA, checkRequests.first().channel)

        // 只有下载这一次 resolve，源与 CDK 都来自设置
        val resolveRequest = resolveRequests.single()
        assertEquals(UpdateSource.MIRRORCHYAN, resolveRequest.source)
        assertEquals(UpdateChannel.BETA, resolveRequest.channel)
        assertEquals("mirror-cdk", resolveRequest.mirrorchyanCdk)

        assertEquals(resolvedUpdate, downloaded)
    }

    @Test
    fun `github source checks and downloads from github without cdk`() = runTest {
        val checkSources = mutableListOf<UpdateSource>()
        val resolveRequests = mutableListOf<UpdateResolveRequest>()
        val viewModel = viewModel(
            service = mockk {
                coEvery { verifyCdk(any()) } returns CdkVerification.Unverified
                coEvery { check(any()) } coAnswers {
                    checkSources += firstArg<UpdateCheckRequest>().source
                    UpdateCheckResult.UpdateAvailable(UpdateSource.GITHUB, UpdateInfo("2.0.0"))
                }
                coEvery { resolve(any()) } coAnswers {
                    resolveRequests += firstArg<UpdateResolveRequest>()
                    UpdateResolveResult.Resolved(
                        ResolvedUpdate(UpdateSource.GITHUB, "2.0.0", "https://github.com/app.apk", "a".repeat(64)),
                    )
                }
            },
        )

        viewModel.onIntent(SettingsIntent.SetUpdateSource(UpdateSource.GITHUB))
        viewModel.onIntent(SettingsIntent.CheckUpdate)
        viewModel.onIntent(SettingsIntent.DownloadUpdate)
        advanceUntilIdle()

        assertEquals(listOf(UpdateSource.GITHUB), checkSources)
        val resolveRequest = resolveRequests.single()
        assertEquals(UpdateSource.GITHUB, resolveRequest.source)
        assertNull(resolveRequest.mirrorchyanCdk)
    }

    @Test
    fun `mirror source with blank cdk blocks download before any request`() = runTest {
        var resolved = false
        val viewModel = viewModel(
            service = mockk {
                coEvery { verifyCdk(any()) } returns CdkVerification.Unverified
                coEvery { check(any()) } returns
                    UpdateCheckResult.UpdateAvailable(UpdateSource.MIRRORCHYAN, UpdateInfo("2.0.0"))
                coEvery { resolve(any()) } coAnswers {
                    resolved = true
                    UpdateResolveResult.Failed(UpdateSource.MIRRORCHYAN, UpdateCheckFailure.CDK_REQUIRED)
                }
            },
        )

        viewModel.onIntent(SettingsIntent.CheckUpdate)
        viewModel.onIntent(SettingsIntent.DownloadUpdate)
        advanceUntilIdle()

        // Mirror酱 源 + 空 CDK：不发请求，弹错误 dialog 引导填 CDK 或切源
        assertFalse(resolved)
        val panel = latestPanel(viewModel)
        assertNull(panel.updatePrompt)
        assertNotNull(panel.errorPrompt)
        assertFalse(panel.downloading)
    }

    @Test
    fun `changing settings during check does not allow duplicate check`() = runTest {
        val gate = CompletableDeferred<Unit>()
        var requests = 0
        val viewModel = viewModel(
            service = mockk {
                coEvery { verifyCdk(any()) } returns CdkVerification.Unverified
                coEvery { check(any()) } coAnswers {
                    requests++
                    gate.await()
                    UpdateCheckResult.UpToDate(UpdateSource.MIRRORCHYAN, "1.0.0")
                }
            },
        )

        viewModel.onIntent(SettingsIntent.CheckUpdate)
        viewModel.onIntent(SettingsIntent.SetMirrorchyanCdk("mirror-cdk"))
        viewModel.onIntent(SettingsIntent.CheckUpdate)

        assertEquals(1, requests)
        gate.complete(Unit)
    }

    /** 已是最新只弹 Toast，不在首页留结果行 */
    @Test
    fun `manual check that is up to date emits a message`() = runTest {
        val viewModel = viewModel(
            service = mockk {
                coEvery { verifyCdk(any()) } returns CdkVerification.Unverified
                coEvery { check(any()) } returns UpdateCheckResult.UpToDate(UpdateSource.MIRRORCHYAN, "1.0.0")
            },
        )
        val effects = mutableListOf<SettingsEffect>()
        backgroundScope.launch { viewModel.effects.collect { effects += it } }

        viewModel.onIntent(SettingsIntent.CheckUpdate)
        advanceUntilIdle()

        val message = (effects.single() as SettingsEffect.ShowMessage).message
        assertTrue(message.isResource(R.string.settings_update_up_to_date))
        assertNull(latestPanel(viewModel).errorPrompt)
    }

    @Test
    fun `page scale is stored and reflected in ui state`() = runTest {
        val settings = FakeAppSettingsGateway()
        val viewModel = viewModel(settings = settings)
        backgroundScope.launch { viewModel.uiState.collect {} }

        viewModel.onIntent(SettingsIntent.SetUiScale(105))
        advanceUntilIdle()

        assertEquals(105, settings.uiScale.value)
        assertEquals(105, viewModel.uiState.value.uiScale)
    }

    @Test
    fun `startup check pops prompt when update available and auto download off`() = runTest {
        var checks = 0
        val viewModel = viewModel(
            service = mockk {
                coEvery { verifyCdk(any()) } returns CdkVerification.Unverified
                coEvery { check(any()) } coAnswers {
                    checks++
                    UpdateCheckResult.UpdateAvailable(UpdateSource.MIRRORCHYAN, UpdateInfo("2.0.0"))
                }
            },
            settings = FakeAppSettingsGateway().also { it.setAutoCheckUpdate(true) },
        )
        advanceUntilIdle()

        assertEquals(1, checks)
        val panel = latestPanel(viewModel)
        assertNotNull(panel.updatePrompt)
        assertNotNull(panel.checkResult)
        assertFalse(panel.downloading)
    }

    @Test
    fun `startup check does nothing when auto check disabled`() = runTest {
        var checks = 0
        viewModel(
            service = mockk {
                coEvery { verifyCdk(any()) } returns CdkVerification.Unverified
                coEvery { check(any()) } coAnswers {
                    checks++
                    UpdateCheckResult.UpToDate(UpdateSource.MIRRORCHYAN, "1.0.0")
                }
            },
        )
        advanceUntilIdle()

        assertEquals(0, checks)
    }

    @Test
    fun `startup check that is up to date only toasts`() = runTest {
        val viewModel = viewModel(
            service = mockk {
                coEvery { verifyCdk(any()) } returns CdkVerification.Unverified
                coEvery { check(any()) } returns
                    UpdateCheckResult.UpToDate(UpdateSource.MIRRORCHYAN, "1.0.0")
            },
            settings = FakeAppSettingsGateway().also { it.setAutoCheckUpdate(true) },
        )
        val effects = mutableListOf<SettingsEffect>()
        backgroundScope.launch { viewModel.effects.collect { effects += it } }
        advanceUntilIdle()

        val message = (effects.single() as SettingsEffect.ShowMessage).message
        assertTrue(message.isResource(R.string.settings_update_up_to_date))
        val panel = latestPanel(viewModel)
        assertNull(panel.updatePrompt)
        assertNull(panel.errorPrompt)
        // 启动期的「已最新」不写进设置页结果行，避免用户没检查过却看到结果
        assertNull(panel.checkResult)
        assertFalse(panel.checking)
    }

    @Test
    fun `startup check failure pops error dialog`() = runTest {
        val viewModel = viewModel(
            service = mockk {
                coEvery { verifyCdk(any()) } returns CdkVerification.Unverified
                coEvery { check(any()) } returns
                    UpdateCheckResult.SourceFailed(UpdateSource.MIRRORCHYAN, UpdateCheckFailure.NETWORK)
            },
            settings = FakeAppSettingsGateway().also { it.setAutoCheckUpdate(true) },
        )
        advanceUntilIdle()

        val panel = latestPanel(viewModel)
        assertNotNull(panel.errorPrompt)
        assertNull(panel.updatePrompt)
    }

    /** PI 没配更新源是合法的，每次启动都弹错误窗用户也无从下手 */
    @Test
    fun `startup check stays quiet when the source is not configured`() = runTest {
        val viewModel = viewModel(
            service = mockk {
                coEvery { verifyCdk(any()) } returns CdkVerification.Unverified
                coEvery { check(any()) } returns
                    UpdateCheckResult.SourceFailed(UpdateSource.MIRRORCHYAN, UpdateCheckFailure.MISSING_CONFIGURATION)
            },
            settings = FakeAppSettingsGateway().also { it.setAutoCheckUpdate(true) },
        )
        advanceUntilIdle()

        val panel = latestPanel(viewModel)
        assertNull(panel.errorPrompt)
        assertFalse(panel.checking)
    }

    @Test
    fun `startup auto download downloads and installs without prompt under always policy`() = runTest {
        var downloaded = false
        var networkChecks = 0
        val viewModel = viewModel(
            service = mockk {
                coEvery { verifyCdk(any()) } returns CdkVerification.Unverified
                coEvery { check(any()) } returns
                    UpdateCheckResult.UpdateAvailable(UpdateSource.GITHUB, UpdateInfo("2.0.0"))
                coEvery { resolve(any()) } returns UpdateResolveResult.Resolved(
                    ResolvedUpdate(UpdateSource.GITHUB, "2.0.0", "https://github.com/app.apk", "a".repeat(64)),
                )
            },
            downloader = mockk {
                coEvery { download(any(), any()) } coAnswers {
                    downloaded = true
                    UpdateDownloadResult.Downloaded(
                        DownloadedUpdate("2.0.0", File("update.apk"), "a".repeat(64)),
                    )
                }
            },
            settings = FakeAppSettingsGateway().also {
                it.setAutoCheckUpdate(true)
                it.setAutoDownloadPolicy(AutoDownloadPolicy.ALWAYS)
                it.updateSource.value = UpdateSource.GITHUB
            },
            isWifiNetwork = {
                networkChecks++
                false
            },
        )
        advanceUntilIdle()

        assertTrue(downloaded)
        assertEquals(0, networkChecks)
        val panel = latestPanel(viewModel)
        assertNull(panel.updatePrompt)
        assertFalse(panel.downloading)
    }

    @Test
    fun `startup wifi only auto downloads on wifi and prompts on cellular`() = runTest {
        var downloadedOnWifi = false
        var checksOnWifi = 0
        val wifiVm = viewModel(
            service = mockk {
                coEvery { verifyCdk(any()) } returns CdkVerification.Unverified
                coEvery { check(any()) } returns
                    UpdateCheckResult.UpdateAvailable(UpdateSource.GITHUB, UpdateInfo("2.0.0"))
                coEvery { resolve(any()) } returns UpdateResolveResult.Resolved(
                    ResolvedUpdate(UpdateSource.GITHUB, "2.0.0", "https://github.com/app.apk", "a".repeat(64)),
                )
            },
            downloader = mockk {
                coEvery { download(any(), any()) } coAnswers {
                    downloadedOnWifi = true
                    UpdateDownloadResult.Downloaded(
                        DownloadedUpdate("2.0.0", File("update.apk"), "a".repeat(64)),
                    )
                }
            },
            settings = FakeAppSettingsGateway().also {
                it.setAutoCheckUpdate(true)
                it.setAutoDownloadPolicy(AutoDownloadPolicy.WIFI_ONLY)
                it.updateSource.value = UpdateSource.GITHUB
            },
            isWifiNetwork = {
                checksOnWifi++
                true
            },
        )
        advanceUntilIdle()
        assertTrue(downloadedOnWifi)
        assertEquals(1, checksOnWifi)
        assertNull(latestPanel(wifiVm).updatePrompt)

        var downloadedOnCellular = false
        var checksOnCellular = 0
        val cellularVm = viewModel(
            service = mockk {
                coEvery { verifyCdk(any()) } returns CdkVerification.Unverified
                coEvery { check(any()) } returns
                    UpdateCheckResult.UpdateAvailable(UpdateSource.GITHUB, UpdateInfo("2.0.0"))
                coEvery { resolve(any()) } returns UpdateResolveResult.Resolved(
                    ResolvedUpdate(UpdateSource.GITHUB, "2.0.0", "https://github.com/app.apk", "a".repeat(64)),
                )
            },
            downloader = mockk {
                coEvery { download(any(), any()) } coAnswers {
                    downloadedOnCellular = true
                    UpdateDownloadResult.Downloaded(
                        DownloadedUpdate("2.0.0", File("update.apk"), "a".repeat(64)),
                    )
                }
            },
            settings = FakeAppSettingsGateway().also {
                it.setAutoCheckUpdate(true)
                it.setAutoDownloadPolicy(AutoDownloadPolicy.WIFI_ONLY)
                it.updateSource.value = UpdateSource.GITHUB
            },
            isWifiNetwork = {
                checksOnCellular++
                false
            },
        )
        advanceUntilIdle()
        assertFalse(downloadedOnCellular)
        assertEquals(1, checksOnCellular)
        assertNotNull(latestPanel(cellularVm).updatePrompt)

        // 手动点下载在移动网络下仍放行
        cellularVm.onIntent(SettingsIntent.DownloadUpdate)
        advanceUntilIdle()
        assertTrue(downloadedOnCellular)
    }

    /** 填 CDK 只验 CDK：不检查、不解析下载地址，面板只多一行状态 */
    @Test
    fun `filling cdk verifies it without checking or resolving`() = runTest {
        var checks = 0
        var validations = 0
        val verified = mutableListOf<CdkVerifyRequest>()
        val viewModel = viewModel(
            service = mockk {
                coEvery { verifyCdk(any()) } returns CdkVerification.Unverified
                coEvery { resolve(any()) } coAnswers {
                    validations++
                    UpdateResolveResult.Resolved(
                        ResolvedUpdate(UpdateSource.MIRRORCHYAN, "2.0.0", "https://mirror.example.com/app.apk", "a".repeat(64)),
                    )
                }
                coEvery { check(any()) } coAnswers {
                    checks++
                    UpdateCheckResult.UpdateAvailable(UpdateSource.MIRRORCHYAN, UpdateInfo("2.0.0"))
                }
                coEvery { verifyCdk(capture(verified)) } returns CdkVerification.Valid(expiresAtSec = 1_900_000_000L)
            },
        )
        advanceUntilIdle()

        viewModel.onIntent(SettingsIntent.SetMirrorchyanCdk("cdk-1"))
        advanceUntilIdle()
        assertEquals(0, checks)
        assertEquals(0, validations)
        assertEquals("cdk-1", verified.single().cdk)
        assertEquals("mirror-rid", verified.single().mirrorchyanRid)
        val panel = latestPanel(viewModel)
        assertEquals(CdkStatus.Done(CdkVerification.Valid(1_900_000_000L)), panel.cdkStatus)
        assertNull(panel.updatePrompt)
        assertNull(panel.errorPrompt)

        // 清空 CDK：状态行跟着撤，不再发请求
        viewModel.onIntent(SettingsIntent.SetMirrorchyanCdk(""))
        advanceUntilIdle()
        assertEquals(1, verified.size)
        assertEquals(CdkStatus.None, latestPanel(viewModel).cdkStatus)
    }

    /** 输完一秒内又清空：防抖不能把清空前那份吐出去验，状态行也不能卡在「正在验证」 */
    @Test
    fun `clearing the cdk within the debounce window verifies nothing`() = runTest {
        val verified = mutableListOf<CdkVerifyRequest>()
        val viewModel = viewModel(
            service = mockk {
                coEvery { check(any()) } returns
                    UpdateCheckResult.UpdateAvailable(UpdateSource.MIRRORCHYAN, UpdateInfo("2.0.0"))
                coEvery { verifyCdk(capture(verified)) } returns CdkVerification.Valid(null)
            },
        )
        advanceUntilIdle()

        viewModel.onIntent(SettingsIntent.SetMirrorchyanCdk("cdk-1"))
        advanceTimeBy(500)
        viewModel.onIntent(SettingsIntent.SetMirrorchyanCdk(""))
        advanceUntilIdle()

        assertEquals(emptyList<CdkVerifyRequest>(), verified)
        assertEquals(CdkStatus.None, latestPanel(viewModel).cdkStatus)
    }

    /** 已验过有效的，进页再验时碰上网络失败不降级 */
    @Test
    fun `a verified cdk survives a later network failure`() = runTest {
        val results = ArrayDeque(listOf(CdkVerification.Valid(null), CdkVerification.Unverified))
        val viewModel = viewModel(
            service = mockk {
                coEvery { verifyCdk(any()) } returns CdkVerification.Unverified
                coEvery { verifyCdk(any()) } coAnswers { results.removeFirst() }
            },
        )
        viewModel.onIntent(SettingsIntent.SetMirrorchyanCdk("cdk-1"))
        advanceUntilIdle()

        viewModel.onIntent(SettingsIntent.VerifyCdk)
        advanceUntilIdle()

        assertEquals(CdkStatus.Done(CdkVerification.Valid(null)), latestPanel(viewModel).cdkStatus)
    }

    @Test
    fun `days left rounds up and reports expired as zero`() {
        val now = 1_000_000_000_000L
        assertEquals(null, cdkDaysLeft(null, now))
        assertEquals(0, cdkDaysLeft(now / 1_000, now))
        assertEquals(1, cdkDaysLeft(now / 1_000 + 60, now))
        assertEquals(8, cdkDaysLeft(now / 1_000 + 7 * 86_400 + 1, now))
    }

    @Test
    fun `download with invalid cdk pops error dialog`() = runTest {
        val viewModel = viewModel(
            service = mockk {
                coEvery { verifyCdk(any()) } returns CdkVerification.Unverified
                coEvery { check(any()) } returns
                    UpdateCheckResult.UpdateAvailable(UpdateSource.MIRRORCHYAN, UpdateInfo("2.0.0"))
                coEvery { resolve(any()) } returns
                    UpdateResolveResult.Failed(UpdateSource.MIRRORCHYAN, UpdateCheckFailure.CDK_INVALID)
            },
            settings = FakeAppSettingsGateway().also { it.mirrorchyanCdk.value = "bad-cdk" },
        )

        viewModel.onIntent(SettingsIntent.CheckUpdate)
        advanceUntilIdle()
        // 检查匿名，CDK 好坏不影响「发现新版本」弹窗
        assertNotNull(latestPanel(viewModel).updatePrompt)

        viewModel.onIntent(SettingsIntent.DownloadUpdate)
        advanceUntilIdle()

        // CDK 业务错误在下载解析时暴露，弹错误 dialog，与更新弹窗互斥
        val panel = latestPanel(viewModel)
        assertNull(panel.updatePrompt)
        assertNotNull(panel.errorPrompt)
        assertFalse(panel.downloading)

        viewModel.onIntent(SettingsIntent.DismissUpdateError)
        advanceUntilIdle()
        assertNull(latestPanel(viewModel).errorPrompt)
    }

    @Test
    fun `manual check pops prompt and dismiss clears it`() = runTest {
        val viewModel = viewModel()

        viewModel.onIntent(SettingsIntent.CheckUpdate)
        advanceUntilIdle()
        assertNotNull(latestPanel(viewModel).updatePrompt)

        viewModel.onIntent(SettingsIntent.DismissUpdatePrompt)
        advanceUntilIdle()
        val panel = latestPanel(viewModel)
        assertNull(panel.updatePrompt)
        // 忽略只清弹窗；checkResult 保留，重新检查会再弹
        assertNotNull(panel.checkResult)
    }

    @Test
    fun `cancel download resets state without error`() = runTest {
        val viewModel = viewModel(
            downloader = mockk {
                coEvery { download(any(), any()) } coAnswers { awaitCancellation() }
            },
            settings = FakeAppSettingsGateway().also { it.updateSource.value = UpdateSource.GITHUB },
        )
        viewModel.onIntent(SettingsIntent.CheckUpdate)
        advanceUntilIdle()
        viewModel.onIntent(SettingsIntent.DownloadUpdate)
        advanceUntilIdle()
        assertTrue(latestPanel(viewModel).downloading)

        viewModel.onIntent(SettingsIntent.CancelDownload)
        advanceUntilIdle()

        // 主动中断：放开 downloading，不上任何错误
        val panel = latestPanel(viewModel)
        assertFalse(panel.downloading)
        assertNull(panel.errorMessage)
        assertNull(panel.errorPrompt)
    }

    @Test
    fun `download speed is sampled while downloading and drops when it stalls`() = runTest {
        val viewModel = viewModel(
            downloader = mockk {
                coEvery { download(any(), any()) } coAnswers {
                    val onProgress = secondArg<(Long, Long) -> Unit>()
                    for (step in 0..8) {
                        onProgress(step * 256L * 1024, 64L * 1024 * 1024)
                        delay(250)
                    }
                    awaitCancellation()
                }
            },
            settings = FakeAppSettingsGateway().also { it.updateSource.value = UpdateSource.GITHUB },
            clockMillis = { testScheduler.currentTime },
        )
        viewModel.onIntent(SettingsIntent.CheckUpdate)
        advanceUntilIdle()
        viewModel.onIntent(SettingsIntent.DownloadUpdate)

        // 采样一直在跑，不能 advanceUntilIdle
        advanceTimeBy(2_100)
        assertTrue(latestPanel(viewModel).bytesPerSecond > 0)

        advanceTimeBy(4_000)
        assertEquals(0L, latestPanel(viewModel).bytesPerSecond)

        viewModel.onIntent(SettingsIntent.CancelDownload)
        advanceUntilIdle()
        assertFalse(latestPanel(viewModel).downloading)
    }

    @Test
    fun `update settings are locked while downloading`() = runTest {
        val settings = FakeAppSettingsGateway().also { it.updateSource.value = UpdateSource.GITHUB }
        val viewModel = viewModel(
            downloader = mockk {
                coEvery { download(any(), any()) } coAnswers { awaitCancellation() }
            },
            settings = settings,
        )
        viewModel.onIntent(SettingsIntent.CheckUpdate)
        advanceUntilIdle()
        viewModel.onIntent(SettingsIntent.DownloadUpdate)
        advanceUntilIdle()
        assertTrue(latestPanel(viewModel).downloading)

        viewModel.onIntent(SettingsIntent.SetUpdateSource(UpdateSource.MIRRORCHYAN))
        viewModel.onIntent(SettingsIntent.SetMirrorchyanCdk("cdk"))
        viewModel.onIntent(SettingsIntent.SetUpdateChannel(UpdateChannel.BETA))
        viewModel.onIntent(SettingsIntent.SetAutoCheckUpdate(true))
        viewModel.onIntent(SettingsIntent.SetAutoDownloadPolicy(AutoDownloadPolicy.ALWAYS))
        advanceUntilIdle()

        // 下载中写入口全部拒绝
        assertEquals(UpdateSource.GITHUB, settings.updateSource.value)
        assertEquals("", settings.mirrorchyanCdk.value)
        assertEquals(UpdateChannel.STABLE, settings.updateChannel.value)
        assertFalse(settings.autoCheckUpdate.value)
        assertEquals(AutoDownloadPolicy.OFF, settings.autoDownloadPolicy.value)

        // 中断后解锁
        viewModel.onIntent(SettingsIntent.CancelDownload)
        advanceUntilIdle()
        viewModel.onIntent(SettingsIntent.SetUpdateChannel(UpdateChannel.BETA))
        advanceUntilIdle()
        assertEquals(UpdateChannel.BETA, settings.updateChannel.value)
    }

    @Test
    fun `starting download clears prompt`() = runTest {
        val viewModel = viewModel(
            settings = FakeAppSettingsGateway().also { it.updateSource.value = UpdateSource.GITHUB },
        )

        viewModel.onIntent(SettingsIntent.CheckUpdate)
        advanceUntilIdle()
        assertNotNull(latestPanel(viewModel).updatePrompt)

        viewModel.onIntent(SettingsIntent.DownloadUpdate)
        advanceUntilIdle()
        assertNull(latestPanel(viewModel).updatePrompt)
    }

    // uiState 用 stateIn(WhileSubscribed)；直接 .value 会拿 initialValue。订阅一次
    // 等 combine 跑完，再读才有最新 updateOperation
    private suspend fun latestPanel(viewModel: SettingsViewModel): UpdatePanelState =
        viewModel.uiState.first().update

    private fun viewModel(
        service: UpdateService = mockk {
            coEvery { verifyCdk(any()) } returns CdkVerification.Unverified
            coEvery { check(any()) } returns
                UpdateCheckResult.UpdateAvailable(UpdateSource.MIRRORCHYAN, UpdateInfo("2.0.0"))
            coEvery { resolve(any()) } returns UpdateResolveResult.Resolved(
                ResolvedUpdate(UpdateSource.MIRRORCHYAN, "2.0.0", "https://mirror.example.com/app.apk", "a".repeat(64)),
            )
        },
        downloader: OkHttpUpdateDownloader = mockk {
            coEvery { download(any(), any()) } returns UpdateDownloadResult.Downloaded(
                DownloadedUpdate("2.0.0", File("update.apk"), "a".repeat(64)),
            )
        },
        settings: AppSettingsGateway = FakeAppSettingsGateway(),
        isWifiNetwork: () -> Boolean = { true },
        clockMillis: () -> Long = { 0L },
    ): SettingsViewModel {
        val definition = ProjectDefinition(
            name = "demo",
            version = "1",
            controllers = listOf(ControllerDefinition()),
            resources = emptyList(),
            tasks = emptyList(),
            groups = emptyList(),
            options = emptyMap(),
            templates = emptyList(),
            metadata = ProjectMetadata(
                githubRepository = "owner/repo",
                mirrorchyanRid = "mirror-rid",
            ),
        )
        return SettingsViewModel(
            permissionGateway = FakePermissionGateway(),
            appSettings = settings,
            projectRepository = FakeProjectRepository(ProjectState.Ready(definition, emptyList())),
            updateService = service,
            updateDownloader = downloader,
            apkInstaller = mockk {
                coEvery { install(any()) } returns SystemApkInstaller.Result.Started
            },
            isWifiNetwork = isWifiNetwork,
            currentVersion = "1.0.0",
            abi = AndroidAbi.ARM64,
            clockMillis = clockMillis,
        )
    }
}
