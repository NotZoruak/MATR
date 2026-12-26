package com.aliothmoon.maafw

import com.aliothmoon.maafw.i18n.AppLocales
import com.aliothmoon.maafw.settings.search.SettingSearchNavigator
import com.aliothmoon.maafw.ui.settings.search.ProvideSettingSearch
import android.content.res.Configuration
import android.graphics.Color
import android.os.Build
import android.os.Bundle
import android.view.WindowManager
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.appcompat.app.AppCompatActivity
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.core.splashscreen.SplashScreen.Companion.installSplashScreen
import com.aliothmoon.maafw.settings.AppSettingsManager
import com.aliothmoon.maafw.theme.ProvideUiScale
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.lifecycleScope
import androidx.lifecycle.repeatOnLifecycle
import androidx.lifecycle.withStarted
import com.aliothmoon.maafw.overlay.screensaver.ScreenSaverOverlayManager
import com.aliothmoon.maafw.privileged.PrimaryScreenKeepOnSync
import com.aliothmoon.maafw.runner.RunLauncher
import com.aliothmoon.maafw.runner.RunnerPort
import com.aliothmoon.maafw.runner.isBusy
import com.aliothmoon.maafw.service.RunForegroundService
import com.aliothmoon.maafw.ui.AppRoot
import com.aliothmoon.maafw.ui.pip.LocalIsInPip
import com.aliothmoon.maafw.ui.pip.PipController
import com.aliothmoon.maafw.ui.pip.PipHost
import com.aliothmoon.maafw.ui.pip.PipRequest
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.launch
import org.koin.android.ext.android.inject

class MainActivity : AppCompatActivity(), PipHost {

    private val appSettings: AppSettingsManager by inject()
    private val runnerPort: RunnerPort by inject()
    private val runLauncher: RunLauncher by inject()
    private val screenSaver: ScreenSaverOverlayManager by inject()
    private val primaryScreenKeepOnSync: PrimaryScreenKeepOnSync by inject()

    @Volatile
    override var pipRequest: PipRequest? = null

    private var isInPip by mutableStateOf(false)
    private val searchNavigator: SettingSearchNavigator by inject()

    override fun onCreate(savedInstanceState: Bundle?) {
        val splash = installSplashScreen()
        splash.setKeepOnScreenCondition { !appSettings.loaded.value }
        super.onCreate(savedInstanceState)
        // appcompat 在 attachBaseContext 里已读回存的语言
        AppLocales.backupFromAndroidx()
        AppLocales.syncApplicationResources(this)

        lifecycleScope.launch {
            lifecycle.withStarted {
                RunForegroundService.reclaimOrphanForegroundIfNeeded(
                    this@MainActivity,
                    runnerPort.state.value.phase,
                )
            }
        }

        observeKeepScreenOn()

        setContent {
            val uiScale by appSettings.uiScale.collectAsStateWithLifecycle()
            CompositionLocalProvider(LocalIsInPip provides isInPip) {
                // 设置搜索的定位请求要跨 tab 与子页面，挂在最外层，整棵树的锚点都看得见
                ProvideSettingSearch(searchNavigator) {
                    ProvideUiScale(uiScale) {
                        AppRoot(onDarkThemeChanged = ::applyEdgeToEdge)
                    }
                }
            }
        }
    }

    /** 界面开着且有一轮在启动（含定时倒计时）或在跑时主屏常亮；退到后台后照系统超时息屏 */
    private fun observeKeepScreenOn() {
        lifecycleScope.launch {
            repeatOnLifecycle(Lifecycle.State.STARTED) {
                try {
                    combine(
                        runnerPort.state,
                        screenSaver.isShowing,
                        runLauncher.hasWaitersFlow,
                    ) { state, saverShowing, launching ->
                        state.phase.isBusy || saverShowing || launching
                    }.distinctUntilChanged().collect { keepOn ->
                        if (keepOn) {
                            window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
                        } else {
                            window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
                        }
                        primaryScreenKeepOnSync.setActivityKeepOn(keepOn)
                    }
                } finally {
                    primaryScreenKeepOnSync.setActivityKeepOn(false)
                }
            }
        }
    }

    override fun onUserLeaveHint() {
        super.onUserLeaveHint()
        val request = pipRequest ?: return
        PipController.enterNow(this, request)
    }

    override fun onPictureInPictureModeChanged(
        isInPictureInPictureMode: Boolean,
        newConfig: Configuration,
    ) {
        super.onPictureInPictureModeChanged(isInPictureInPictureMode, newConfig)
        isInPip = isInPictureInPictureMode
    }

    private fun applyEdgeToEdge(darkMode: Boolean) {
        enableEdgeToEdge(
            statusBarStyle = SystemBarStyle.auto(Color.TRANSPARENT, Color.TRANSPARENT) { darkMode },
            navigationBarStyle = SystemBarStyle.auto(Color.TRANSPARENT, Color.TRANSPARENT) { darkMode },
        )
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            window.isNavigationBarContrastEnforced = false
        }
    }
}
