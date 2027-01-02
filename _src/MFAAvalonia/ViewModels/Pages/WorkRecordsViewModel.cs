using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MFAAvalonia.Helper;
using MFAAvalonia.Models;
using MFAAvalonia.Services;
using MFAAvalonia.Extensions.MaaFW;
using MFAAvalonia.ViewModels.UsersControls;
using SukiUI.Controls;
using SukiUI.Dialogs;
using SukiUI.MessageBox;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace MFAAvalonia.ViewModels.Pages;

/// <summary>工作记录页：解析日志并展示运行记录</summary>
public partial class WorkRecordsViewModel : ViewModelBase
{
    private WorkRecordScope? _scope;
    private string SavedRecordsPath => Path.Combine(AppPaths.ConfigDirectory, "saved_work_records.json");
    private string ReportSnapshotsPath => Path.Combine(AppPaths.ConfigDirectory, "work_report_snapshots.json");

    /// <summary>运行记录列表（时间倒序）</summary>
    [ObservableProperty] private ObservableCollection<WorkRecord> _records = [];

    /// <summary>长期保存的工作记录。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSavedRecords))]
    private ObservableCollection<SavedWorkRecord> _savedRecords = [];

    /// <summary>当前从日志记录中选中的项目。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSaveSelectedRecords))]
    [NotifyPropertyChangedFor(nameof(ShowSelectedStatus))]
    private ObservableCollection<WorkRecord> _selectedLogRecords = [];

    /// <summary>当前从已保存记录中选中的项目。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanMergeSavedRecords))]
    [NotifyPropertyChangedFor(nameof(CanRenameSavedRecord))]
    [NotifyPropertyChangedFor(nameof(CanDeleteSavedRecords))]
    [NotifyPropertyChangedFor(nameof(CanEditResourceGains))]
    [NotifyPropertyChangedFor(nameof(ShowEditResourceGainsButton))]
    [NotifyPropertyChangedFor(nameof(SelectedTimeText))]
    [NotifyPropertyChangedFor(nameof(ShowSelectedStatus))]
    private ObservableCollection<SavedWorkRecord> _selectedSavedRecords = [];

    /// <summary>当前选中记录</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedDurationText))]
    [NotifyPropertyChangedFor(nameof(SelectedResourcesText))]
    [NotifyPropertyChangedFor(nameof(SelectedResourceGainCountText))]
    [NotifyPropertyChangedFor(nameof(SelectedResourceItems))]
    [NotifyPropertyChangedFor(nameof(SelectedHasResources))]
    [NotifyPropertyChangedFor(nameof(ShowResourceGainSection))]
    [NotifyPropertyChangedFor(nameof(SelectedSwordDropsText))]
    [NotifyPropertyChangedFor(nameof(SelectedHasSwordDrops))]
    [NotifyPropertyChangedFor(nameof(SelectedSwordDropGroups))]
    [NotifyPropertyChangedFor(nameof(SelectedSwordDropTotalText))]
    [NotifyPropertyChangedFor(nameof(SelectedHasSkippedSilhouettes))]
    [NotifyPropertyChangedFor(nameof(SelectedSkippedSilhouetteTotalText))]
    [NotifyPropertyChangedFor(nameof(SelectedSkippedSilhouetteGroups))]
    [NotifyPropertyChangedFor(nameof(SelectedHasOutcomes))]
    [NotifyPropertyChangedFor(nameof(SelectedLogisticsSummaryText))]
    [NotifyPropertyChangedFor(nameof(SelectedLogisticsDispatchCountText))]
    [NotifyPropertyChangedFor(nameof(SelectedHasLogisticsSummary))]
    [NotifyPropertyChangedFor(nameof(SelectedHasLogisticsDispatch))]
    [NotifyPropertyChangedFor(nameof(SelectedHasLogisticsDispatchDetails))]
    [NotifyPropertyChangedFor(nameof(SelectedLogisticsDispatchTexts))]
    [NotifyPropertyChangedFor(nameof(SelectedHasLogisticsRepairs))]
    [NotifyPropertyChangedFor(nameof(SelectedLogisticsRepairTexts))]
    [NotifyPropertyChangedFor(nameof(SelectedHasLogisticsNaibanResults))]
    [NotifyPropertyChangedFor(nameof(SelectedLogisticsNaibanResultTexts))]
    [NotifyPropertyChangedFor(nameof(SelectedHasLogisticsNaibanOutfits))]
    [NotifyPropertyChangedFor(nameof(SelectedLogisticsNaibanOutfitTexts))]
    [NotifyPropertyChangedFor(nameof(SelectedHasLogistics))]
    [NotifyPropertyChangedFor(nameof(SelectedSpecialEventsText))]
    [NotifyPropertyChangedFor(nameof(SelectedHasSpecialEvents))]
    [NotifyPropertyChangedFor(nameof(SelectedHasReturnHome))]
    [NotifyPropertyChangedFor(nameof(SelectedHasFlowerBrush))]
    [NotifyPropertyChangedFor(nameof(SelectedHasSortie))]
    [NotifyPropertyChangedFor(nameof(SelectedHasRound))]
    [NotifyPropertyChangedFor(nameof(SelectedTimeText))]
    [NotifyPropertyChangedFor(nameof(SelectedConfigSourceText))]
    private WorkRecord? _selectedRecord;

