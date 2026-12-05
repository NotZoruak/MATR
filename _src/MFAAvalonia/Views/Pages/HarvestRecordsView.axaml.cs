using System.Security.Cryptography;
using System.Text;
using System.Globalization;
using System.Collections.Generic;
using System;
using System.IO;
using System.Linq;
using MFAAvalonia.Helper;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Interactivity;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System.Collections.ObjectModel;
using Newtonsoft.Json.Linq;
using MFAAvalonia.Services;
using Newtonsoft.Json;
using SukiUI.Controls;
using SukiUI.MessageBox;

namespace MFAAvalonia.Views.Pages;

/// <summary>显示并保存日志明确记录的刀剑与资源收获。</summary>
public partial class HarvestRecordsView : UserControl
{
    private readonly string _directory;
    private readonly DutyRecordsView _dutyRecordsView;
    private readonly List<GameOverviewHarvestEntry> _records = [];
    private readonly ObservableCollection<Row> _visibleRows = [];
    private string _account = "";
    private string _appliedSearch = "";
    private bool _swords;
    private bool _duties;
    private bool? _columnsConfiguredForSwords;
    private Popup? _startDatePopup;
    private Popup? _endDatePopup;
    private Popup? _startTimePopup;
    private Popup? _endTimePopup;
    private static readonly JObject SwordCatalog = HeldSwordTableData.LoadCatalog();
    private static readonly string[] SwordTypes = ["未知", "短刀", "胁差", "打刀", "太刀", "大太刀", "枪", "薙刀", "剑"];

    public HarvestRecordsView() : this(Path.Combine(AppPaths.ConfigDirectory, "honmaru", "default", "harvest")) { }

    public HarvestRecordsView(string directory)
    {
        _directory = directory;
        InitializeComponent();
        StartDatePicker.TemplateApplied += (_, e) => _startDatePopup = e.NameScope.Find<Popup>("PART_Popup");
        EndDatePicker.TemplateApplied += (_, e) => _endDatePopup = e.NameScope.Find<Popup>("PART_Popup");
        StartTimePicker.TemplateApplied += (_, e) => _startTimePopup = e.NameScope.Find<Popup>("PART_Popup");
        EndTimePicker.TemplateApplied += (_, e) => _endTimePopup = e.NameScope.Find<Popup>("PART_Popup");
        StartDatePicker.CalendarClosed += (_, _) =>
        {
            if (StartDatePicker.SelectedDate.HasValue)
                Dispatcher.UIThread.Post(() => OpenTimePicker(StartTimePicker, StartDateTimeInput));
        };
        EndDatePicker.CalendarClosed += (_, _) =>
        {
            if (EndDatePicker.SelectedDate.HasValue)
                Dispatcher.UIThread.Post(() => OpenTimePicker(EndTimePicker, EndDateTimeInput));
        };
        _dutyRecordsView = new DutyRecordsView(directory);
        DutyContent.Content = _dutyRecordsView;
        HarvestKindPicker.SelectedIndex = 1;
        HarvestKindPicker.SelectionChanged += HarvestKindChanged;
        StartTimePicker.SelectedTimeChanged += (_, _) =>
        {
            UpdateDateTimeDisplays();
            ShowTable();
        };
        EndTimePicker.SelectedTimeChanged += (_, _) =>
        {
            UpdateDateTimeDisplays();
            ShowTable();
        };
        // 主题下拉框外层额外留有五像素内边距，移除后与同高输入框的边框对齐。
        HarvestKindPicker.TemplateApplied += (_, e) =>
        {
            if (e.NameScope.Find<Control>("border")?.GetVisualParent() is Border wrapper)
                wrapper.Padding = new Avalonia.Thickness(0);
            // 选中文字跨越箭头所在列，并移除主题的左偏移，按整个选择框居中。
            if (e.NameScope.Find<Control>("toggle")?.GetVisualParent() is Grid grid
                && grid.Children.OfType<ContentControl>().FirstOrDefault(control => control.Name != "toggle") is { } selection)
            {
                Grid.SetColumnSpan(selection, 2);
                selection.Margin = new Avalonia.Thickness(0);
                selection.HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center;
            }
        };
        RecordsGrid.ItemsSource = _visibleRows;
        UpdateDateTimeDisplays();
        ShowTable();
    }

