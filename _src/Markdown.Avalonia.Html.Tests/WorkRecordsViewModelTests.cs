using MFAAvalonia.Models;
using MFAAvalonia.Services;
using MFAAvalonia.ViewModels.Pages;
using System;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class WorkRecordsViewModelTests
{
    [Fact]
    public void SavedWorkRecord_保存和合并时保留内番结果()
    {
        var record = new WorkRecord
        {
            TaskName = "后勤",
            Entry = "Expedition",
            StartTime = new DateTime(2026, 12, 10, 10, 0, 0),
            EndTime = new DateTime(2026, 12, 10, 10, 1, 0),
            HasStarted = true,
        };
        record.LogisticsNaibanResults.Add(new LogisticsNaibanResult(
            new DateTime(2026, 12, 10, 10, 0, 30),
            "饲马 加州清光 防御MAX"));

        var saved = SavedWorkRecord.FromWorkRecord(record, "内番测试");
        var merged = SavedWorkRecordService.Merge([saved], "内番测试合并");

        Assert.Equal("饲马 加州清光 防御MAX", Assert.Single(saved.LogisticsNaibanResults).Detail);
        Assert.Equal("饲马 加州清光 防御MAX", Assert.Single(saved.Segments[0].LogisticsNaibanResults).Detail);
        Assert.Equal("饲马 加州清光 防御MAX", Assert.Single(merged.LogisticsNaibanResults).Detail);
    }

    [Fact]
    public void SelectedLogisticsNaibanResultTexts_显示内番报告结果()
    {
        var record = new WorkRecord();
        record.LogisticsNaibanResults.Add(new LogisticsNaibanResult(
            new DateTime(2026, 12, 10, 10, 0, 0),
            "饲马 加州清光 防御MAX；不动行光 防御MAX"));
        var viewModel = new WorkRecordsViewModel { SelectedRecord = record };

        Assert.Equal(
            "12-10 10:00  内番结果：饲马 加州清光 防御MAX；不动行光 防御MAX",
            Assert.Single(viewModel.SelectedLogisticsNaibanResultTexts));
    }

    [Fact]
    public void SelectedLogisticsDispatchCountText_按地图编号汇总并排序()
    {
        var record = new WorkRecord();
        record.LogisticsCounts["派遣远征"] = 4;
        record.LogisticsDispatches.Add(new LogisticsDispatch(new DateTime(2026, 10, 1, 10, 0, 0), "部队1", "3-2"));
        record.LogisticsDispatches.Add(new LogisticsDispatch(new DateTime(2026, 10, 1, 10, 1, 0), "部队2", "2-4"));
        record.LogisticsDispatches.Add(new LogisticsDispatch(new DateTime(2026, 10, 1, 10, 2, 0), "部队3", "2-1"));
        record.LogisticsDispatches.Add(new LogisticsDispatch(new DateTime(2026, 10, 1, 10, 3, 0), "部队4", "2-1"));
        var viewModel = new WorkRecordsViewModel { SelectedRecord = record };

        Assert.Equal("派遣远征 ×4    2-1 ×2    2-4 ×1    3-2 ×1", viewModel.SelectedLogisticsDispatchCountText);
    }

    [Fact]
    public void SelectedRecordChanged_派遣明细恢复收起()
    {
        var viewModel = new WorkRecordsViewModel { SelectedRecord = new WorkRecord() };
        viewModel.ToggleLogisticsDispatchCommand.Execute(null);

        Assert.True(viewModel.IsLogisticsDispatchExpanded);

        viewModel.SelectedRecord = new WorkRecord();

        Assert.False(viewModel.IsLogisticsDispatchExpanded);
    }
}