    /// <summary>多选时显示的提示或合并预览。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectionSummary))]
    private string _selectionSummary = "";

    /// <summary>任务概况卡片内容是否展开。</summary>
    [ObservableProperty] private bool _isTaskSummaryExpanded = true;

    /// <summary>任务收获卡片内容是否展开。</summary>
    [ObservableProperty] private bool _isTaskOutcomeExpanded = true;

    /// <summary>资源收获是否处于页内编辑状态。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditResourceGains))]
    [NotifyPropertyChangedFor(nameof(ShowResourceGainSection))]
    [NotifyPropertyChangedFor(nameof(ShowEditResourceGainsButton))]
    private bool _isEditingResourceGains;

    /// <summary>当前编辑中的资源草稿。</summary>
    [ObservableProperty] private ObservableCollection<ResourceGainEditItem> _resourceGainEditItems = [];

    /// <summary>资源编辑校验提示。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResourceGainEditError))]
    private string _resourceGainEditError = "";

    /// <summary>后勤记录卡片内容是否展开。</summary>
    [ObservableProperty] private bool _isLogisticsExpanded = true;

    /// <summary>派遣远征具体记录是否展开。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedLogisticsDispatchToggleText))]
    private bool _isLogisticsDispatchExpanded;

    /// <summary>特殊情况卡片内容是否展开。</summary>
    [ObservableProperty] private bool _isSpecialEventsExpanded = true;

    /// <summary>收起或展开任务概况卡片内容。</summary>
    [RelayCommand]
    private void ToggleTaskSummary() => IsTaskSummaryExpanded = !IsTaskSummaryExpanded;

    /// <summary>收起或展开任务收获卡片内容。</summary>
    [RelayCommand]
    private void ToggleTaskOutcome() => IsTaskOutcomeExpanded = !IsTaskOutcomeExpanded;

    /// <summary>收起或展开后勤记录卡片内容。</summary>
    [RelayCommand]
    private void ToggleLogistics() => IsLogisticsExpanded = !IsLogisticsExpanded;

    /// <summary>收起或展开派遣远征的具体记录。</summary>
    [RelayCommand]
    private void ToggleLogisticsDispatch() => IsLogisticsDispatchExpanded = !IsLogisticsDispatchExpanded;

    /// <summary>收起或展开特殊情况卡片内容。</summary>
    [RelayCommand]
    private void ToggleSpecialEvents() => IsSpecialEventsExpanded = !IsSpecialEventsExpanded;

    partial void OnSelectedRecordChanged(WorkRecord? value)
    {
        IsLogisticsDispatchExpanded = false;
        OnPropertyChanged(nameof(ShowReport));
    }

    public bool HasSavedRecords => SavedRecords.Count > 0;
    public bool CanSaveSelectedRecords => SelectedLogRecords.Count > 0
        && SelectedLogRecords.Select(record => record.TaskName).Distinct(StringComparer.Ordinal).Count() == 1
        && SelectedLogRecords.All(record => record.Status != "进行中");
    public bool CanMergeSavedRecords => SelectedSavedRecords.Count > 1
        && SelectedSavedRecords.Select(record => record.TaskName).Distinct(StringComparer.Ordinal).Count() == 1;
    public bool CanRenameSavedRecord => SelectedSavedRecords.Count == 1;
    public bool CanDeleteSavedRecords => SelectedSavedRecords.Count > 0;
    public bool CanEditResourceGains => SelectedSavedRecords.Count == 1
        && SelectedSavedRecords[0].Segments.Count <= 1;
    public bool ShowEditResourceGainsButton => CanEditResourceGains && !IsEditingResourceGains;
    public bool ShowResourceGainSection => SelectedHasResources || CanEditResourceGains;
    public bool HasResourceGainEditError => !string.IsNullOrWhiteSpace(ResourceGainEditError);
    public bool ShowSelectedStatus => SelectedSavedRecords.Count == 0;
    public bool HasSelectionSummary => !string.IsNullOrWhiteSpace(SelectionSummary);

    /// <summary>刀种展示顺序</summary>
    private static readonly string[] TypeOrder = WorkRecordBuilder.SwordTypeOrder;

