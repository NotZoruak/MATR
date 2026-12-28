using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia.Controls.Primitives;
using Avalonia.Styling;
using Avalonia.Threading;
using MFAAvalonia.Views.Pages;
using System.Threading;
using System.Threading.Tasks;
using System;
using System.IO;
using System.Linq;
using MFAAvalonia.Models;
using MFAAvalonia.Services;
using MFAAvalonia.ViewModels.Pages;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class WorkReportTests
{
    [Fact]
    public void 日报月报按内番增长条数汇总并隐藏服装()
    {
        var first = Run(Cut);
        first.LogisticsCounts["内番结果"] = 1;
        first.LogisticsCounts["安排内番"] = 1;
        first.LogisticsCounts["内番服"] = 1;
        first.LogisticsCounts["未显示内番服立绘"] = 1;
        first.LogisticsNaibanResults.Add(new(Cut, "种田：甲 生存+2，侦察MAX；乙 生存+1（MAX），侦察+1"));
        var second = Run(Cut.AddDays(1));
        second.LogisticsNaibanResults.Add(new(second.StartTime, "切磋：甲 打击+1，冲力未识别"));
        var third = Run(Cut.AddDays(2));
        third.LogisticsNaibanResults.Add(new(third.StartTime, "种田：甲 无增长；乙 生存MAX"));
        var fourth = Run(Cut.AddDays(3));
        fourth.LogisticsCounts["安排内番"] = 1;
        fourth.LogisticsCounts["内番服"] = 1;
        var vm = new WorkRecordsViewModel { Records = [first, second, third, fourth] };
        var day = new DateOnly(2027, 1, 1);
        vm.SelectPeriod(day, false);
        Assert.Equal("内番结果：侦察+1 生存+2", vm.Logistics);
        vm.SelectPeriod(day.AddDays(2), false);
        Assert.Equal("内番结果：无增长", vm.Logistics);
        vm.SelectPeriod(day.AddDays(3), false);
        Assert.Empty(vm.Logistics);
        vm.SelectPeriod(day, true);
        Assert.Equal("内番结果：侦察+1 生存+2 打击+1", vm.Logistics);
    }

    [Fact]
    public async Task 掉落区只在有掉落的报表中显示()
    {
        await ExtensionUiTests.Session.Dispatch(() =>
        {
            var record = Run(Cut);
            record.SwordDrops.Add(new("短刀", "今剑"));
            var vm = new WorkRecordsViewModel { Records = [record] };
            var day = new DateOnly(2027, 1, 1);
            vm.SelectPeriod(day, false);
            var view = new WorkRecordsView(vm);
            var window = new Window { Width = 804, Height = 540, Content = view };
            try
            {
                window.Show();
                bool IsDropTitleVisible()
                {
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    var title = view.FindControl<TextBlock>("ReportSwordDropTitle")!;
                    Assert.Contains("ReportSectionTitle", title.Classes);
                    var panel = Assert.IsType<StackPanel>(title.Parent);
                    var divider = Assert.IsType<Border>(panel.Children[1]);
                    Assert.Contains("ReportSectionDivider", divider.Classes);
                    Assert.Equal(title.IsEffectivelyVisible, divider.IsEffectivelyVisible);
                    if (title.IsEffectivelyVisible)
                        Assert.Equal("刀剑掉落（×1）", title.Text);
                    return title.IsEffectivelyVisible;
                }
                Assert.True(IsDropTitleVisible());
                vm.SelectedRecord = record;
                Assert.False(IsDropTitleVisible());
                vm.SelectPeriod(day.AddDays(1), false);
                Assert.False(IsDropTitleVisible());
                vm.SelectPeriod(day, true);
                Assert.True(IsDropTitleVisible());
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public void 日报月报按刀种刀名汇总已结束记录并在切换时清空()
    {
        var first = Run(Cut);
        first.SwordDrops.AddRange([new("打刀", "加州清光"), new("短刀", "今剑")]);
        var next = Run(Cut.AddDays(1));
        next.SwordDrops.Add(new("短刀", "今剑"));
        var running = Run(Cut.AddHours(3), "进行中");
        running.SwordDrops.Add(new("短刀", "乱藤四郎"));
        var snapshot = new WorkReportSnapshot { GameDay = new DateOnly(2027, 1, 1) };
        snapshot.Segments.Add(SavedWorkRecordSegment.FromWorkRecord(first));
        var vm = new WorkRecordsViewModel
        {
            Records = [.. WorkReportSnapshotStore.ToRecords([snapshot]), first, next, running]
        };
        vm.SelectPeriod(snapshot.GameDay, false);
        Assert.Equal(2, vm.ReportSwordDropCount);
        Assert.Equal("今剑（x1）", vm.ReportSwordDropGroups[0].DropsText);
        vm.SelectPeriod(snapshot.GameDay, true);
        Assert.Equal(3, vm.ReportSwordDropCount);
        Assert.Equal("短刀", vm.ReportSwordDropGroups[0].SwordType);
        Assert.Equal("今剑（x2）", vm.ReportSwordDropGroups[0].DropsText);
        Assert.Equal("加州清光（x1）", vm.ReportSwordDropGroups[1].DropsText);
        vm.SelectPeriod(snapshot.GameDay.AddMonths(1), true);
        Assert.Empty(vm.ReportSwordDropGroups);
        Assert.Equal(0, vm.ReportSwordDropCount);
    }

    [Fact]
    public async Task 默认窗口下日历与运行列表可用且右键命令关联当前选择()
    {
        await ExtensionUiTests.Session.Dispatch(() =>
        {
            var vm = new WorkRecordsViewModel { Records = [Run(Cut), Run(Cut.AddHours(2))] };
            vm.SelectPeriod(new DateOnly(2027, 1, 1), false);
            var view = new WorkRecordsView(vm);
            var window = new Window { Width = 804, Height = 540, Content = view };
            try
            {
                window.Show();
                foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
                {
                    window.RequestedThemeVariant = theme;
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    var calendar = view.FindControl<UniformGrid>("CalendarCells")!;
                    Assert.Equal(42, calendar.Children.Count);
                    Assert.True(calendar.Children[0].Bounds.Height >= 24);
                    var list = view.FindControl<ListBox>("LogRecordsList")!;
                    Assert.True(list.Bounds.Height >= 110, list.Bounds.ToString());
                    Assert.Equal(2, list.ItemCount);
                    var category = view.GetVisualDescendants().OfType<TextBlock>()
                        .Single(t => t.Text == "04:00:00" && t.FontSize == 13);
                    Assert.True(category.Bounds.X > 180, category.Bounds.ToString());
                    list.SelectedIndex = 0;
                    Dispatcher.UIThread.RunJobs();
                    Assert.False(vm.ShowReport);
                    Assert.Same(vm.SaveCommand, ((MenuItem)list.ContextMenu!.Items[0]!).Command);
                    list.SelectedItems!.Add(vm.VisibleRuns[1]);
                    Assert.True(vm.CanSaveSelectedRecords);
                    Assert.Equal(2, vm.SelectedLogRecords.Count);
                    list.UnselectAll();
                    Assert.True(vm.ShowReport);
                }
                vm.SelectPeriod(new DateOnly(2027, 1, 1), true);
                Assert.Equal(12, view.FindControl<UniformGrid>("CalendarCells")!.Children.Count);
            }
            finally { window.Close(); }
        }, CancellationToken.None);
    }

    [Fact]
    public void 月报按日历活跃日期去重且切换日报时清空()
    {
        var vm = new WorkRecordsViewModel { Records = [Run(Cut), Run(Cut.AddHours(23)), Run(Cut.AddDays(1), "进行中")] };
        vm.SelectPeriod(new DateOnly(2027, 1, 1), true);
        Assert.Equal("活跃 2 天", vm.ActiveDaysText);
        vm.SelectPeriod(new DateOnly(2027, 2, 1), true);
        Assert.Equal("活跃 0 天", vm.ActiveDaysText);
        Assert.False(vm.HasResourceColumns);
        vm.SelectPeriod(new DateOnly(2027, 2, 1), false);
        Assert.Empty(vm.ActiveDaysText);
        Assert.False(vm.HasResourceColumns);
    }

    [Fact]
    public void 凌晨重复九十九圈只计一次运行()
    {
        var start = Cut.AddHours(-4);
        var logs = new System.Collections.Generic.List<LogEntry> { new(start, "INF", "开始任务：捞委托符") };
        for (var i = 1; i <= 99; i++)
        {
            logs.Add(new(start.AddMinutes(i).AddSeconds(-20), "INF", "开始任务：捞委托符"));
            logs.Add(new(start.AddMinutes(i), "INF", "[常驻作战] 完成一圈"));
        }
        logs.Add(new(start.AddMinutes(100), "INF", "任务完成：捞委托符"));
        var records = WorkRecordBuilder.Build(logs);
        Assert.Equal(99, Assert.Single(records).RoundCount);
        var vm = new WorkRecordsViewModel { Records = [.. records] };
        foreach (var monthly in new[] { false, true })
        {
            vm.SelectPeriod(new DateOnly(2026, 12, 31), monthly);
            Assert.Equal("1", vm.Total.Runs);
            Assert.Equal("1", Assert.Single(vm.Categories).Runs);
            Assert.Equal("99", vm.Total.Rounds);
        }
    }

    [Fact]
    public void 旧快照凌晨连续片段合计一次且重新解析后不重复累计()
    {
        var start = Cut.AddHours(-4);
        var snapshot = new WorkReportSnapshot { GameDay = new DateOnly(2026, 12, 31) };
        for (int i = 0; i < 83; i++)
            snapshot.Segments.Add(new SavedWorkRecordSegment
            {
                TaskName = "捞委托符", StartTime = start.AddMinutes(i), EndTime = start.AddMinutes(i + 1), RoundCount = 1
            });
        for (int pass = 0; pass < 2; pass++)
        {
            var vm = new WorkRecordsViewModel { Records = [.. WorkReportSnapshotStore.ToRecords([snapshot])] };
            vm.SelectPeriod(snapshot.GameDay, false);
            Assert.Equal("1", vm.Total.Runs);
            Assert.Equal("83", vm.Total.Rounds);
            snapshot.Segments.Add(new SavedWorkRecordSegment
            {
                TaskName = "捞委托符", StartTime = start, RunStartTime = start, EndTime = start.AddMinutes(83), RoundCount = 83
            });
        }
    }

    [Fact]
    public void 旧快照整段和凌晨分段都缺少启动时间时只汇总整段()
    {
        var start = Cut.AddMinutes(-340);
        var split = Cut.AddMinutes(-298);
        var end = Cut.AddMinutes(2);
        static SavedWorkRecordSegment Segment(DateTime from, DateTime to, int rounds) => new()
        {
            TaskName = "捞委托符", StartTime = from, EndTime = to, Duration = to - from,
            RoundCount = rounds, ResourceGains = { ["木炭"] = rounds * 10 },
        };
        var whole = Segment(start, end, 120);
        whole.SwordDrops.Add(new("短刀", "今剑"));
        var first = Segment(start, split, 13);
        first.SwordDrops.Add(new("短刀", "今剑"));
        var snapshot = new WorkReportSnapshot
        {
            GameDay = new DateOnly(2026, 12, 31),
            Segments = [first, Segment(split, end, 107), whole],
        };

        var vm = new WorkRecordsViewModel { Records = [.. WorkReportSnapshotStore.ToRecords([snapshot])] };
        foreach (var monthly in new[] { false, true })
        {
            vm.SelectPeriod(snapshot.GameDay, monthly);
            Assert.Equal("05:42:00", vm.Total.Duration);
            Assert.Equal("1", vm.Total.Runs);
            Assert.Equal("120", vm.Total.Rounds);
            Assert.Equal("1200", Assert.Single(vm.Categories).Wood);
            Assert.Equal(1, vm.ReportSwordDropCount);
        }
    }

    [Fact]
    public void 同月跨日分段只计一次且另一次启动独立计数()
    {
        var boundary = Cut.AddDays(1);
        var records = WorkRecordBuilder.Build([
            new LogEntry(boundary.AddMinutes(-1), "INF", "开始任务：常驻作战"),
            new LogEntry(boundary, "INF", "[常驻作战] 完成一圈"),
            new LogEntry(boundary.AddMinutes(1), "INF", "[常驻作战] 完成一圈"),
            new LogEntry(boundary.AddMinutes(2), "INF", "任务完成：常驻作战"),
            new LogEntry(boundary.AddMinutes(3), "INF", "开始任务：常驻作战"),
            new LogEntry(boundary.AddMinutes(4), "INF", "[常驻作战] 完成一圈"),
            new LogEntry(boundary.AddMinutes(5), "INF", "任务完成：常驻作战")
        ]);
        Assert.Equal(3, records.Count);
        var vm = new WorkRecordsViewModel { Records = [.. records] };
        vm.SelectPeriod(new DateOnly(2027, 1, 1), true);
        Assert.Equal("2", vm.Total.Runs);
        Assert.Equal("3", vm.Total.Rounds);
    }

    private static readonly DateTime Cut = new(2026, 12, 31, 21, 0, 0, DateTimeKind.Utc);

    private static WorkRecord Run(DateTime start, string status = "成功") => new()
    {
        StartTime = start, EndTime = start.AddHours(2), TaskName = "常驻作战",
        Status = status, RoundCount = 3, ResourceGains = { ["木炭"] = 70 },
        LogisticsCounts = { ["派遣远征"] = 1 },
        LogisticsDispatches = { new(start, "部队2", "4-4") },
        SpecialEvents = { new(start, "队伍交替") }
    };

    [Fact]
    public void 跨年日切只计开始日且排除进行中和存档()
    {
        var old = Run(Cut.AddSeconds(-1));
        var vm = new WorkRecordsViewModel
        {
            Records = [old, Run(Cut), Run(Cut.AddHours(2), "手动停止"), Run(Cut.AddHours(5), "进行中")],
            SavedRecords = [SavedWorkRecord.FromWorkRecord(old, "合并")]
        };
        vm.SelectPeriod(new DateOnly(2026, 12, 31), false);
        Assert.Same(old, Assert.Single(vm.VisibleRuns));
        Assert.Equal("70", vm.Total.Wood);
        vm.SelectPeriod(new DateOnly(2027, 1, 1), false);
        Assert.Equal(3, vm.VisibleRuns.Count);
        Assert.Equal("04:00:00", vm.Total.Duration);
        Assert.Equal("6", Assert.Single(vm.Categories).Rounds);
        Assert.Equal("140", vm.Total.Wood);
        Assert.Equal("派遣远征 ×2    4-4 ×2", vm.Dispatch);
        Assert.Empty(vm.ActiveDaysText);
        Assert.Empty(vm.Events);
        vm.SelectPeriod(new DateOnly(2027, 1, 23), true);
        Assert.Equal("派遣远征 ×2    4-4 ×2", vm.Dispatch);
        Assert.Equal("活跃 1 天", vm.ActiveDaysText);
        Assert.Empty(vm.Events);
        Assert.Equal("2", vm.Total.Runs);
    }

    [Fact]
    public void 连续同名任务失败独立保存且空业务记录不丢失()
    {
        var records = WorkRecordBuilder.Build([
            new LogEntry(Cut, "INF", "开始任务：远征", "默认", "A"),
            new LogEntry(Cut.AddSeconds(1), "INF", """[inst=默认/A][src=Monitor] [WorkFailure] ["远征","等待超时"]""", "默认", "A"),
            new LogEntry(Cut.AddSeconds(2), "INF", "任务失败：远征", "默认", "A"),
            new LogEntry(Cut.AddSeconds(3), "INF", "开始任务：远征", "默认", "A"),
            new LogEntry(Cut.AddSeconds(4), "INF", "任务失败：远征", "默认", "A")
        ]);
        Assert.Equal(2, records.Count);
        Assert.Equal("等待超时", records[0].FailureReason);
        Assert.Empty(records[1].FailureReason);
        var vm = new WorkRecordsViewModel { Records = new(records) };
        vm.SelectPeriod(new DateOnly(2027, 1, 1), false);
        Assert.Contains("任务失败：等待超时", vm.Events);
        Assert.Contains("未记录原因", vm.Events);
        vm.SelectPeriod(new DateOnly(2027, 1, 1), true);
        Assert.Empty(vm.Events);
        var path = Path.GetTempFileName();
        try
        {
            SavedWorkRecordStore.Save(path, [SavedWorkRecordService.Save(records[0], "单次"),
                SavedWorkRecordService.Merge(records, "合并")]);
            var saved = SavedWorkRecordStore.Load(path);
            Assert.Equal("等待超时", saved[0].ToWorkRecord().FailureReason);
            Assert.Equal("等待超时", saved[1].Segments[0].ToWorkRecord().FailureReason);
            Assert.Empty(saved[1].Segments[1].FailureReason);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void 检索与分类仅影响列表()
    {
        var other = Run(Cut);
        other.TaskName = "远征";
        other.DisplayConfigName = "二号";
        var vm = new WorkRecordsViewModel { Records = [Run(Cut), other] };
        vm.SelectPeriod(new DateOnly(2027, 1, 1), false);
        vm.ToggleCategory("远征");
        Assert.Same(other, Assert.Single(vm.VisibleRuns));
        vm.ToggleCategory("远征");
        Assert.Equal(2, vm.VisibleRuns.Count);
        vm.SearchText = "二号";
        Assert.Same(other, Assert.Single(vm.VisibleRuns));
        Assert.Equal("2", vm.Total.Runs);
        vm.SetSelectedLogRecords([other]);
        Assert.False(vm.ShowReport);
        vm.SetSelectedLogRecords([]);
        Assert.True(vm.ShowReport);
    }
}
