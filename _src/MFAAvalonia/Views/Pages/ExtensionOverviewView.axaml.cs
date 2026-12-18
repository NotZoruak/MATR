using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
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
using MFAAvalonia.ViewModels.Other;
using MFAAvalonia.Views.UserControls;
using Newtonsoft.Json;

namespace MFAAvalonia.Views.Pages;

/// <summary>承载 MATR 内置本丸扩展页面，并连接可选游戏日志读取器。</summary>
public partial class ExtensionOverviewView : UserControl
{
    private sealed class ReaderState(IGameLogReader reader)
    {
        public IGameLogReader Reader { get; } = reader;
        public SemaphoreSlim ReadGate { get; } = new(1, 1);
        public DateTime NextRead { get; set; } = DateTime.MinValue;
        public DateTime NextWarehouseSync { get; set; } = DateTime.MinValue;
        public bool AutomaticWasEnabled { get; set; }
    }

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
    private readonly string _configDirectory = AppPaths.ConfigDirectory;
    private readonly DispatcherTimer _readTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private GameOverviewSnapshot? _snapshot;
    private DateTimeOffset? _snapshotCollectedAt;
    private string _selected = "";
    private bool _navigationExpanded = true;
    private readonly Dictionary<string, ReaderState> _readerStates = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _pollGate = new(1, 1);
    private string _snapshotHonmaruId = HonmaruProfileService.SelectedId;
    private bool _syncingWarehouse;
    private string _lastStaleWarning = "";

    public ExtensionOverviewView()
    {
        InitializeComponent();
        if (!GameLogReaderPluginService.IsAvailable) return;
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
            lifetime.Exit += async (_, _) => await StopReadersAsync();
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
                // 页面只展示已经保存的历史，不从旧快照重新导入已清除的记录。
                try { harvest.Reload(snapshot.Account); }
                catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
                {
                    ReadStatusText.Text = "收获历史加载失败，请检查记录文件及访问权限。";
                    LoggerHelper.Warning($"收获历史加载失败：{exception.GetType().Name}");
                }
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
        var selectedHonmaruId = HonmaruProfileService.SelectedId;
        var tab = Instances.InstanceTabBarViewModel.Tabs.FirstOrDefault(value =>
            HonmaruProfileService.GetBoundHonmaruId(value.InstanceId) == selectedHonmaruId && value.IsRunning)
            ?? Instances.InstanceTabBarViewModel.Tabs.FirstOrDefault(value =>
                HonmaruProfileService.GetBoundHonmaruId(value.InstanceId) == selectedHonmaruId);
        var instanceConfiguration = tab?.Processor.InstanceConfiguration;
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
        finally { _syncingWarehouse = false; }
    }

    private async void ReadData(object? sender, RoutedEventArgs e) => await ReadAsync(false);

    private async Task PollAsync()
    {
        if (!await _pollGate.WaitAsync(0)) return;
        try
        {
            var now = DateTimeOffset.UtcNow;
            foreach (var view in _views.Values)
            {
                if (view is DefaultOverviewView overview) overview.Tick(now);
                else if (view is TeamStatusView teams) teams.Tick(now);
            }

            var tabs = Instances.InstanceTabBarViewModel.Tabs.ToArray();
            var instanceIds = tabs.Select(tab => tab.InstanceId).ToHashSet(StringComparer.Ordinal);
            foreach (var removedId in _readerStates.Keys.Where(id => !instanceIds.Contains(id)).ToArray())
            {
                var removed = _readerStates[removedId];
                _readerStates.Remove(removedId);
                await DisposeReaderStateAsync(removed);
            }

            await Task.WhenAll(tabs.Select(ProcessAutomaticReadAsync));
            foreach (var tab in tabs) await ProcessAutomaticWarehouseSyncAsync(tab);
        }
        finally { _pollGate.Release(); }
    }

    private async Task ProcessAutomaticReadAsync(InstanceTabViewModel tab)
    {
        var instanceId = tab.InstanceId;
        var configuration = tab.Processor.InstanceConfiguration;
        var enabled = tab.IsRunning
            && tab.TaskQueueViewModel.CurrentController == MaaControllerTypes.Adb
            && configuration.GetValue(ConfigurationKeys.ExtensionAutoReadEnabled, false);

        if (!_readerStates.TryGetValue(instanceId, out var state))
        {
            if (!enabled) return;
            state = CreateReaderState(instanceId);
            if (state == null) return;
        }

        if (!enabled)
        {
            if (state.AutomaticWasEnabled)
            {
                await state.ReadGate.WaitAsync();
                try { await state.Reader.StopAsync(); }
                catch (Exception exception) { LoggerHelper.Warning($"停止实例 {instanceId} 的游戏日志读取失败：{exception.GetType().Name}"); }
                finally { state.ReadGate.Release(); }
            }
            state.AutomaticWasEnabled = false;
            return;
        }

        state.AutomaticWasEnabled = true;
        if (DateTime.UtcNow >= state.NextRead) await ReadAsync(true, tab);
    }