    /// <summary>刀剑名称到刀种的映射，用于跳过剪影按刀种排序。</summary>
    private static readonly Dictionary<string, string> SwordTypeByName = SwordCatalogService
        .Load(Path.Combine(AppPaths.ResourceDirectory, "base", "SwordBookCatalog.json"))
        .ToDictionary(entry => entry.BaseName, entry => entry.Type, StringComparer.Ordinal);

    /// <summary>资源展示顺序</summary>
    private static readonly string[] ResourceOrder =
        ["木炭", "玉钢", "冷却材", "砥石", "委托符", "加速符", "小判", "小判箱"];

    /// <summary>刷新：重新扫描全部日志并重建列表</summary>
    [RelayCommand]
    private void Refresh()
    {
        try
        {
            var entries = new List<LogEntry>();
            var dir = AppPaths.LogsDirectory;
            if (Directory.Exists(dir))
            {
                foreach (var file in Directory.GetFiles(dir, "log-*.log").OrderBy(f => f))
                    entries.AddRange(LogParser.ParseFile(file));
            }

            var scope = new WorkRecordScope(HonmaruProfileService.SelectedId, HonmaruProfileService.GetBoundHonmaruId);
            LoadScope(scope, WorkRecordBuilder.Build(entries), ReportSnapshotsPath, SavedRecordsPath);
        }
        catch (Exception ex)
        {
            // 切换失败时不可继续展示或编辑上一个本丸的数据。
            _reportSnapshots = [];
            Records = [];
            SavedRecords = [];
            SetSelectedLogRecords([]);
            LoggerHelper.Error($"工作记录刷新失败：{ex.Message}");
        }
    }

    internal void LoadScope(WorkRecordScope scope, List<WorkRecord> records, string snapshotPath, string archivePath)
    {
        SetSelectedLogRecords([]);
        _scope = scope;
        // 所有本丸共同更新历史快照，避免未打开页面的本丸在日志清理后丢失日报。
        RefreshReportSnapshots(records, snapshotPath);
        var runs = records.Where(scope.Includes).OrderByDescending(r => r.StartTime).ToList();
        var archives = scope.Partition(SavedWorkRecordStore.Load(archivePath))
            .Where(record => record.HonmaruId == scope.Id).ToList();
        ApplyConfigDisplayNames(runs);
        ApplyConfigDisplayNames(archives);
        Records = new ObservableCollection<WorkRecord>(runs);
        SavedRecords = new ObservableCollection<SavedWorkRecord>(archives);
        SetSelectedLogRecords([]);
    }

    /// <summary>根据实例 ID 动态取得当前页签名称。</summary>
    private static void ApplyConfigDisplayNames(IEnumerable<WorkRecord> records)
    {
        foreach (var record in records)
            record.DisplayConfigName = ResolveConfigDisplayName(record.ConfigName);
    }

    /// <summary>根据实例 ID 动态取得当前页签名称。</summary>
    private static void ApplyConfigDisplayNames(IEnumerable<SavedWorkRecord> records)
    {
        foreach (var record in records)
            record.DisplayConfigName = ResolveConfigDisplayName(record.ConfigName);
    }

    private static string ResolveConfigDisplayName(string configId)
    {
        if (string.IsNullOrWhiteSpace(configId))
            return "";

        var instance = MaaProcessorManager.Instance.GetAllInstanceIdsAndNames()
            .FirstOrDefault(item => string.Equals(item.Id, configId, StringComparison.Ordinal));
        return string.IsNullOrWhiteSpace(instance.Name) ? configId : instance.Name;
    }

    /// <summary>由页面同步日志记录的多选状态。</summary>
    public void SetSelectedLogRecords(IEnumerable<WorkRecord> records)
    {
        if (IsEditingResourceGains)
            CancelResourceGainEdit();
        SelectedSavedRecords.Clear();
        SelectedLogRecords = new ObservableCollection<WorkRecord>(records);
        if (SelectedLogRecords.Count == 1)
        {
            SelectedRecord = SelectedLogRecords[0];
            SelectionSummary = "";
        }
        else if (SelectedLogRecords.Count > 1 && CanSaveSelectedRecords)
        {
            SelectedRecord = SavedWorkRecordService.Merge(SelectedLogRecords, "").ToWorkRecord();
            SelectionSummary = $"已选择 {SelectedLogRecords.Count} 条记录，可合并保存";
        }
        else
        {
            SelectedRecord = null;
            SelectionSummary = BuildLogMergeFailureSummary();
        }
        NotifySelectionCommands();
    }

    /// <summary>生成日志记录无法合并时的具体原因。</summary>
    private string BuildLogMergeFailureSummary()
    {
        if (SelectedLogRecords.Count <= 1)
            return "";

        var reasons = new List<string>();
        if (SelectedLogRecords.Any(record => record.Status == "进行中"))
            reasons.Add("进行中的任务无法合并");
        if (SelectedLogRecords.Select(record => record.TaskName)
            .Distinct(StringComparer.Ordinal).Count() > 1)
            reasons.Add("不同任务无法合并");

        if (reasons.Count == 0)
            reasons.Add("当前记录无法合并");

        return $"已选择 {SelectedLogRecords.Count} 条记录，{string.Join("或", reasons)}";
    }