    public void AddDutyRecords(string account, IEnumerable<GameOverviewDutyRecord> records) =>
        _dutyRecordsView.AddRecords(account, records);

    public void AddRecords(string account, IEnumerable<GameOverviewHarvestEntry> records)
    {
        if (string.IsNullOrWhiteSpace(account)) return;
        var accountChanged = _account != account;
        var changed = accountChanged;
        if (accountChanged)
        {
            _account = account;
            _records.Clear();
            try
            {
                var path = StorePath();
                if (File.Exists(path))
                    _records.AddRange((JsonConvert.DeserializeObject<List<GameOverviewHarvestEntry>>(File.ReadAllText(path)) ?? [])
                        .Where(record => !record.Id.Contains(":forge-history:", StringComparison.Ordinal))
                        .Select(NormalizeSwordReward));
            }
            catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException) { }
        }
        var known = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < _records.Count; index++)
            known.TryAdd(EventIdentity(_records[index]), index);
        foreach (var incoming in records)
        {
            var record = NormalizeSwordReward(incoming);
            var identity = EventIdentity(record);
            // 来源修正会改变记录标识，将同一响应的旧未知记录替换为已确认的任务奖励。
            if (record.Source == "任务奖励")
            {
                var unknown = record with { Id = record.Id.Replace(":任务奖励:", ":未知:", StringComparison.Ordinal), Source = "未知" };
                var unknownIdentity = EventIdentity(unknown);
                if (!known.ContainsKey(identity) && known.TryGetValue(unknownIdentity, out var unknownIndex)
                    && _records[unknownIndex].Source == "未知" && _records[unknownIndex].Time == record.Time)
                {
                    known.Remove(unknownIdentity);
                    known[identity] = unknownIndex;
                }
            }
            if (known.TryGetValue(identity, out var index))
            {
                if (_records[index] != record)
                {
                    _records[index] = record;
                    changed = true;
                }
                continue;
            }
            known[identity] = _records.Count;
            _records.Add(record);
            changed = true;
        }
        if (!changed) return;
        Directory.CreateDirectory(_directory);
        File.WriteAllText(StorePath(), JsonConvert.SerializeObject(_records));
        ShowTable(preservePosition: !accountChanged);
    }

    private static GameOverviewHarvestEntry NormalizeSwordReward(GameOverviewHarvestEntry record)
    {
        if (record.Kind != "resource") return record;
        var parts = record.Id.Split(':');
        if (parts.Length < 7 || parts[5] != "2" || string.IsNullOrWhiteSpace(parts[4])) return record;
        return record with { Kind = "sword", SwordId = parts[4] };
    }

    private string StorePath() => Path.Combine(_directory, "harvest-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(_account))).ToLowerInvariant() + ".json");

    private static string EventIdentity(GameOverviewHarvestEntry record)
    {
        if (record.Kind == "resource")
        {
            var parts = record.Id.Split(':');
            if (parts.Length >= 7)
                return string.Join(':', parts.Take(parts[5] == "1" && UsesStableResourceIdentity(parts[4]) ? 3 : 4)) + ":resource:" + parts[5] + ":" + parts[4];
            if (parts.Length >= 4)
                return string.Join(':', parts.Take(4)) + ":resource:" + (LegacyRewardItemId(record.Name) ?? record.Name);
        }
        return record.Id;
    }

    private static bool UsesStableResourceIdentity(string itemId) => itemId is "4206" or "6101" or "6103" or "6105" or "6107" or "6109" or "6111" or "6113";

    private static string? LegacyRewardItemId(string name)
    {
        var knownId = name switch
        {
            "委托符" => "1",
            "木炭" => "2",
            "玉钢" => "3",
            "冷却材" => "4",
            "砥石" => "5",
            _ => null
        };
        if (knownId != null) return knownId;
        var markerIndex = name.LastIndexOf("ID ", StringComparison.Ordinal);
        if (markerIndex < 0) return null;
        var endIndex = name.IndexOf('）', markerIndex);
        return name[(markerIndex + 3)..(endIndex < 0 ? name.Length : endIndex)];
    }

    private void HarvestKindChanged(object? sender, SelectionChangedEventArgs e)
    {
        _swords = HarvestKindPicker.SelectedIndex == 0;
        _duties = HarvestKindPicker.SelectedIndex == 2;
        ShowTable();
    }
    private void SearchChanged(object? sender, Avalonia.Controls.TextChangedEventArgs e)
    {
        _appliedSearch = SearchBox.Text ?? "";
        ShowTable();
    }
    private void DateFilterChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender == StartDatePicker)
        {
            if (StartDatePicker.SelectedDate == null)
            {
                StartTimePicker.Clear();
                if (_startTimePopup != null) _startTimePopup.IsOpen = false;
            }
        }
        else if (sender == EndDatePicker && EndDatePicker.SelectedDate == null)
        {
            EndTimePicker.Clear();
            if (_endTimePopup != null) _endTimePopup.IsOpen = false;
        }
        UpdateDateTimeDisplays();
        ShowTable();
    }

    private void StartDateFilterPressed(object? sender, PointerPressedEventArgs e)
    {
        OpenDatePicker(StartDatePicker, StartDateTimeInput, _startDatePopup);
        e.Handled = true;
    }

    private void StartDateFilterClicked(object? sender, RoutedEventArgs e) =>
        OpenDatePicker(StartDatePicker, StartDateTimeInput, _startDatePopup);

    private void EndDateFilterPressed(object? sender, PointerPressedEventArgs e)
    {
        OpenDatePicker(EndDatePicker, EndDateTimeInput, _endDatePopup);
        e.Handled = true;
    }

    private void EndDateFilterClicked(object? sender, RoutedEventArgs e) =>
        OpenDatePicker(EndDatePicker, EndDateTimeInput, _endDatePopup);

    private void ClearDateFilter(object? sender, RoutedEventArgs e)
    {
        StartDatePicker.SelectedDate = null;
        EndDatePicker.SelectedDate = null;
        StartTimePicker.Clear();
        EndTimePicker.Clear();
        if (_startTimePopup != null) _startTimePopup.IsOpen = false;
        if (_endTimePopup != null) _endTimePopup.IsOpen = false;
        UpdateDateTimeDisplays();
        ShowTable();
    }

    private void OpenDatePicker(CalendarDatePicker picker, Control display, Popup? popup)
    {
        picker.ApplyTemplate();
        popup ??= picker == StartDatePicker ? _startDatePopup : _endDatePopup;
        if (popup != null)
        {
            popup.PlacementTarget = display;
            popup.Placement = PlacementMode.Bottom;
        }
        picker.IsDropDownOpen = true;
    }

    private void OpenTimePicker(TimePicker picker, Control display)
    {
        picker.ApplyTemplate();
        var popup = picker == StartTimePicker ? _startTimePopup : _endTimePopup;
        if (popup != null)
        {
            popup.PlacementTarget = display;
            popup.Placement = PlacementMode.Right;
            popup.IsOpen = true;
        }
    }

    private void UpdateDateTimeDisplays()
    {
        StartDateTimeText.Text = FormatDateTimeDisplay(StartDatePicker, StartTimePicker);
        EndDateTimeText.Text = FormatDateTimeDisplay(EndDatePicker, EndTimePicker);
    }

    private static string FormatDateTimeDisplay(CalendarDatePicker datePicker, TimePicker timePicker)
    {
        if (datePicker.SelectedDate is not { } date) return "";
        return timePicker.SelectedTime is { } time
            ? $"{date:yyyy-MM-dd} {time.Hours:00}:{time.Minutes:00}"
            : date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    private static DateTime? FilterBoundary(CalendarDatePicker datePicker, TimePicker timePicker, bool endBoundary)
    {
        if (datePicker.SelectedDate is not { } selectedDate) return null;
        var date = selectedDate.Date;
        if (timePicker.SelectedTime is { } selectedTime)
        {
            var minute = new TimeSpan(selectedTime.Hours, selectedTime.Minutes, 0);
            var boundary = date + minute;
            return endBoundary ? boundary.AddMinutes(1).AddTicks(-1) : boundary;
        }
        return endBoundary ? date.AddDays(1).AddTicks(-1) : date;
    }

    private string FormatSelectedRange()
    {
        static string FormatBoundary(CalendarDatePicker datePicker, TimePicker timePicker)
        {
            if (datePicker.SelectedDate is not { } date) return "不限";
            return timePicker.SelectedTime is { } time
                ? $"{date:yyyy-MM-dd} {time.Hours:00}:{time.Minutes:00}"
                : date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        return $"时间：{FormatBoundary(StartDatePicker, StartTimePicker)} 至 {FormatBoundary(EndDatePicker, EndTimePicker)}";
    }

    private async void SummaryClicked(object? sender, RoutedEventArgs e)
    {
        var owner = TopLevel.GetTopLevel(this) as Window;
        if (owner == null) return;

        if (_duties)
        {
            var summary = _dutyRecordsView.CreateSummary();
            var dutyContent = new StackPanel { Width = 620, Spacing = 10 };
            var dutySubtitle = FormatSelectedRange();
            if (!string.IsNullOrWhiteSpace(_appliedSearch)) dutySubtitle += $"\n搜索：{_appliedSearch}";
            dutyContent.Children.Add(new TextBlock { Text = dutySubtitle, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
            dutyContent.Children.Add(new TextBlock
            {
                Text = $"共 {summary.RecordCount} 条刀剑结算记录，{summary.DateCount} 个日期，{summary.NoGrowthCount} 条未增长",
                FontWeight = Avalonia.Media.FontWeight.SemiBold
            });
            dutyContent.Children.Add(new Border { Height = 1, Background = Avalonia.Media.Brushes.LightGray });
            if (summary.RecordCount == 0 || summary.Gains.Count == 0)
            {
                dutyContent.Children.Add(new TextBlock
                {
                    Text = summary.RecordCount == 0 ? "当前筛选条件下没有记录。" : "当前筛选条件下没有属性增长记录。",
                    Margin = new Avalonia.Thickness(0, 8)
                });
            }
            else
            {
                var dutyColumns = new[]
                {
                    (Name: "饲马", Attributes: new[] { "机动", "防御" }),
                    (Name: "耕作", Attributes: new[] { "生存", "侦察" }),
                    (Name: "切磋", Attributes: new[] { "打击", "冲力" })
                };
                var dutyGrid = new Grid
                {
                    ColumnDefinitions = new ColumnDefinitions("*,*,*"),
                    RowDefinitions = new RowDefinitions("Auto,Auto,Auto"),
                    ColumnSpacing = 16,
                    RowSpacing = 10
                };
                for (var column = 0; column < dutyColumns.Length; column++)
                {
                    var duty = dutyColumns[column];
                    var header = new TextBlock
                    {
                        Text = duty.Name,
                        FontWeight = Avalonia.Media.FontWeight.SemiBold
                    };
                    Grid.SetColumn(header, column);
                    dutyGrid.Children.Add(header);

                    for (var row = 0; row < duty.Attributes.Length; row++)
                    {
                        var gainKey = $"{duty.Name} · {duty.Attributes[row]}";
                        var value = summary.Gains.TryGetValue(gainKey, out var gain) ? $"+{gain:N0}" : "—";
                        var detail = new TextBlock { Text = $"{duty.Attributes[row]}：{value}" };
                        Grid.SetColumn(detail, column);
                        Grid.SetRow(detail, row + 1);
                        dutyGrid.Children.Add(detail);
                    }
                }
                dutyContent.Children.Add(dutyGrid);
            }
            await SukiMessageBox.ShowDialog(owner, new SukiMessageBoxHost
            {
                Content = dutyContent,
                ActionButtonsPreset = SukiMessageBoxButtons.OK,
                IconPreset = null
            }, new SukiMessageBoxOptions { Title = "内番数据汇总", CanMinimize = false });
            return;
        }

        var rows = FilteredRows();
        var groups = rows.GroupBy(row => row.Name, StringComparer.Ordinal)
            .Select(group => new
            {
                Name = group.Key,
                Count = _swords ? group.Count() : group.Sum(row => row.Amount),
                RecordCount = group.Count(),
                Type = group.First().Type,
            })
            .OrderByDescending(group => group.Count)
            .ThenBy(group => group.Name, StringComparer.Ordinal)
            .ToArray();
        var total = _swords ? rows.Length : rows.Sum(row => row.Amount);
        var subtitle = FormatSelectedRange();
        if (!string.IsNullOrWhiteSpace(_appliedSearch)) subtitle += $"\n搜索：{_appliedSearch}";

        var detailRows = new StackPanel { Spacing = 12 };
        var sections = _swords
            ? groups.GroupBy(group => string.IsNullOrWhiteSpace(group.Type) ? "未知" : group.Type)
                .OrderBy(group => Array.IndexOf(SwordTypes, group.Key) is var i && i >= 0 ? i : int.MaxValue)
                .ToArray()
            : groups.GroupBy(_ => "").ToArray();
        foreach (var section in sections)
        {
            var sectionRow = new Grid { ColumnDefinitions = new ColumnDefinitions(_swords ? "64,*" : "*") };
            if (_swords)
                sectionRow.Children.Add(new TextBlock { Text = section.Key + "：", FontWeight = Avalonia.Media.FontWeight.Bold });
            var items = new WrapPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, ItemSpacing = 14, LineSpacing = 6 };
            foreach (var (group, index) in section.Select((group, index) => (group, index)))
                items.Children.Add(new TextBlock
                {
                    Text = _swords
                        ? $"{group.Name}（x{group.Count}）" + (index < section.Count() - 1 ? "，" : "")
                        : $"{group.Name} × {group.Count:N0}（{group.RecordCount}次）",
                });
            Grid.SetColumn(items, _swords ? 1 : 0);
            sectionRow.Children.Add(items);
            detailRows.Children.Add(sectionRow);
        }
        if (groups.Length == 0)
            detailRows.Children.Add(new TextBlock { Text = "当前筛选条件下没有记录。", Margin = new Avalonia.Thickness(0, 8) });

        var content = new StackPanel { Width = 620, Spacing = 10 };
        content.Children.Add(new TextBlock { Text = subtitle, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        content.Children.Add(new TextBlock
        {
            Text = _swords ? $"共 {total} 振，{groups.Length} 种刀剑" : $"共 {rows.Length} 条资源记录，{groups.Length} 种资源",
            FontWeight = Avalonia.Media.FontWeight.SemiBold
        });
        content.Children.Add(new Border
        {
            Height = 1,
            Background = Avalonia.Media.Brushes.LightGray
        });
        content.Children.Add(new ScrollViewer
        {
            Content = detailRows,
            MaxHeight = 360,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
        });
        await SukiMessageBox.ShowDialog(owner, new SukiMessageBoxHost
        {
            Content = content,
            ActionButtonsPreset = SukiMessageBoxButtons.OK,
            IconPreset = null
        }, new SukiMessageBoxOptions { Title = "收获数据汇总", CanMinimize = false });
    }

    private async void ClearClicked(object? sender, RoutedEventArgs e)
    {
        var owner = TopLevel.GetTopLevel(this) as Window;
        if (owner == null) return;
        var duties = _duties;
        var kind = _swords ? "sword" : "resource";
        var category = duties ? "内番" : _swords ? "刀剑" : "物品";
        var result = await SukiMessageBox.ShowDialog(owner, new SukiMessageBoxHost
        {
            Content = $"确定清除当前账号保存的全部{category}记录？此操作无法撤销。",
            ActionButtonsPreset = SukiMessageBoxButtons.YesNo,
            IconPreset = SukiMessageBoxIcons.Warning,
        }, new SukiMessageBoxOptions { Title = "清除收获记录" });
        if (result is not SukiMessageBoxResult.Yes) return;
        if (duties)
        {
            _dutyRecordsView.ClearRecords();
        }
        else
        {
            _records.RemoveAll(record => record.Kind == kind);
            var path = StorePath();
            if (_records.Count == 0)
            {
                if (File.Exists(path)) File.Delete(path);
            }
            else
            {
                Directory.CreateDirectory(_directory);
                File.WriteAllText(path, JsonConvert.SerializeObject(_records));
            }
        }
        ShowTable();
    }

    private void ShowTable(bool preservePosition = false)
    {
        RecordsGrid.IsVisible = !_duties;
        EmptyText.IsVisible = !_duties && _visibleRows.Count == 0;
        DutyContent.IsVisible = _duties;
        SearchBox.IsVisible = true;
        DateFilterGrid.IsVisible = true;
        AllTimeButton.IsVisible = true;
        SummaryButton.IsVisible = true;
        SearchBox.Watermark = _duties ? "搜索刀剑、内番、属性或日期" : "搜索名称、来源、地图或点位";
        _dutyRecordsView.SetFilters(_appliedSearch,
            FilterBoundary(StartDatePicker, StartTimePicker, endBoundary: false),
            FilterBoundary(EndDatePicker, EndTimePicker, endBoundary: true));
        if (_duties) return;
        if (_columnsConfiguredForSwords != _swords)
        {
            RecordsGrid.Columns.Clear();
            AddColumn("时间", nameof(Row.Time), 164);
            AddColumn(_swords ? "刀剑名" : "物品", nameof(Row.Name), _swords ? new DataGridLength(1, DataGridLengthUnitType.Star) : new DataGridLength(150));
            if (_swords) AddColumn("刀种", nameof(Row.Type), 84);
            else AddColumn("数量", nameof(Row.Amount), 80);
            AddColumn("来源", nameof(Row.SourceText), new DataGridLength(1, DataGridLengthUnitType.Star));
            RecordsGrid.Columns.Add(new DataGridTextColumn
            {
                Header = "",
                Width = new DataGridLength(16),
                IsReadOnly = true,
                CanUserResize = false,
                CanUserReorder = false,
                CanUserSort = false
            });
            _columnsConfiguredForSwords = _swords;
        }
        var rows = FilteredRows();
        UpdateVisibleRows(rows, preservePosition);
        EmptyText.Text = rows.Length == 0
            ? _swords ? "当前筛选条件下暂无刀剑获取记录。" : "当前筛选条件下暂无物品获取记录。"
            : "";
        EmptyText.IsVisible = rows.Length == 0;
    }

    private Row[] FilteredRows() => _records.Where(record => record.Kind == (_swords ? "sword" : "resource"))
        .Select(record => new Row(record.Id, record.Time, DisplayName(record), SwordType(record), record.Amount,
            FormatSource(record)))
        .Where(row => MatchesDateRange(row.Time) && MatchesSearch(row, _appliedSearch))
        .OrderByDescending(row => row.Time).ToArray();

    private static string FormatSource(GameOverviewHarvestEntry record)
    {
        var map = GameEventNames.FormatMap(record.Map);
        if (record.Source == "异去掉落" && map?.StartsWith("异去 ", StringComparison.Ordinal) == true)
            map = map[3..];
        return record.Source + (map == null ? "" : " · " + map) + (record.Point == null ? "" : " 点位 " + record.Point);
    }

    private bool MatchesDateRange(string value)
    {
        if (!DateTime.TryParseExact(value, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var timestamp)) return false;
        var start = FilterBoundary(StartDatePicker, StartTimePicker, endBoundary: false);
        var end = FilterBoundary(EndDatePicker, EndTimePicker, endBoundary: true);
        return (start == null || timestamp >= start.Value)
            && (end == null || timestamp <= end.Value);
    }

    private static bool MatchesSearch(Row row, string? search)
    {
        if (string.IsNullOrWhiteSpace(search)) return true;
        var searchable = string.Join(" ", row.Time, row.Name, row.Type, row.Amount, row.SourceText);
        foreach (var token in search.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var excluded = token[0] == '-';
            var term = token[0] is '+' or '-' ? token[1..] : token;
            if (term.Length == 0) continue;
            var searchText = term == "成功" ? searchable.Replace("大成功", "", StringComparison.Ordinal) : searchable;
            var contains = searchText.Contains(term, StringComparison.OrdinalIgnoreCase);
            if (excluded ? contains : !contains) return false;
        }
        return true;
    }

    private void UpdateVisibleRows(IReadOnlyList<Row> rows, bool preservePosition)
    {
        if (!preservePosition)
        {
            _visibleRows.Clear();
            foreach (var row in rows) _visibleRows.Add(row);
            return;
        }

        var targetIndex = 0;
        foreach (var row in rows)
        {
            if (targetIndex < _visibleRows.Count && _visibleRows[targetIndex].Id == row.Id)
            {
                if (_visibleRows[targetIndex] != row) _visibleRows[targetIndex] = row;
                targetIndex++;
                continue;
            }

            var existingIndex = -1;
            for (var index = targetIndex + 1; index < _visibleRows.Count; index++)
                if (_visibleRows[index].Id == row.Id)
                {
                    existingIndex = index;
                    break;
                }

            if (existingIndex >= 0)
            {
                _visibleRows.Move(existingIndex, targetIndex);
                if (_visibleRows[targetIndex] != row) _visibleRows[targetIndex] = row;
            }
            else
            {
                _visibleRows.Insert(targetIndex, row);
            }
            targetIndex++;
        }

        while (_visibleRows.Count > rows.Count) _visibleRows.RemoveAt(_visibleRows.Count - 1);
    }

    private void AddColumn(string header, string path, double width) =>
        AddColumn(header, path, new DataGridLength(width));

    private void AddColumn(string header, string path, DataGridLength width) => RecordsGrid.Columns.Add(new DataGridTextColumn
    {
        Header = header,
        Binding = new Binding(path),
        Width = width
    });

    private static string DisplayName(GameOverviewHarvestEntry entry)
    {
        if (entry.Kind != "sword" || entry.SwordId == null) return GameItemNames.DisplayName(entry.Name);
        var definition = SwordCatalog["swords"]?[entry.SwordId] as JObject;
        var name = definition?["name"]?.ToString() ?? entry.Name;
        return definition?["symbol"]?.ToString() == "2" ? name + "·极" : name;
    }

    private static string SwordType(GameOverviewHarvestEntry entry)
    {
        if (entry.SwordId == null || !int.TryParse(SwordCatalog["swords"]?[entry.SwordId]?["type"]?.ToString(), out var type)
            || type < 0 || type >= SwordTypes.Length) return "未知";
        return SwordTypes[type];
    }

    public sealed record Row(string Id, string Time, string Name, string Type, int Amount, string SourceText);
}