    private async Task ProcessAutomaticWarehouseSyncAsync(InstanceTabViewModel tab)
    {
        var instanceId = tab.InstanceId;
        var configuration = tab.Processor.InstanceConfiguration;
        if (!configuration.GetValue(ConfigurationKeys.ExtensionAutoWarehouseSyncEnabled, false)) return;
        if (!_readerStates.TryGetValue(instanceId, out var state))
        {
            state = CreateReaderState(instanceId);
            if (state == null) return;
        }
        if (_syncingWarehouse || DateTime.UtcNow < state.NextWarehouseSync) return;

        var seconds = Math.Clamp(configuration.GetValue(ConfigurationKeys.ExtensionWarehouseIntervalSeconds, 3600), 1800, 86400);
        using var instanceLease = HonmaruCollectionLeaseService.TryAcquireInstance(instanceId);
        if (instanceLease == null)
        {
            state.NextWarehouseSync = DateTime.UtcNow.AddSeconds(seconds);
            return;
        }

        try
        {
            var honmaruId = HonmaruProfileService.GetBoundHonmaruId(instanceId);
            var saved = await Task.Run(() => new GameOverviewDataStore(_configDirectory, honmaruId).LoadLatest());
            if (saved != null)
                await SyncWarehouseSnapshotAsync(true, saved.Snapshot, honmaruId, saved.CollectedAt, configuration);
        }
        catch (Exception exception)
        {
            LoggerHelper.Warning($"实例 {instanceId} 的自动仓库同步失败：{exception.GetType().Name}");
        }
        finally { state.NextWarehouseSync = DateTime.UtcNow.AddSeconds(seconds); }
    }

    private ReaderState? CreateReaderState(string instanceId)
    {
        var reader = GameLogReaderPluginService.CreateReader();
        if (reader == null) return null;
        var state = new ReaderState(reader);
        _readerStates[instanceId] = state;
        return state;
    }

    private static async Task DisposeReaderStateAsync(ReaderState state)
    {
        await state.ReadGate.WaitAsync();
        try
        {
            try { await state.Reader.DisposeAsync(); }
            catch (Exception exception) { LoggerHelper.Warning("释放游戏日志读取器失败：" + exception.GetType().Name); }
        }
        finally
        {
            state.ReadGate.Release();
            state.ReadGate.Dispose();
        }
    }