    /// <summary>由页面同步已保存记录的多选状态。</summary>
    public void SetSelectedSavedRecords(IEnumerable<SavedWorkRecord> records)
    {
        if (IsEditingResourceGains)
            CancelResourceGainEdit();
        SelectedLogRecords.Clear();
        SelectedSavedRecords = new ObservableCollection<SavedWorkRecord>(records);
        if (SelectedSavedRecords.Count == 1)
        {
            SelectedRecord = SelectedSavedRecords[0].ToWorkRecord();
            SelectionSummary = "";
        }
        else if (SelectedSavedRecords.Count > 1 && CanMergeSavedRecords)
        {
            SelectedRecord = SavedWorkRecordService.Merge(
                SelectedSavedRecords, "").ToWorkRecord();
            SelectionSummary = $"已选择 {SelectedSavedRecords.Count} 条已保存记录，可合并";
        }
        else
        {
            SelectedRecord = null;
            SelectionSummary = SelectedSavedRecords.Count > 1
                ? $"已选择 {SelectedSavedRecords.Count} 条不同任务，无法合并"
                : "";
        }
        NotifySelectionCommands();
    }

    private void NotifySelectionCommands()
    {
        OnPropertyChanged(nameof(SaveLabel));
        OnPropertyChanged(nameof(CanSaveSelectedRecords));
        OnPropertyChanged(nameof(CanMergeSavedRecords));
        OnPropertyChanged(nameof(CanRenameSavedRecord));
        OnPropertyChanged(nameof(CanDeleteSavedRecords));
        OnPropertyChanged(nameof(CanEditResourceGains));
        SaveCommand.NotifyCanExecuteChanged();
        MergeSavedCommand.NotifyCanExecuteChanged();
        RenameSavedCommand.NotifyCanExecuteChanged();
        DeleteSavedCommand.NotifyCanExecuteChanged();
        EditResourceGainsCommand.NotifyCanExecuteChanged();
        SaveResourceGainsCommand.NotifyCanExecuteChanged();
        if (IsEditingResourceGains && !CanEditResourceGains)
            CancelResourceGainEdit();
    }

    /// <summary>开始编辑单段已保存记录的资源收获。</summary>
    [RelayCommand(CanExecute = nameof(CanEditResourceGains))]
    private void EditResourceGains()
    {
        if (SelectedSavedRecords.Count != 1)
            return;

        var record = SelectedSavedRecords[0];
        ResourceGainEditItems = new ObservableCollection<ResourceGainEditItem>(
            record.ResourceGains
                .OrderBy(item => Array.IndexOf(ResourceOrder, item.Key) is var i && i < 0 ? int.MaxValue : i)
                .Select(item => new ResourceGainEditItem(
                    item.Key,
                    item.Value.ToString(),
                    record.ResourceGainCounts.TryGetValue(item.Key, out var count) ? count.ToString() : "")));
        ResourceGainEditError = "";
        IsEditingResourceGains = true;
    }

    /// <summary>在资源草稿末尾新增一行。</summary>
    [RelayCommand]
    private void AddResourceGain() => ResourceGainEditItems.Add(new ResourceGainEditItem("", "", ""));

    /// <summary>删除指定资源草稿行。</summary>
    [RelayCommand]
    private void RemoveResourceGain(ResourceGainEditItem? item)
    {
        if (item is not null)
            ResourceGainEditItems.Remove(item);
    }

    /// <summary>校验并保存资源编辑结果。</summary>
    [RelayCommand(CanExecute = nameof(CanEditResourceGains))]
    private void SaveResourceGains()
    {
        var gains = new Dictionary<string, int>(StringComparer.Ordinal);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var item in ResourceGainEditItems)
        {
            var name = item.Name.Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                ResourceGainEditError = "资源名称不能为空。";
                return;
            }
            if (!int.TryParse(item.Amount, out var amount) || amount <= 0)
            {
                ResourceGainEditError = $"“{name}”的总数量必须是大于 0 的整数。";
                return;
            }
            if (gains.ContainsKey(name))
            {
                ResourceGainEditError = $"资源“{name}”重复，请合并到同一行。";
                return;
            }
            gains[name] = amount;

