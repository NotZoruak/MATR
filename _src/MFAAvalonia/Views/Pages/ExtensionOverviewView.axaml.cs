using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using MFAAvalonia.Configuration;
using MFAAvalonia.Extensions.MaaFW;
using MFAAvalonia.Helper;
using MFAAvalonia.Services;
using MFAAvalonia.Views.UserControls;
using Newtonsoft.Json;

namespace MFAAvalonia.Views.Pages;

/// <summary>承载 MATR 内置本丸扩展页面，并连接可选游戏日志读取器。</summary>
public partial class ExtensionOverviewView : UserControl
{
    private sealed record Entry(string Id, string Name, FluentIcons.Common.Icon Icon);
    private static readonly Entry[] Entries =
    [
        new("overview", "状态总览", FluentIcons.Common.Icon.DataBarVertical),
        new("teams", "部队状况", FluentIcons.Common.Icon.PeopleTeam),
        new("swords", "所持刀剑", FluentIcons.Common.Icon.List),
        new("harvest", "收获记录", FluentIcons.Common.Icon.History)
    ];

    private readonly Dictionary<string, Control> _views = new(StringComparer.Ordinal);
    private readonly List<TextBlock> _navigationLabels = [];
    private readonly ObservableCollection<ListBoxItem> _navigationItems = [];
    private bool _navigationOrderPending;
    private HonmaruUiSettings UiSettings => new(_configDirectory);
    private readonly IGameLogReader? _reader;
    private readonly string _configDirectory = AppPaths.ConfigDirectory;
    private readonly DispatcherTimer _readTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private GameOverviewSnapshot? _snapshot;
    private DateTimeOffset? _snapshotCollectedAt;
    private string _selected = "";
    private bool _navigationExpanded = true;
    private static readonly System.Threading.SemaphoreSlim ReaderGate = new(1, 1);
    private string _snapshotHonmaruId = HonmaruProfileService.SelectedId;
    private bool _reading;
    private bool _syncingWarehouse;
    private bool _automaticWasEnabled;
    private bool _warehouseAutomaticWasEnabled;
    private DateTime _nextRead = DateTime.MinValue;
    private DateTime _nextWarehouseSync = DateTime.MinValue;
    private string _polledInstanceId = "";
    private string _displayedDevice = "";
    private string _lastStaleWarning = "";

    public ExtensionOverviewView()
    {
        InitializeComponent();
        _reader = GameLogReaderPluginService.GetReader();
        if (_reader == null) return;
        LoadPausedPages();
        foreach (var entry in LoadNavigationOrder())
        {
            var label = new TextBlock { Text = entry.Name, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
            _navigationLabels.Add(label);
            var content = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 10 };
            content.Children.Add(new FluentIcons.Avalonia.Fluent.FluentIcon { Icon = entry.Icon, IconSize = FluentIcons.Common.IconSize.Size20 });
            content.Children.Add(label);
            var button = new ListBoxItem { Content = content, Tag = entry.Id };
            button.Classes.Add("extension-navigation");
            Avalonia.Automation.AutomationProperties.SetName(button, entry.Name);
            ToolTip.SetTip(button, entry.Name + "（拖动调整顺序）");
            ConfigurePageContextMenu(button, entry);
            _navigationItems.Add(button);
        }

        WorkspaceNavigation.ItemsSource = _navigationItems;
        _navigationItems.CollectionChanged += (_, _) => ScheduleNavigationOrderSave();
        SelectPage(Entries[0].Id);
        LoadSavedSnapshot();
        HonmaruProfileService.SelectedChanged += () => Dispatcher.UIThread.Post(ReloadSelectedHonmaru);
        _readTimer.Tick += async (_, _) => await PollAsync();
        _readTimer.Start();
        if (Avalonia.Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IControlledApplicationLifetime lifetime)
            lifetime.Exit += async (_, _) => await StopReaderAsync();
    }

    private void SelectPage(string id)
    {
        var view = GetOrCreatePage(id);

        _selected = id;
        WorkspaceContent.Children.Clear();
        WorkspaceContent.Children.Add(view);
        WorkspaceNavigation.SelectedItem = _navigationItems.FirstOrDefault(item => Equals(item.Tag, id));
    }

    private Control GetOrCreatePage(string id)
    {
        if (!_views.TryGetValue(id, out var view))
        {
            view = id switch
            {
                "overview" => new DefaultOverviewView(() => SyncWarehouseAsync(false)),
                "teams" => new TeamStatusView(),
                "swords" => new HeldSwordsView(),
                "harvest" => new HarvestRecordsView(Path.Combine(HonmaruProfileService.GetDataDirectory(HonmaruProfileService.SelectedId), "harvest")),
                _ => throw new InvalidOperationException("未知的本丸扩展页面：" + id)
            };
            _views[id] = view;
            UpdatePage(id, view, "等待读取游戏数据");
        }
        return view;
    }

