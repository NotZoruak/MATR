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
import com.aliothmoon.maafw.settings.SettingsViewModel
import com.aliothmoon.maafw.ui.SessionMessagePresenter
import com.aliothmoon.maafw.wallpaper.WallpaperViewModel
import org.koin.android.ext.koin.androidContext
import org.koin.core.module.dsl.singleOf
import org.koin.core.module.dsl.viewModel
import org.koin.core.module.dsl.viewModelOf
import org.koin.core.qualifier.named
import org.koin.dsl.module

val viewModelModule = module {
    viewModelOf(::RunLogArchiveViewModel)
    viewModelOf(::RunLogDetailViewModel)
    viewModelOf(::AppLogViewModel)
    viewModelOf(::AppLogDetailViewModel)
    viewModelOf(::NotificationSettingsViewModel)
    viewModelOf(::LiveStyleViewModel)
    viewModelOf(::WallpaperViewModel)
    singleOf(::SessionViewModel)
    single {
        SessionMessagePresenter(
            context = androidContext() as android.app.Application,
            session = get(),
            scope = get(named<AppCoroutineScope>()),
        )
    }
    viewModelOf(::ScheduleViewModel)
    viewModelOf(::ScheduleWakeUnlockViewModel)
    viewModelOf(::ScheduleAppBlacklistViewModel)

    viewModel {
        SettingsViewModel(
            permissionGateway = get(),
            appSettings = get(),
            projectRepository = get(),
            updateService = get(),
            updateDownloader = get(),
            apkInstaller = get(),
        )
    }
}
