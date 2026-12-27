package com.aliothmoon.maafw.di

import com.aliothmoon.maafw.log.AppLogDetailViewModel
import com.aliothmoon.maafw.log.AppLogViewModel
import com.aliothmoon.maafw.log.RunLogArchiveViewModel
import com.aliothmoon.maafw.log.RunLogDetailViewModel
import com.aliothmoon.maafw.notification.LiveStyleViewModel
import com.aliothmoon.maafw.notification.NotificationSettingsViewModel
import com.aliothmoon.maafw.schedule.ScheduleViewModel
import com.aliothmoon.maafw.schedule.ScheduleWakeUnlockViewModel
import com.aliothmoon.maafw.schedule.ScheduleAppBlacklistViewModel
import com.aliothmoon.maafw.session.SessionViewModel
import com.aliothmoon.maafw.settings.LabSettingsManager
import com.aliothmoon.maafw.settings.LabSettingsViewModel
import com.aliothmoon.maafw.settings.SettingsViewModel
import com.aliothmoon.maafw.ui.SessionMessagePresenter
import com.aliothmoon.maafw.ui.honmaru.WorkRecordsViewModel
import com.aliothmoon.maafw.ui.honmaru.WarehouseViewModel
import com.aliothmoon.maafw.update.isActiveNetworkWifi
import com.aliothmoon.maafw.wallpaper.WallpaperViewModel
import org.koin.android.ext.koin.androidContext
import org.koin.core.module.dsl.singleOf
import org.koin.core.module.dsl.viewModel
import org.koin.core.module.dsl.viewModelOf
import org.koin.core.qualifier.named
import org.koin.dsl.module

val viewModelModule = module {
    viewModelOf(::RunLogArchiveViewModel)
    viewModelOf(::WorkRecordsViewModel)
    viewModelOf(::WarehouseViewModel)
    viewModelOf(::RunLogDetailViewModel)
    viewModelOf(::AppLogViewModel)
    viewModelOf(::AppLogDetailViewModel)
    viewModelOf(::NotificationSettingsViewModel)
    viewModelOf(::LiveStyleViewModel)
    viewModelOf(::WallpaperViewModel)
    single {
        SessionViewModel(
            projectRepository = get(),
            configurationStore = get(),
            runnerPort = get(),
            runLauncher = get(),
            previewPort = get(),
            permissionGateway = get(),
            servicePort = get(),
            displaySize = get(),
            appSettings = get(),
            focusDispatcher = get(),
            recorder = get(),
            gameFpsWatcher = get(),
            piInstall = get(),
            welcomeResolver = get(),
            labEnabledIds = get<LabSettingsManager>().enabledIds,
        )
    }
    single {
        SessionMessagePresenter(
            context = androidContext() as android.app.Application,
            session = get(),
            scope = get(named<AppCoroutineScope>()),
        )
    }
    viewModel {
        ScheduleViewModel(
            store = get(),
            alarms = get(),
            triggerLog = get(),
            configurationStore = get(),
            permissionGateway = get(),
            appSettings = get(),
            gestureStore = get(),
            context = androidContext(),
            labSettings = get(),
        )
    }
    viewModelOf(::ScheduleWakeUnlockViewModel)
    viewModelOf(::ScheduleAppBlacklistViewModel)
    viewModelOf(::LabSettingsViewModel)

    viewModel {
        SettingsViewModel(
            permissionGateway = get(),
            appSettings = get(),
            projectRepository = get(),
            updateService = get(),
            updateDownloader = get(),
            apkInstaller = get(),
            isWifiNetwork = { isActiveNetworkWifi(androidContext()) },
            labEnabledIds = get<LabSettingsManager>().enabledIds,
        )
    }
}
