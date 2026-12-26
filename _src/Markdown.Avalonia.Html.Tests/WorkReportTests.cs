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
        Assert.False(vm.CanExpandDispatch);
        Assert.Empty(vm.Events);
        vm.SelectPeriod(new DateOnly(2027, 1, 23), true);
        Assert.True(vm.CanExpandDispatch);
        Assert.Contains("队伍交替", vm.Events);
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