    private void NavigationSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        // 拖动排序先移除再插入，暂时缺项时保留当前页面，待列表稳定后恢复选中。
        if (_navigationOrderPending || (_selected.Length > 0 && !_navigationItems.Any(item => Equals(item.Tag, _selected)))) return;
        if (WorkspaceNavigation.SelectedItem is ListBoxItem { Tag: string id } && id != _selected)
            SelectPage(id);
    }

    private IEnumerable<Entry> LoadNavigationOrder()
    {
        try
        {
            var ids = UiSettings.Read<string[]>("NavigationOrder") ?? [];
            return ids.Distinct(StringComparer.Ordinal)
                .Select(id => Entries.FirstOrDefault(entry => entry.Id == id))
                .OfType<Entry>()
                .Concat(Entries.Where(entry => !ids.Contains(entry.Id, StringComparer.Ordinal)))
                .ToArray();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            LoggerHelper.Warning("本丸导航顺序读取失败：" + exception.GetType().Name);
        }
        return Entries;
    }

    private void ScheduleNavigationOrderSave()
    {
        if (_navigationOrderPending) return;
        _navigationOrderPending = true;
        Dispatcher.UIThread.Post(() =>
        {
            _navigationOrderPending = false;
            WorkspaceNavigation.SelectedItem = _navigationItems.FirstOrDefault(item => Equals(item.Tag, _selected));
            try
            {
                UiSettings.Write("NavigationOrder", _navigationItems.Select(item => (string)item.Tag!).ToArray());
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
            {
                LoggerHelper.Warning("本丸导航顺序保存失败：" + exception.GetType().Name);
            }
        });
    }

    private void UpdatePage(string id, Control view, string status)
    {
        var paused = _pausedPages.Contains(id);
        var snapshot = paused ? _pausedPageSnapshots.GetValueOrDefault(id)?.Snapshot : _snapshot;
        if (paused) status = "已停用同步，显示已保存的数据";
        else if (view is not HarvestRecordsView || snapshot != null)
            _latestPageSnapshots[id] = new PausedPageSnapshot(snapshot, _snapshotCollectedAt);
        switch (view)
        {
            case DefaultOverviewView overview:
                overview.Update(snapshot, status);
                break;
            case TeamStatusView teams:
                if (snapshot == null) teams.ClearSnapshot(); else teams.SetSnapshot(snapshot);
                break;
            case HeldSwordsView swords:
                if (snapshot == null) swords.ClearSnapshot(); else swords.SetSnapshot(snapshot);
                break;
            case HarvestRecordsView harvest when snapshot != null:
                // 停用后只加载记录文件，不能从旧快照重新导入已被用户清除的记录。
                harvest.AddRecords(snapshot.Account, paused ? [] : snapshot.HarvestRecords);
                harvest.AddDutyRecords(snapshot.Account, paused ? [] : snapshot.DutyRecords);
                break;
        }
    }

    private void UpdatePages(string status)
    {
        foreach (var (id, view) in _views)
            if (!_pausedPages.Contains(id)) UpdatePage(id, view, status);
    }

    private async Task SyncWarehouseAsync(bool automatic)
    {
        var instanceConfiguration = Instances.InstanceTabBarViewModel.ActiveTab?.Processor.InstanceConfiguration;
        await SyncWarehouseSnapshotAsync(automatic, _snapshot, _snapshotHonmaruId, _snapshotCollectedAt, instanceConfiguration);
    }

    private async Task SyncWarehouseSnapshotAsync(
        bool automatic,
        GameOverviewSnapshot? snapshot,
        string honmaruId,
        DateTimeOffset? collectedAt,
        InstanceConfiguration? instanceConfiguration)
    {
        if (_syncingWarehouse || snapshot == null) return;
        _syncingWarehouse = true;
        try
        {
            using var scope = HonmaruProfileService.PushScope(honmaruId);
            using var lease = HonmaruCollectionLeaseService.TryAcquire(honmaruId, "warehouse");
            if (lease == null) return;
            var snapshotAt = snapshot.LatestResponseAt ?? collectedAt;
            var result = await Task.Run(() => HonmaruDataStoreService.SyncExtension(snapshot, snapshotAt));
            switch (result.Status)
            {
                case GameOverviewWarehouseSync.State.Saved:
                    _lastStaleWarning = "";
                    UpdateDataPersistenceService.NotifyWarehouseDataSaved();
                    if (!automatic) ToastHelper.Success("仓库同步", "仓库数据已同步并保存。");
                    break;
                case GameOverviewWarehouseSync.State.Unchanged:
                    if (!automatic) ToastHelper.Info("仓库同步", "没有新的资源数据，无需重复保存。");
                    break;
                case GameOverviewWarehouseSync.State.Stale:
                    var fingerprint = GameOverviewWarehouseSync.Fingerprint(snapshot);
                    if (!automatic || _lastStaleWarning != fingerprint) ToastHelper.Warn("仓库同步已拒绝", "游戏资源数据早于仓库最新记录，请先同步游戏数据。", 8);
                    _lastStaleWarning = fingerprint;
                    break;
                default:
                    if (!automatic) ToastHelper.Warn("无法同步仓库", "没有可确认的资源数据，请先同步游戏数据。");
                    break;
            }
        }
        catch (Exception exception)
        {
            ToastHelper.Warn("仓库同步失败", "未能保存，请检查本丸数据目录权限。");
            LoggerHelper.Warning("本丸扩展仓库同步失败，类型：" + exception.GetType().Name);
        }
        finally
        {
            var seconds = Math.Clamp(instanceConfiguration?.GetValue(ConfigurationKeys.ExtensionWarehouseIntervalSeconds, 3600) ?? 3600, 1800, 86400);
            _nextWarehouseSync = DateTime.UtcNow.AddSeconds(seconds);
            _syncingWarehouse = false;
        }
    }

    private async void ReadData(object? sender, RoutedEventArgs e) => await ReadAsync(false);

    private async Task PollAsync()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var view in _views.Values)
        {
            if (view is DefaultOverviewView overview) overview.Tick(now);
            else if (view is TeamStatusView teams) teams.Tick(now);
        }

        var activeTaskQueue = Instances.InstanceTabBarViewModel.ActiveTab?.TaskQueueViewModel;
        var instanceConfiguration = activeTaskQueue?.Processor.InstanceConfiguration;
        var instanceId = activeTaskQueue?.Processor.InstanceId ?? "";
        if (!StringComparer.Ordinal.Equals(instanceId, _polledInstanceId))
        {
            if (_automaticWasEnabled && _reader != null) await _reader.StopAsync();
            _polledInstanceId = instanceId;
            _automaticWasEnabled = false;
            _warehouseAutomaticWasEnabled = false;
            _nextRead = DateTime.MinValue;
            _nextWarehouseSync = DateTime.MinValue;
        }

        var enabled = instanceConfiguration?.GetValue(ConfigurationKeys.ExtensionAutoReadEnabled, false) == true;

        var stopped = !enabled && _automaticWasEnabled;
        _automaticWasEnabled = enabled;
        if (stopped && _reader != null) await _reader.StopAsync();
        if (enabled && !_reading && DateTime.UtcNow >= _nextRead) await ReadAsync(true);

        var autoWarehouse = instanceConfiguration?.GetValue(ConfigurationKeys.ExtensionAutoWarehouseSyncEnabled, false) == true;
        if (autoWarehouse && !_warehouseAutomaticWasEnabled) _nextWarehouseSync = DateTime.MinValue;
        _warehouseAutomaticWasEnabled = autoWarehouse;
        if (autoWarehouse && instanceConfiguration != null && instanceId.Length > 0 && !_syncingWarehouse && DateTime.UtcNow >= _nextWarehouseSync)
        {
            using var instanceLease = HonmaruCollectionLeaseService.TryAcquireInstance(instanceId);
            if (instanceLease == null)
            {
                var seconds = Math.Clamp(instanceConfiguration.GetValue(ConfigurationKeys.ExtensionWarehouseIntervalSeconds, 3600), 1800, 86400);
                _nextWarehouseSync = DateTime.UtcNow.AddSeconds(seconds);
            }
            else
            {
                var honmaruId = HonmaruProfileService.GetBoundHonmaruId(instanceId);
                var saved = await Task.Run(() => new GameOverviewDataStore(_configDirectory, honmaruId).LoadLatest());
                if (saved == null)
                {
                    var seconds = Math.Clamp(instanceConfiguration.GetValue(ConfigurationKeys.ExtensionWarehouseIntervalSeconds, 3600), 1800, 86400);
                    _nextWarehouseSync = DateTime.UtcNow.AddSeconds(seconds);
                }
                else
                {
                    await SyncWarehouseSnapshotAsync(true, saved.Snapshot, honmaruId, saved.CollectedAt, instanceConfiguration);
                }
            }
        }
    }

    private static string CurrentDeviceKey()
    {
        var device = Instances.InstanceTabBarViewModel.ActiveTab?.TaskQueueViewModel?.Processor.Config.AdbDevice;
        return device == null ? "" : device.AdbPath + "|" + device.AdbSerial;
    }

    private async Task ReadAsync(bool automatic)
    {
        if (_reading || !await ReaderGate.WaitAsync(0)) return;
        _reading = true;
        InstanceConfiguration? instanceConfiguration = null;
        ReadDataButton.IsEnabled = false;
        ReadStatusText.Text = "正在读取日志…";
        try
        {
            var taskQueue = Instances.InstanceTabBarViewModel.ActiveTab?.TaskQueueViewModel;
            if (taskQueue?.CurrentController != MaaControllerTypes.Adb) throw new InvalidOperationException("数据读取仅支持当前选择的 ADB 模拟器。");
            instanceConfiguration = taskQueue.Processor.InstanceConfiguration;
            using var instanceLease = HonmaruCollectionLeaseService.TryAcquireInstance(taskQueue.Processor.InstanceId)
                ?? throw new InvalidOperationException("该实例正在读取本丸数据，请稍后再试。");
            var honmaruId = HonmaruProfileService.GetBoundHonmaruId(taskQueue.Processor.InstanceId);
            if (!automatic && honmaruId != HonmaruProfileService.SelectedId)
                throw new InvalidOperationException("当前查看本丸与实例绑定不同，请先切换本丸或调整实例绑定。");
            using var scope = HonmaruProfileService.PushScope(honmaruId);
            var device = taskQueue.Processor.Config.AdbDevice;
            if (device == null || string.IsNullOrWhiteSpace(device.AdbSerial) || string.IsNullOrWhiteSpace(device.AdbPath)) throw new InvalidOperationException("请先在主页选择 ADB 设备。");
            var key = CurrentDeviceKey();
            var globalOptions = taskQueue.Processor.InstanceConfiguration.GetValue(
                ConfigurationKeys.GlobalOptionItems,
                new List<MaaInterface.MaaInterfaceSelectOption>());
            var clientTypeOption = globalOptions.FirstOrDefault(option => option.Name == "客户端类型");
            var customPackageOption = clientTypeOption?.SubOptions?.FirstOrDefault(option => option.Name == "其它客户端包名");
            string? customPackageName = null;
            customPackageOption?.Data?.TryGetValue("package_name", out customPackageName);
            var packageType = clientTypeOption?.Index == 1 ? ClientPackageType.Other : ClientPackageType.Official;
            var packageName = ClientPackageSettings.ResolvePackageName(packageType, customPackageName);
            var keepRoot = instanceConfiguration.GetValue(ConfigurationKeys.ExtensionAutoReadEnabled, false);
            _automaticWasEnabled |= keepRoot;
            var snapshot = await (_reader ?? throw new InvalidOperationException("游戏日志读取器不可用。"))
                .ReadAsync(device.AdbPath, device.AdbSerial, packageName, keepRoot);
            if (HonmaruProfileService.GetBoundHonmaruId(taskQueue.Processor.InstanceId) != honmaruId)
                throw new InvalidOperationException("读取期间实例绑定已变化，请重新同步。");
            var profile = HonmaruProfileService.Profiles.First(value => value.Id == honmaruId);
            if (string.IsNullOrWhiteSpace(profile.AccountUid))
            {
                if (automatic)
                {
                    ReadStatusText.Text = "请手动同步并确认首次账号关联。";
                    return;
                }
                if (!await HonmaruView.ConfirmAsync(this, "关联游戏账号", $"将游戏账号 {snapshot.Account} 关联到本丸“{profile.Name}”？")) return;
            }
            if (!HonmaruProfileService.TryBindAccount(honmaruId, snapshot.Account))
            {
                ToastHelper.Warn("账号不匹配", "该账号与本丸关联冲突，未保存数据。请检查实例绑定。");
                UnbindMismatchedAccountButton.IsVisible = true;
                return;
            }
            var collectedAt = DateTimeOffset.Now;
            await Task.Run(() => new GameOverviewDataStore(_configDirectory, honmaruId).Save(snapshot, collectedAt));
            if (honmaruId != HonmaruProfileService.SelectedId || key != CurrentDeviceKey()) return;
            _snapshotHonmaruId = honmaruId;
            _snapshot = snapshot;
            _snapshotCollectedAt = collectedAt;
            _displayedDevice = key;
            LastReadText.Text = collectedAt.ToLocalTime().ToString("MM-dd HH:mm:ss");
            ReadStatusText.Text = "";
            UnbindMismatchedAccountButton.IsVisible = false;
            UpdatePages("最近一次读取的账号状态");
        }
        catch (Exception exception)
        {
            ReadStatusText.Text = exception is InvalidOperationException or ArgumentException ? exception.Message : "读取失败，请检查模拟器连接。";
            UpdatePages("读取失败，保留上次结果");
            LoggerHelper.Warning("游戏数据读取失败，类型：" + exception.GetType().Name);
        }
        finally
        {
            var seconds = Math.Clamp(instanceConfiguration?.GetValue(ConfigurationKeys.ExtensionReadIntervalSeconds, 5) ?? 5, 1, 86400);
            _nextRead = DateTime.UtcNow.AddSeconds(seconds);
            _reading = false;
            ReaderGate.Release();
            ReadDataButton.IsEnabled = true;
        }
    }

    private void ReloadSelectedHonmaru()
    {
        _snapshot = null;
        _snapshotCollectedAt = null;
        _snapshotHonmaruId = HonmaruProfileService.SelectedId;
        _pausedPageSnapshots.Clear();
        _latestPageSnapshots.Clear();
        LoadPausedPages();
        _views.Clear();
        SelectPage(_selected);
        LastReadText.Text = "尚未同步";
        UpdatePages("尚未保存数据");
        LoadSavedSnapshot();
    }

    private void LoadSavedSnapshot()
    {
        try
        {
            var saved = new GameOverviewDataStore(_configDirectory, HonmaruProfileService.SelectedId).LoadLatest();
            if (saved == null) return;
            var profile = HonmaruProfileService.Profiles.First(value => value.Id == HonmaruProfileService.SelectedId);
            if (profile.AccountUid != null && profile.AccountUid != saved.Snapshot.Account)
            {
                ReadStatusText.Text = $"保存的快照账号 {saved.Snapshot.Account} 与本丸关联账号 {profile.AccountUid} 不一致。";
                UnbindMismatchedAccountButton.IsVisible = true;
                return;
            }
            _snapshot = saved.Snapshot;
            _snapshotCollectedAt = saved.CollectedAt;
            LastReadText.Text = saved.CollectedAt.ToLocalTime().ToString("MM-dd HH:mm:ss");
            UpdatePages("上次保存的数据");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            ReadStatusText.Text = "已保存数据加载失败，请重新同步。";
            LoggerHelper.Warning("本丸快照加载失败，类型：" + exception.GetType().Name);
        }
    }

    private async void UnbindMismatchedAccount(object? sender, RoutedEventArgs e)
    {
        var profile = HonmaruProfileService.Profiles.FirstOrDefault(value => value.Id == HonmaruProfileService.SelectedId);
        if (profile?.AccountUid == null) return;
        if (!await HonmaruView.ConfirmAsync(this, "解除本丸账号关联", $"确定解除本丸“{profile.Name}”与账号 {profile.AccountUid} 的关联吗？现有仓库、刀帐和快照数据会保留。")) return;
        try
        {
            HonmaruProfileService.UnbindAccount(profile.Id);
            ReadStatusText.Text = "账号关联已解除。请确认当前账号后重新同步。";
            UnbindMismatchedAccountButton.IsVisible = false;
        }
        catch (Exception exception) { ToastHelper.Warn("解绑失败", exception.Message); }
    }

    private async Task StopReaderAsync()
    {
        _readTimer.Stop();
        if (_reader == null) return;
        try { await _reader.StopAsync(); }
        catch (Exception exception) { LoggerHelper.Warning("停止游戏日志读取器失败：" + exception.GetType().Name); }
    }

    private void ToggleNavigation(object? sender, RoutedEventArgs e)
    {
        _navigationExpanded = !_navigationExpanded;
        NavigationPane.Width = _navigationExpanded ? 154 : 58;
        NavigationHeading.IsVisible = SyncButtonLabel.IsVisible = SyncDetails.IsVisible = SyncDivider.IsVisible = _navigationExpanded;
        foreach (var label in _navigationLabels) label.IsVisible = _navigationExpanded;
        NavigationToggleIcon.RenderTransform = new RotateTransform(_navigationExpanded ? 0 : 180);
        var description = _navigationExpanded ? "收起功能导航" : "展开功能导航";
        ToolTip.SetTip(NavigationToggle, description);
        Avalonia.Automation.AutomationProperties.SetName(NavigationToggle, description);
    }
}
