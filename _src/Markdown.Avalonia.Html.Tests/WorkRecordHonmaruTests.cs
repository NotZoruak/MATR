using System;
using System.IO;
using System.Linq;
using MFAAvalonia.Models;
using MFAAvalonia.Services;
using MFAAvalonia.ViewModels.Pages;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class WorkRecordHonmaruTests
{
    private static string Binding(string instance) => instance == "B" ? "second" : "default";

    [Fact]
    public void 同名任务改绑后保留运行归属并兼容旧日志()
    {
        var records = WorkRecordBuilder.Build(LogParser.ParseLines([
            "[2027-01-01 10:00:00.000][INF] [cfg=Default][inst=实例/B][honmaru=default][src=Monitor] 开始任务：常驻作战",
            "[2027-01-01 10:00:01.000][INF] [cfg=Default][inst=实例/B][honmaru=default] [常驻作战] 出阵",
            "[2027-01-01 10:00:02.000][INF] [cfg=Default][inst=实例/B][honmaru=second] 开始任务：常驻作战",
            "[2027-01-01 10:00:02.500][INF] [cfg=Default][inst=实例/B][honmaru=second] [常驻作战] 出阵",
            "[2027-01-01 10:00:03.000][INF] [cfg=Default][inst=实例/B][honmaru=second] 任务完成：常驻作战",
            "[2027-01-01 10:00:04.000][INF] [cfg=Default][inst=实例/B] 开始任务：合战场",
            "[2027-01-01 10:00:05.000][INF] [cfg=Default][inst=实例/B] [合战场] 出阵"
        ]));
        var first = new WorkRecordScope("default", Binding);
        var second = new WorkRecordScope("second", Binding);
        Assert.Equal(1, Assert.Single(records.Where(first.Includes)).SortieCount);
        Assert.Equal(2, records.Count(second.Includes));
        Assert.True(first.Includes(new WorkRecord()));
        Assert.True(first.Includes(new WorkRecord { ConfigName = "A" }));
        Assert.True(first.Includes(new WorkRecord { ConfigName = "C" }));
    }

    [Fact]
    public void 同日快照按片段隔离且不显示其他本丸独有的日期()
    {
        var first = SavedWorkRecordSegment.FromWorkRecord(new WorkRecord { ConfigName = "B", HonmaruId = "default" });
        var second = new SavedWorkRecordSegment { ConfigName = "B" };
        var mixed = new WorkReportSnapshot { Segments = [first, second] };
        var days = new WorkRecordScope("default", Binding).FilterSnapshots(
            [mixed, new WorkReportSnapshot { Segments = [second] }]);
        Assert.Equal("default", Assert.Single(Assert.Single(days).Segments).ToWorkRecord().HonmaruId);
        Assert.Equal(2, mixed.Segments.Count);
    }

    [Fact]
    public void 切换本丸同步替换列表归档和日月报()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        var archive = path + ".saved";
        var start = new DateTime(2026, 12, 1, 12, 0, 0);
        WorkRecord Run(string id, string name) => new()
        {
            HonmaruId = id, TaskName = name, Status = "成功",
            StartTime = start, EndTime = start.AddMinutes(1), RoundCount = 1
        };
        var a = Run("default", "常驻作战");
        var b = Run("second", "本丸后勤");
        try
        {
            SavedWorkRecordStore.Save(archive, [SavedWorkRecordService.Save(a, "甲"), SavedWorkRecordService.Save(b, "乙")]);
            var vm = new WorkRecordsViewModel();
            var day = WorkRecordsViewModel.GameDate(start);
            vm.LoadScope(new("default", Binding), [a, b], path, archive);
            vm.SelectPeriod(day, false);
            Assert.Same(a, Assert.Single(vm.VisibleRuns));
            Assert.Equal("甲", Assert.Single(vm.VisibleArchives).DisplayName);
            Assert.Equal(a.TaskName, Assert.Single(vm.Categories).Name);
            vm.SetSelectedLogRecords([a]);
            vm.LoadScope(new("second", Binding), [a, b], path, archive);
            Assert.Null(vm.SelectedRecord);
            Assert.Same(b, Assert.Single(vm.VisibleRuns));
            Assert.Equal("乙", Assert.Single(vm.VisibleArchives).DisplayName);
            vm.LoadScope(new("second", Binding), [], path, archive);
            vm.SelectPeriod(day, true);
            Assert.Equal(b.TaskName, Assert.Single(vm.Categories).Name);
        }
        finally
        {
            File.Delete(path);
            File.Delete(archive);
        }
    }

    [Fact]
    public void 跨本丸旧归档按片段拆分且清空只影响当前本丸()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        try
        {
            var mixed = SavedWorkRecordService.Merge([
                new WorkRecord { TaskName = "常驻作战", ConfigName = "A", RoundCount = 3 },
                new WorkRecord { TaskName = "常驻作战", ConfigName = "B", RoundCount = 5 }
            ], "练级");
            SavedWorkRecordStore.Save(path, [mixed]);
            var scope = new WorkRecordScope("default", Binding);
            Assert.Equal(3, Assert.Single(scope.Partition([mixed]), r => r.HonmaruId == scope.Id).RoundCount);
            SavedWorkRecordStore.SaveScope(path, scope, []);
            var remaining = Assert.Single(SavedWorkRecordStore.Load(path));
            Assert.Equal("练级", remaining.DisplayName);
            Assert.Equal("second", remaining.HonmaruId);
            Assert.Equal(5, remaining.RoundCount);
            Assert.Equal("B", Assert.Single(remaining.Segments).ConfigName);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
