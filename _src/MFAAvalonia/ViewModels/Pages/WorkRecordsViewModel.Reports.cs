using CommunityToolkit.Mvvm.ComponentModel;
using MFAAvalonia.Models;
using MFAAvalonia.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace MFAAvalonia.ViewModels.Pages;

public sealed record WorkReportRow(string Name, string Runs, string Duration, string Rounds,
    string Wood, string Steel, string Coolant, string Stone, bool Active);

public sealed record WorkReportResourceRow(string Name, IReadOnlyList<string> Values, bool IsTotal);

public partial class WorkRecordsViewModel
{
    public string SaveLabel => SelectedLogRecords.Count > 1 ? "合并保存" : "保存记录";
    public bool ShowReport => SelectedRecord is null && !HasSelectionSummary;
    [ObservableProperty] private IReadOnlyList<SwordDropGroupDisplay> _reportSwordDropGroups = [];
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasReportSwordDrops))]
    private int _reportSwordDropCount;
    public bool HasReportSwordDrops => ReportSwordDropCount > 0;
    public DateOnly ReportDate { get; private set; } = GameDate(DateTime.UtcNow);
    public bool Monthly { get; private set; }
    public string Category { get; private set; } = "";
    public HashSet<DateOnly> ActiveDates { get; private set; } = [];
    private List<WorkRecord> _period = [];
    private List<WorkRecord> _currentPeriod = [];
    private List<WorkReportSnapshot> _reportSnapshots = [];
    private ILookup<DateOnly, WorkRecord> _byDay = Array.Empty<WorkRecord>().ToLookup(r => GameDate(r.StartTime));
    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private bool _showSaved;
    [ObservableProperty] private IReadOnlyList<WorkRecord> _visibleRuns = [];
    [ObservableProperty] private IReadOnlyList<SavedWorkRecord> _visibleArchives = [];
    [ObservableProperty] private IReadOnlyList<WorkReportRow> _categories = [];
    [ObservableProperty] private IReadOnlyList<string> _resourceColumns = [];
    [ObservableProperty] private IReadOnlyList<WorkReportResourceRow> _resourceRows = [];
    [ObservableProperty] private WorkReportRow _total = Summarize("合计", []);
    [ObservableProperty] private string _reportTitle = "";
    [ObservableProperty] private string _logistics = "";
    [ObservableProperty] private string _dispatch = "";
    [ObservableProperty] private string _activeDaysText = "";
    [ObservableProperty] private string _events = "";
    public string RunsLabel => "运行记录";
    public string ArchivesLabel => $"已保存 {SavedRecords.Count}";
    public bool HasResourceColumns => ResourceColumns.Count > 0;

    public static DateOnly GameDate(DateTime time) =>
        DateOnly.ParseExact(DailyTaskCompletionService.GetGameDay(time), "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static IEnumerable<string> FailureLines(WorkRecord record)
    {
        if (record.Status == "失败" || !string.IsNullOrWhiteSpace(record.FailureReason))
            yield return "任务失败：" + (string.IsNullOrWhiteSpace(record.FailureReason) ? "未记录原因" : record.FailureReason);
    }

    partial void OnSelectionSummaryChanged(string value) => OnPropertyChanged(nameof(ShowReport));
    partial void OnResourceColumnsChanged(IReadOnlyList<string> value) => OnPropertyChanged(nameof(HasResourceColumns));
    partial void OnSearchTextChanged(string value) => FilterLists();
    partial void OnShowSavedChanged(bool value) => ClearFilters();

    partial void OnRecordsChanged(ObservableCollection<WorkRecord> value)
    {
        _byDay = value.ToLookup(r => GameDate(r.StartTime));
        ActiveDates = _byDay.Select(g => g.Key)
            .Concat(_reportSnapshots.Select(snapshot => snapshot.GameDay))
            .ToHashSet();
        SelectPeriod(ReportDate, Monthly);
    }

    partial void OnSavedRecordsChanged(ObservableCollection<SavedWorkRecord> value) => FilterArchives();

    /// <summary>把今天之前已结束的运行片段自动写入日报快照。</summary>
    public void RefreshReportSnapshots(IEnumerable<WorkRecord> records, string path)
    {
        var today = GameDate(DateTime.UtcNow);
        var updates = records
            .Where(record => record.Status is not ("进行中" or "未开始"))
            .GroupBy(record => GameDate(record.StartTime))
            .Where(group => group.Key < today)
            .Select(group => new WorkReportSnapshot
            {
                GameDay = group.Key,
                SavedAt = DateTime.UtcNow,
                Segments = group.Select(SavedWorkRecordSegment.FromWorkRecord).ToList(),
            })
            .ToList();
        if (updates.Count > 0)
            WorkReportSnapshotStore.Upsert(path, updates);

        _reportSnapshots = WorkReportSnapshotStore.Load(path);
        ActiveDates = _byDay.Select(g => g.Key)
            .Concat(_reportSnapshots.Select(snapshot => snapshot.GameDay))
            .ToHashSet();
    }

    public void SelectPeriod(DateOnly date, bool monthly)
    {
        ReportDate = date;
        Monthly = monthly;
        ReportTitle = monthly ? $"{date:yyyy-MM}　月报" : $"{date:yyyy-MM-dd}　日报";
        ActiveDaysText = monthly
            ? $"活跃 {ActiveDates.Count(day => day.Year == date.Year && day.Month == date.Month)} 天"
            : "";
        var today = GameDate(DateTime.UtcNow);
        _currentPeriod = monthly
            ? _byDay.Where(g => g.Key.Year == date.Year && g.Key.Month == date.Month)
                .SelectMany(g => g).OrderByDescending(r => r.StartTime).ToList()
            : _byDay[date].ToList();
        var selectedSnapshots = _reportSnapshots.Where(snapshot => monthly
            ? snapshot.GameDay.Year == date.Year && snapshot.GameDay.Month == date.Month
            : snapshot.GameDay == date).ToList();
        var snapshotDays = selectedSnapshots.Select(snapshot => snapshot.GameDay).ToHashSet();
        var snapshotRecords = WorkReportSnapshotStore.ToRecords(selectedSnapshots);
        var currentReportRecords = monthly
            ? _byDay.Where(g => g.Key.Year == date.Year && g.Key.Month == date.Month
                    && (g.Key == today || !snapshotDays.Contains(g.Key)))
                .SelectMany(g => g)
            : date < today && snapshotDays.Contains(date) ? [] : _byDay[date];
        _period = snapshotRecords.Concat(currentReportRecords)
            .GroupBy(record => (record.TaskName, record.Entry, record.ConfigName, record.StartTime, record.EndTime))
            .Select(group => group.Last())
            .OrderByDescending(record => record.StartTime)
            .ToList();
        ClearFilters();
        OnPropertyChanged(nameof(RunsLabel));
        var ended = _period.Where(r => r.Status is not ("进行中" or "未开始")).ToList();
        Total = Summarize("合计", ended);
        var drops = ended.SelectMany(record => record.SwordDrops).ToList();
        ReportSwordDropGroups = BuildSwordDropGroups(drops);
        ReportSwordDropCount = drops.Count;
        Categories = ended.GroupBy(r => r.TaskName)
            .Select(g => Summarize(g.Key, g.ToList())).ToList();

        var resourceNames = ended.SelectMany(r => r.ResourceGains.Keys)
            .Distinct(StringComparer.Ordinal)
            .Where(name => ended.Sum(r => r.ResourceGains.GetValueOrDefault(name)) != 0)
            .OrderBy(name => Array.IndexOf(ResourceOrder, name) is var index && index >= 0 ? index : int.MaxValue)
            .ThenBy(name => name, StringComparer.Ordinal)
            .ToList();
        ResourceColumns = resourceNames;
        static string FormatResource(int amount) => amount == 0 ? "—" : amount.ToString();
        ResourceRows =
        [
            new WorkReportResourceRow("合计", resourceNames.Select(name => FormatResource(ended.Sum(r => r.ResourceGains.GetValueOrDefault(name)))).ToList(), true),
            .. ended.GroupBy(r => r.TaskName)
                .Select(group =>
                {
                    var amounts = resourceNames.Select(name => group.Sum(r => r.ResourceGains.GetValueOrDefault(name))).ToList();
                    return new { group.Key, Amounts = amounts };
                })
                .Where(item => item.Amounts.Any(amount => amount != 0))
                .Select(item => new WorkReportResourceRow(
                    item.Key,
                    item.Amounts.Select(FormatResource).ToList(),
                    false))
        ];
        var counts = ended.SelectMany(r => r.LogisticsCounts).GroupBy(k => k.Key)
            .ToDictionary(g => g.Key, g => g.Sum(k => k.Value));
        var dispatches = ended.SelectMany(r => r.LogisticsDispatches).ToList();
        Dispatch = FormatDispatch(counts.GetValueOrDefault("派遣远征", dispatches.Count), dispatches);
        var actions = string.Join("    ", counts
            .Where(k => k.Key is not ("派遣远征" or "倒计时结束" or "检查队伍状况" or "刷花"
                or "安排内番" or "内番结果" or "内番服" or "未显示内番服立绘"))
            .Select(k => $"{k.Key} ×{k.Value}"));
        var results = ended.SelectMany(r => r.LogisticsNaibanResults).ToList();
        Logistics = string.Join("\n", new[] { actions, FormatNaibanResults(results) }
            .Where(line => line.Length > 0));
        Events = string.Join("\n", ended.SelectMany(r =>
        {
            var lines = r.Status == "失败"
                ? FailureLines(r).Select(reason => $"{r.EndTime:MM-dd HH:mm}　{r.TaskName}　{reason}")
                : Enumerable.Empty<string>();
            return monthly ? lines.Concat(r.SpecialEvents.Select(e => $"{e.Time:MM-dd HH:mm}　{r.TaskName}　{e.Description}")) : lines;
        }));
    }

    private static string FormatNaibanResults(List<LogisticsNaibanResult> results)
    {
        if (results.Count == 0)
            return string.Empty;

        // 每个增长标记计一条，增长后达到上限也计入。
        string[] attributes = ["侦察", "生存", "打击", "防御", "机动", "冲力"];
        var growth = attributes
            .Select(attribute => (Name: attribute, Count: results.Sum(result =>
                Regex.Count(result.Detail, attribute + @"\+[1-9]\d*"))))
            .Where(item => item.Count > 0)
            .Select(item => $"{item.Name}+{item.Count}")
            .ToList();
        return growth.Count == 0 ? "内番结果：无增长" : "内番结果：" + string.Join(" ", growth);
    }

    private static string FormatDispatch(int count, IReadOnlyList<LogisticsDispatch> dispatchList)
    {
        if (count <= 0 && dispatchList.Count == 0)
            return "";

        var maps = dispatchList.GroupBy(d => d.Map)
            .OrderBy(g => GetDispatchMapSortKey(g.Key).Area)
            .ThenBy(g => GetDispatchMapSortKey(g.Key).Stage)
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => $"    {g.Key} ×{g.Count()}");
        return $"派遣远征 ×{count}" + string.Concat(maps);
    }

    private static WorkReportRow Summarize(string name, List<WorkRecord> runs)
    {
        var span = TimeSpan.FromTicks(runs.Sum(r => r.Duration.Ticks));
        var rounds = runs.Sum(r => r.RoundCount);
        string Amount(string key)
        {
            var amount = runs.Sum(r => r.ResourceGains.GetValueOrDefault(key));
            return amount == 0 ? "—" : amount.ToString();
        }
        var runCount = runs.DistinctBy(r => (r.ConfigName, r.TaskName, r.Entry, r.RunStartTime ?? r.StartTime)).Count();
        return new(name, runCount.ToString(), $"{(long)span.TotalHours:D2}:{span.Minutes:D2}:{span.Seconds:D2}",
            rounds == 0 && runs.All(r => r.SortieCount == 0) ? "—" : rounds.ToString(),
            Amount("木炭"), Amount("玉钢"), Amount("冷却材"), Amount("砥石"), false);
    }

    public void ToggleCategory(string name)
    {
        ShowSaved = false;
        Category = Category == name ? "" : name;
        Categories = Categories.Select(c => c with { Active = c.Name == Category }).ToList();
        SearchText = "";
        FilterLists();
    }

    private void ClearFilters()
    {
        Category = "";
        if (Categories.Any(c => c.Active))
            Categories = Categories.Select(c => c with { Active = false }).ToList();
        SearchText = "";
        SetSelectedLogRecords([]);
        FilterLists();
    }

    private void FilterLists()
    {
        var term = SearchText.Trim();
        bool Match(string text) => text.Contains(term, StringComparison.OrdinalIgnoreCase);
        VisibleRuns = _currentPeriod.Where(r => (Category.Length == 0 || Category == r.TaskName)
            && (Match(r.TaskName) || Match(r.DisplayConfigName) || Match(r.StartTime.ToString("yyyy-MM-dd")))).ToList();
        FilterArchives();
    }

    private void FilterArchives()
    {
        bool Match(string text) => text.Contains(SearchText.Trim(), StringComparison.OrdinalIgnoreCase);
        VisibleArchives = SavedRecords.Where(r => Match(r.DisplayName) || Match(r.TaskName)
            || Match(r.DisplayConfigName) || Match(r.DateRangeText)).ToList();
        OnPropertyChanged(nameof(ArchivesLabel));
    }
}