    private async Task ReadAsync(bool automatic, InstanceTabViewModel? targetTab = null)
    {
        targetTab ??= Instances.InstanceTabBarViewModel.ActiveTab;
        InstanceConfiguration? instanceConfiguration = null;
        ReaderState? state = null;
        string? honmaruId = null;
        var gateAcquired = false;
        if (!automatic)
        {
            ReadDataButton.IsEnabled = false;
            ReadStatusText.Text = "正在读取日志…";
        }
        try
        {
            var taskQueue = targetTab?.TaskQueueViewModel;
            if (taskQueue?.CurrentController != MaaControllerTypes.Adb) throw new InvalidOperationException("数据读取仅支持 ADB 模拟器实例。");
            instanceConfiguration = taskQueue.Processor.InstanceConfiguration;
            var instanceId = taskQueue.Processor.InstanceId;
            state = _readerStates.GetValueOrDefault(instanceId) ?? CreateReaderState(instanceId)
                ?? throw new InvalidOperationException("游戏日志读取器不可用。");
            if (!await state.ReadGate.WaitAsync(0))
            {
                var seconds = Math.Clamp(instanceConfiguration.GetValue(ConfigurationKeys.ExtensionReadIntervalSeconds, 5), 1, 86400);
                state.NextRead = DateTime.UtcNow.AddSeconds(seconds);
                if (!automatic) ReadStatusText.Text = "该实例正在读取游戏日志，请稍后再试。";
                return;
            }
            gateAcquired = true;

            using var instanceLease = HonmaruCollectionLeaseService.TryAcquireInstance(instanceId)
                ?? throw new InvalidOperationException("该实例正在读取本丸数据，请稍后再试。");
            honmaruId = HonmaruProfileService.GetBoundHonmaruId(instanceId);
            if (!automatic && honmaruId != HonmaruProfileService.SelectedId)
                throw new InvalidOperationException("当前查看本丸与实例绑定不同，请先切换本丸或调整实例绑定。");
            using var honmaruLease = HonmaruCollectionLeaseService.TryAcquire(honmaruId, "game-log")
                ?? throw new InvalidOperationException("该本丸正在从其他实例读取游戏日志，请稍后再试。");
            using var scope = HonmaruProfileService.PushScope(honmaruId);
            var device = taskQueue.Processor.Config.AdbDevice;
            if (device == null || string.IsNullOrWhiteSpace(device.AdbSerial) || string.IsNullOrWhiteSpace(device.AdbPath)) throw new InvalidOperationException("请先在主页选择 ADB 设备。");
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
            var snapshot = await state.Reader.ReadAsync(device.AdbPath, device.AdbSerial, packageName, keepRoot);
            if (HonmaruProfileService.GetBoundHonmaruId(instanceId) != honmaruId)
                throw new InvalidOperationException("读取期间实例绑定已变化，请重新同步。");
            var profile = HonmaruProfileService.Profiles.First(value => value.Id == honmaruId);
            if (string.IsNullOrWhiteSpace(profile.AccountUid))
            {
                if (automatic)
                {
                    if (honmaruId == HonmaruProfileService.SelectedId) ReadStatusText.Text = "请手动同步并确认首次账号关联。";
                    return;
                }
                if (!await HonmaruView.ConfirmAsync(this, "关联游戏账号", $"将游戏账号 {snapshot.Account} 关联到本丸“{profile.Name}”？")) return;
                if (!HonmaruProfileService.TryBindAccount(honmaruId, snapshot.Account))
                    throw new InvalidOperationException("账号与其他本丸关联冲突，未保存数据。");
            }
            else if (profile.AccountUid != snapshot.Account)
            {
                if (!automatic) ToastHelper.Warn("账号不匹配", "游戏账号与本丸关联冲突，未保存数据。请检查实例绑定。");
                if (honmaruId == HonmaruProfileService.SelectedId)
                {
                    ReadStatusText.Text = $"实例读取到账号 {snapshot.Account}，与本丸关联账号 {profile.AccountUid} 不一致。";
                    UnbindMismatchedAccountButton.IsVisible = true;
                }
                return;
            }
            var collectedAt = DateTimeOffset.Now;
            await Task.Run(() => new GameOverviewDataStore(_configDirectory, honmaruId).Save(snapshot, collectedAt));
            LoggerHelper.Debug($"实例 {instanceId} 已保存游戏快照，包含收获 {snapshot.HarvestRecords.Count} 条、内番 {snapshot.DutyRecords.Count} 条。");
            if (honmaruId != HonmaruProfileService.SelectedId) return;
            _snapshotHonmaruId = honmaruId;
            _snapshot = snapshot;
            _snapshotCollectedAt = collectedAt;
            LastReadText.Text = collectedAt.ToLocalTime().ToString("MM-dd HH:mm:ss");
            ReadStatusText.Text = "";
            UnbindMismatchedAccountButton.IsVisible = false;
            UpdatePages("最近一次读取的账号状态");
        }
        catch (Exception exception)
        {
            if (!automatic || honmaruId == HonmaruProfileService.SelectedId)
            {
                ReadStatusText.Text = exception is InvalidOperationException or ArgumentException ? exception.Message : "读取失败，请检查模拟器连接。";
                UpdatePages("读取失败，保留上次结果");
            }
            LoggerHelper.Warning($"实例 {targetTab?.InstanceId ?? "<未知>"} 的游戏数据读取失败（自动读取={automatic}），类型：{exception.GetType().Name}，{exception.Message}");
        }
        finally
        {
            if (state != null && gateAcquired)
            {
                var seconds = Math.Clamp(instanceConfiguration?.GetValue(ConfigurationKeys.ExtensionReadIntervalSeconds, 5) ?? 5, 1, 86400);
                state.NextRead = DateTime.UtcNow.AddSeconds(seconds);
                state.ReadGate.Release();
            }
            if (!automatic) ReadDataButton.IsEnabled = true;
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

    private async Task StopReadersAsync()
    {
        _readTimer.Stop();
        await _pollGate.WaitAsync();
        try
        {
            foreach (var state in _readerStates.Values)
                await DisposeReaderStateAsync(state);
            _readerStates.Clear();
        }
        finally { _pollGate.Release(); }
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