            if (!string.IsNullOrWhiteSpace(item.Count))
            {
                if (!int.TryParse(item.Count, out var count) || count <= 0)
                {
                    ResourceGainEditError = $"“{name}”的获取次数必须是大于 0 的整数，或留空。";
                    return;
                }
                counts[name] = count;
            }
        }

        if (SelectedSavedRecords.Count != 1 || !CanEditResourceGains)
            return;

        var record = SelectedSavedRecords[0];
        if (record.Segments.Count == 0)
            record.Segments.Add(SavedWorkRecordSegment.FromLegacyRecord(record));

        var previousGains = record.ResourceGains;
        var previousCounts = record.ResourceGainCounts;
        var previousSegmentGains = record.Segments[0].ResourceGains;
        var previousSegmentCounts = record.Segments[0].ResourceGainCounts;
        record.ResourceGains = new Dictionary<string, int>(gains, StringComparer.Ordinal);
        record.ResourceGainCounts = new Dictionary<string, int>(counts, StringComparer.Ordinal);
        record.Segments[0].ResourceGains = new Dictionary<string, int>(gains, StringComparer.Ordinal);
        record.Segments[0].ResourceGainCounts = new Dictionary<string, int>(counts, StringComparer.Ordinal);

        try
        {
            PersistSavedRecords();
            SelectedRecord = record.ToWorkRecord();
            ResourceGainEditError = "";
            IsEditingResourceGains = false;
        }
        catch (Exception ex)
        {
            record.ResourceGains = previousGains;
            record.ResourceGainCounts = previousCounts;
            record.Segments[0].ResourceGains = previousSegmentGains;
            record.Segments[0].ResourceGainCounts = previousSegmentCounts;
            LoggerHelper.Error($"保存资源收获修正失败：{ex.Message}");
            ResourceGainEditError = "保存失败，请重试。";
        }
    }

    /// <summary>取消资源编辑并丢弃草稿。</summary>
    [RelayCommand]
    private void CancelResourceGainEdit()
    {
        IsEditingResourceGains = false;
        ResourceGainEditError = "";
        ResourceGainEditItems.Clear();
    }

    [RelayCommand(CanExecute = nameof(CanSaveSelectedRecords))]
    private void Save()
    {
        ShowNameDialog("保存工作记录", name =>
        {
            var displayName = name.Trim();
            var saved = SelectedLogRecords.Count == 1
                ? SavedWorkRecordService.Save(SelectedLogRecords[0], displayName)
                : SavedWorkRecordService.Merge(SelectedLogRecords, displayName);
            SavedRecords.Add(saved);
            PersistSavedRecords();
            NotifySavedStateChanged();
        });
    }

    [RelayCommand(CanExecute = nameof(CanMergeSavedRecords))]
    private void MergeSaved()
    {
        ShowNameDialog("合并保存记录", name =>
        {
            var displayName = name.Trim();
            var merged = SavedWorkRecordService.Merge(
                SelectedSavedRecords, displayName);
            foreach (var record in SelectedSavedRecords.ToList())
                SavedRecords.Remove(record);
            SavedRecords.Add(merged);
            PersistSavedRecords();
            NotifySavedStateChanged();
            SetSelectedSavedRecords([merged]);
        });
    }

    [RelayCommand(CanExecute = nameof(CanRenameSavedRecord))]
    private void RenameSaved()
    {
        var record = SelectedSavedRecords[0];
        ShowNameDialog("重命名工作记录", name =>
        {
            record.DisplayName = name.Trim();

            var index = SavedRecords.IndexOf(record);
            if (index >= 0)
                SavedRecords[index] = record;
            PersistSavedRecords();
            FilterArchives();
        }, record.DisplayName, "请输入新的记录名称");
    }

    [RelayCommand(CanExecute = nameof(CanDeleteSavedRecords))]
    private async Task DeleteSaved()
    {
        var original = SavedRecords;
        var result = await SukiMessageBox.ShowDialog(new SukiMessageBoxHost
        {
            Content = $"确定要删除选中的 {SelectedSavedRecords.Count} 条已保存记录吗？",
            ActionButtonsPreset = SukiMessageBoxButtons.YesNo,
            IconPreset = SukiMessageBoxIcons.Warning,
        }, new SukiMessageBoxOptions { Title = "删除保存记录" });
        if (result is not SukiMessageBoxResult.Yes || original != SavedRecords)
            return;

        foreach (var record in SelectedSavedRecords.ToList())
            SavedRecords.Remove(record);
        PersistSavedRecords();
        NotifySavedStateChanged();
        SetSelectedSavedRecords([]);
    }

    [RelayCommand(CanExecute = nameof(HasSavedRecords))]
    private async Task ClearSaved()
    {
        var original = SavedRecords;
        var result = await SukiMessageBox.ShowDialog(new SukiMessageBoxHost
        {
            Content = "确定要清空当前本丸的全部已保存记录吗？此操作不可撤销。",
            ActionButtonsPreset = SukiMessageBoxButtons.YesNo,
            IconPreset = SukiMessageBoxIcons.Warning,
        }, new SukiMessageBoxOptions { Title = "清空保存记录" });
        if (result is not SukiMessageBoxResult.Yes || original != SavedRecords)
            return;

        SavedRecords.Clear();
        PersistSavedRecords();
        NotifySavedStateChanged();
        SetSelectedSavedRecords([]);
    }

    private void PersistSavedRecords()
    {
        if (_scope != null)
            SavedWorkRecordStore.SaveScope(SavedRecordsPath, _scope, SavedRecords);
    }

    private void NotifySavedStateChanged()
    {
        OnPropertyChanged(nameof(HasSavedRecords));
        ClearSavedCommand.NotifyCanExecuteChanged();
        FilterArchives();
    }

    private void ShowNameDialog(
        string title,
        Action<string> onConfirmed,
        string initialName = "",
        string prompt = "请输入保存记录名称")
    {
        var original = SavedRecords;
        Instances.DialogManager.CreateDialog()
            .WithTitle(title)
            .WithViewModel(dialog => new WorkRecordNameDialogViewModel(
                dialog, name =>
                {
                    if (original == SavedRecords)
                        onConfirmed(name);
                }, initialName, prompt))
            .TryShow();
    }

    // ---------- 选中记录卡片展示字段 ----------

    /// <summary>是否有返回本丸记录（0 次不显示该行）</summary>
    public bool SelectedHasReturnHome => SelectedRecord?.ReturnHomeCount > 0;

    /// <summary>是否有出阵记录（0 次不显示该项）</summary>
    public bool SelectedHasSortie => SelectedRecord?.SortieCount > 0;

    /// <summary>是否有完成圈数记录（0 次不显示该项）</summary>
    public bool SelectedHasRound => SelectedRecord?.RoundCount > 0;

    /// <summary>是否有出阵刷花（0 次不显示该行）</summary>
    public bool SelectedHasFlowerBrush => SelectedRecord?.FlowerBrushCount > 0;

    /// <summary>耗时文本：1 小时 27 分 / 35 分钟</summary>
    public string SelectedDurationText => SelectedRecord?.DurationText ?? "";

    /// <summary>选中记录的配置来源文本；多选时（合并预览无单一来源）不显示。</summary>
    public string SelectedConfigSourceText
    {
        get
        {
            if (SelectedSavedRecords.Count > 0
                || SelectedLogRecords.Count > 1
                || SelectedSavedRecords.Count > 1)
                return "";
            return ResolveConfigDisplayName(SelectedRecord?.ConfigName ?? "");
        }
    }

    /// <summary>详情中的时间文本：单段保存记录显示具体开始和结束时间。</summary>
    public string SelectedTimeText
    {
        get
        {
            if (SelectedRecord is null)
                return "";
            if (SelectedLogRecords.Count > 1 || SelectedSavedRecords.Count > 1)
                return SelectedRecord.DurationText;
            if (SelectedSavedRecords.Count > 0)
            {
                if (SelectedSavedRecords[0].Segments.Count == 1)
                    return SelectedRecord.ListTimeText;

                var start = SelectedRecord.StartTime.ToString("yyyy-MM-dd");
                var end = SelectedRecord.EndTime.ToString("yyyy-MM-dd");
                return $"{start}—{end} · {SelectedRecord.DurationText}";
            }
            return SelectedRecord.ListTimeText;
        }
    }

    /// <summary>资源收获文本：木炭x240（3次） 玉钢x60（2次）</summary>
    public string SelectedResourcesText =>
        SelectedRecord is null
            ? ""
            : string.Join("  ", SelectedRecord.ResourceGains
                .OrderBy(kv => Array.IndexOf(ResourceOrder, kv.Key) is var i && i < 0 ? int.MaxValue : i)
                .Select(kv => FormatResourceItem(SelectedRecord, kv.Key, kv.Value)));

    /// <summary>资源获取次数汇总。</summary>
    public string SelectedResourceGainCountText =>
        $"资源收获（{SelectedRecord?.ResourceGainCounts.Values.Sum() ?? 0}次）";

    /// <summary>资源收获条目，供窄宽度下按完整条目自动换行显示</summary>
    public IReadOnlyList<string> SelectedResourceItems =>
        SelectedRecord is null
            ? []
            : SelectedRecord.ResourceGains
                .OrderBy(kv => Array.IndexOf(ResourceOrder, kv.Key) is var i && i < 0 ? int.MaxValue : i)
                .Select(kv => FormatResourceItem(SelectedRecord, kv.Key, kv.Value))
                .ToList();

    private static string FormatResourceItem(WorkRecord record, string name, int amount) =>
        record.ResourceGainCounts.TryGetValue(name, out var count)
            ? $"{name}x{amount}（{count}次）"
            : $"{name}x{amount}（次数未知）";

    /// <summary>是否有资源收获</summary>
    public bool SelectedHasResources => SelectedRecord?.ResourceGains.Count > 0;

    /// <summary>刀剑掉落分组文本（短胁打太大太枪薙剑序，每组一行）</summary>
    public string SelectedSwordDropsText
    {
        get
        {
            if (SelectedRecord is null)
                return "";
            var sb = new StringBuilder();
            foreach (var group in SelectedRecord.SwordDrops
                         .GroupBy(d => d.SwordType)
                         .OrderBy(g => Array.IndexOf(TypeOrder, g.Key) is var i && i < 0 ? int.MaxValue : i))
            {
                sb.AppendLine($"{group.Key}:{string.Join("，", group
                    .GroupBy(d => d.SwordName)
                    .Select(g => $"{g.Key}（x{g.Count()}）"))}");
            }
            return sb.ToString().TrimEnd();
        }
    }

    /// <summary>刀剑掉落分组展示数据</summary>
    public IReadOnlyList<SwordDropGroupDisplay> SelectedSwordDropGroups =>
        SelectedRecord is null ? [] : BuildSwordDropGroups(SelectedRecord.SwordDrops);

    private static IReadOnlyList<SwordDropGroupDisplay> BuildSwordDropGroups(IEnumerable<SwordDrop> drops) =>
        drops
            .GroupBy(d => d.SwordType)
            .OrderBy(g => Array.IndexOf(TypeOrder, g.Key) is var i && i < 0 ? int.MaxValue : i)
            .Select(g => new SwordDropGroupDisplay(
                g.Key,
                string.Join("，", g.GroupBy(d => d.SwordName)
                    .Select(nameGroup => $"{nameGroup.Key}（x{nameGroup.Count()}）"))))
            .ToList();

    /// <summary>是否有刀剑掉落</summary>
    public bool SelectedHasSwordDrops => SelectedRecord?.SwordDrops.Count > 0;

    /// <summary>刀剑掉落总数标题文本</summary>
    public string SelectedSwordDropTotalText => SelectedRecord is null
        ? "刀剑掉落"
        : $"刀剑掉落（×{SelectedRecord.SwordDrops.Count}）";

    /// <summary>是否有刷新跳过的剪影。</summary>
    public bool SelectedHasSkippedSilhouettes => SelectedRecord?.SkippedSilhouettes.Count > 0;

    public string SelectedSkippedSilhouetteTotalText => SelectedRecord is null
        ? "跳过剪影" : $"跳过剪影（×{SelectedRecord.SkippedSilhouettes.Count}）";

    /// <summary>跳过剪影按刀种分组并合并次数。</summary>
    public IReadOnlyList<SkippedSilhouetteGroupDisplay> SelectedSkippedSilhouetteGroups =>
        SelectedRecord?.SkippedSilhouettes
            .Select((name, index) => new
            {
                Name = name,
                Index = index,
                Type = SwordTypeByName.GetValueOrDefault(name, "未知刀种")
            })
            .GroupBy(item => item.Type)
            .OrderBy(group => Array.IndexOf(TypeOrder, group.Key) is var index && index >= 0 ? index : int.MaxValue)
            .ThenBy(group => group.Min(item => item.Index))
            .Select(group => new SkippedSilhouetteGroupDisplay(
                group.Key,
                string.Join("，", group
                    .GroupBy(item => item.Name)
                    .OrderBy(nameGroup => nameGroup.Min(item => item.Index))
                    .Select(nameGroup => $"{nameGroup.Key}（x{nameGroup.Count()}）"))))
            .ToArray() ?? [];

    /// <summary>是否有出阵收获</summary>
    public bool SelectedHasOutcomes => SelectedHasResources || SelectedHasSwordDrops || SelectedHasSkippedSilhouettes;

    /// <summary>后勤摘要文本：倒计时结束、检查队伍状况和刷花属于同一组。</summary>
    public string SelectedLogisticsSummaryText
    {
        get
        {
            if (SelectedRecord is null)
                return "";

            var inlineKeys = new[] { "倒计时结束", "检查队伍状况", "刷花" };
            var inlineItems = inlineKeys
                .Where(key => SelectedRecord.LogisticsCounts.ContainsKey(key))
                .Select(key => $"{key} ×{SelectedRecord.LogisticsCounts[key]}")
                .ToList();
            return string.Join("    ", inlineItems);
        }
    }

    /// <summary>派遣远征摘要文本，包含按地图编号排序的派遣次数。</summary>
    public string SelectedLogisticsDispatchCountText
    {
        get
        {
            if (SelectedRecord?.LogisticsCounts.TryGetValue("派遣远征", out var count) != true)
                return "";

            return FormatDispatch(count, SelectedRecord.LogisticsDispatches);
        }
    }

    private static (int Area, int Stage, string Text) GetDispatchMapSortKey(string map)
    {
        var parts = map.Split('-', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 2
            && int.TryParse(parts[0], out var area)
            && int.TryParse(parts[1], out var stage)
            ? (area, stage, map)
            : (int.MaxValue, int.MaxValue, map);
    }

    /// <summary>派遣远征明细文本，由界面按可用宽度自动换行。</summary>
    public IReadOnlyList<string> SelectedLogisticsDispatchTexts =>
        SelectedRecord?.LogisticsDispatches
            .Select(d => $"{d.Time:MM-dd HH:mm}  {d.Unit} → {d.Map}")
            .ToList() ?? [];

    /// <summary>派遣远征具体记录的展开按钮文本。</summary>
    public string SelectedLogisticsDispatchToggleText =>
        IsLogisticsDispatchExpanded ? "收起具体远征派遣记录" : "查看具体远征派遣记录";

    /// <summary>是否有后勤摘要</summary>
    public bool SelectedHasLogisticsSummary => !string.IsNullOrWhiteSpace(SelectedLogisticsSummaryText);

    /// <summary>是否有派遣远征记录</summary>
    public bool SelectedHasLogisticsDispatch =>
        !string.IsNullOrWhiteSpace(SelectedLogisticsDispatchCountText)
        || SelectedLogisticsDispatchTexts.Count > 0;

    /// <summary>是否有可展开的派遣远征具体记录。</summary>
    public bool SelectedHasLogisticsDispatchDetails => SelectedLogisticsDispatchTexts.Count > 0;

    /// <summary>修刀明细，位于派遣远征组与内番服组之间。</summary>
    public IReadOnlyList<string> SelectedLogisticsRepairTexts =>
        SelectedRecord?.LogisticsRepairs
            .Select(item => $"{item.Time:MM-dd HH:mm}  开始修复 {item.SwordName} {FormatRepairCost(item.Wood)}/{FormatRepairCost(item.Steel)}/{FormatRepairCost(item.Coolant)}/{FormatRepairCost(item.Whetstone)}")
            .ToList() ?? [];

    private static string FormatRepairCost(int cost) => cost < 0 ? "未识别" : cost.ToString();

    /// <summary>是否有修刀记录。</summary>
    public bool SelectedHasLogisticsRepairs => SelectedLogisticsRepairTexts.Count > 0;

    /// <summary>内番报告结算结果。</summary>
    public IReadOnlyList<string> SelectedLogisticsNaibanResultTexts =>
        SelectedRecord?.LogisticsNaibanResults
            .Select(item => $"{item.Time:MM-dd HH:mm}  内番结果：{item.Detail}")
            .ToList() ?? [];

    /// <summary>是否有内番报告结算结果。</summary>
    public bool SelectedHasLogisticsNaibanResults => SelectedLogisticsNaibanResultTexts.Count > 0;

    /// <summary>内番派遣与内番服结果合并显示，紧跟派遣远征组之后显示；未识别到立绘时同样留一条。</summary>
    public IReadOnlyList<string> SelectedLogisticsNaibanOutfitTexts =>
        SelectedRecord?.LogisticsNaibanOutfits
            .Select(item => string.IsNullOrWhiteSpace(item.SwordName)
                ? $"{item.Time:MM-dd HH:mm}  安排内番（未显示内番服立绘）"
                : $"{item.Time:MM-dd HH:mm}  安排内番（内番服 {item.SwordName}）")
            .ToList() ?? [];

    /// <summary>是否有内番服识别记录。</summary>
    public bool SelectedHasLogisticsNaibanOutfits => SelectedLogisticsNaibanOutfitTexts.Count > 0;

    /// <summary>是否有后勤记录</summary>
    public bool SelectedHasLogistics =>
        (SelectedRecord?.LogisticsCounts.Count ?? 0) > 0
        || SelectedHasLogisticsDispatch
        || SelectedHasLogisticsRepairs
        || SelectedHasLogisticsNaibanResults
        || SelectedHasLogisticsNaibanOutfits;

    /// <summary>特殊情况文本</summary>
    public string SelectedSpecialEventsText =>
        SelectedRecord is null
            ? ""
            : string.Join("\n", SelectedRecord.SpecialEvents.Select(e => $"{e.Time:MM-dd HH:mm} {e.Description}")
                .Concat(FailureLines(SelectedRecord)));

    /// <summary>是否有特殊情况</summary>
    public bool SelectedHasSpecialEvents => SelectedRecord?.SpecialEvents.Count > 0 || SelectedRecord != null && FailureLines(SelectedRecord).Any();
}

/// <summary>刀剑掉落按刀种分组后的展示数据</summary>
public sealed record SwordDropGroupDisplay(string SwordType, string DropsText);

/// <summary>跳过剪影按刀种分组后的展示数据</summary>
public sealed record SkippedSilhouetteGroupDisplay(string SwordType, string SilhouettesText);
