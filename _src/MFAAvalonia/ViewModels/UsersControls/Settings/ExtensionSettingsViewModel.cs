using System;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using MFAAvalonia.Configuration;
using MFAAvalonia.Helper;
using MFAAvalonia.ViewModels.Other;

namespace MFAAvalonia.ViewModels.UsersControls.Settings;

/// <summary>扩展同步偏好，采集服务接入后按这些配置运行。</summary>
public partial class ExtensionSettingsViewModel : ViewModelBase
{
    private bool _isSynchronizing;

    [ObservableProperty]
    private bool _autoReadEnabled;

    [ObservableProperty]
    private decimal _readIntervalSeconds;

    [ObservableProperty]
    private bool _autoWarehouseSyncEnabled;

    [ObservableProperty]
    private decimal _warehouseIntervalHours;

    protected override void Initialize()
    {
        base.Initialize();
        Instances.InstanceTabBarViewModel.PropertyChanged += OnInstanceTabBarPropertyChanged;
        LoadCurrentInstanceSettings();
    }

    partial void OnAutoReadEnabledChanged(bool value)
    {
        if (!_isSynchronizing) CurrentInstanceConfiguration.SetValue(ConfigurationKeys.ExtensionAutoReadEnabled, value);
    }

    partial void OnAutoWarehouseSyncEnabledChanged(bool value)
    {
        if (!_isSynchronizing) CurrentInstanceConfiguration.SetValue(ConfigurationKeys.ExtensionAutoWarehouseSyncEnabled, value);
    }

    partial void OnReadIntervalSecondsChanged(decimal value)
    {
        if (_isSynchronizing) return;
        var normalized = decimal.Clamp(decimal.Truncate(value), 1, 86400);
        if (value != normalized) ReadIntervalSeconds = normalized;
        CurrentInstanceConfiguration.SetValue(ConfigurationKeys.ExtensionReadIntervalSeconds, decimal.ToInt32(normalized));
    }

    partial void OnWarehouseIntervalHoursChanged(decimal value)
    {
        if (_isSynchronizing) return;
        var normalized = decimal.Clamp(decimal.Round(value * 2, MidpointRounding.AwayFromZero) / 2, 0.5m, 24m);
        if (value != normalized) WarehouseIntervalHours = normalized;
        var seconds = decimal.ToInt32(normalized * 3600);
        CurrentInstanceConfiguration.SetValue(ConfigurationKeys.ExtensionWarehouseIntervalSeconds, seconds);
    }

    private static InstanceConfiguration CurrentInstanceConfiguration =>
        Instances.InstanceTabBarViewModel.ActiveTab?.Processor.InstanceConfiguration ?? ConfigurationManager.CurrentInstance;

    private void OnInstanceTabBarPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(InstanceTabBarViewModel.ActiveTab))
            LoadCurrentInstanceSettings();
    }

    private void LoadCurrentInstanceSettings()
    {
        var config = CurrentInstanceConfiguration;
        _isSynchronizing = true;
        try
        {
            AutoReadEnabled = config.GetValue(ConfigurationKeys.ExtensionAutoReadEnabled, false);
            ReadIntervalSeconds = decimal.Clamp(config.GetValue(ConfigurationKeys.ExtensionReadIntervalSeconds, 5), 1, 86400);
            AutoWarehouseSyncEnabled = config.GetValue(ConfigurationKeys.ExtensionAutoWarehouseSyncEnabled, false);
            var configuredSeconds = config.GetValue(ConfigurationKeys.ExtensionWarehouseIntervalSeconds, 3600);
            var normalizedSeconds = decimal.Clamp(decimal.Round(configuredSeconds / 1800m, MidpointRounding.AwayFromZero) * 1800m, 1800m, 86400m);
            WarehouseIntervalHours = normalizedSeconds / 3600m;
        }
        finally
        {
            _isSynchronizing = false;
        }
    }
}
