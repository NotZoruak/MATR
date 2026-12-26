using System;
using System.Linq;
using MFAAvalonia.Helper;
using MFAAvalonia.Extensions.MaaFW;
using MFAAvalonia.Services;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class ActivityTaskResolverTests
{
    [Theory]
    [InlineData("Underground", "U_", "沉眠于地下的千两箱")]
    [InlineData("RegimentBattle", "RB_", "联队战")]
    [InlineData("Hanapai", "HP_", "秘宝之里")]
    [InlineData("HyakkiEnhance", "HE_", "对大规模作战强化计划")]
    [InlineData("Hyakki", "HK_", "对百鬼夜行迎击作战")]
    [InlineData("EdoCastle", "EC_", "江户城潜入调查")]
    [InlineData("TacticalTraining", "TT_", "战术强化训练")]
    public void 综合任务只读取所选活动且统一队长动作(string entry, string prefix, string activityName)
    {
        var own = new MaaInterface.MaaInterfaceSelectOption { Name = prefix + "目标PT" };
        var other = new MaaInterface.MaaInterfaceSelectOption { Name = "其他_目标PT" };
        var task = new MaaInterface.MaaInterfaceTask
        {
            Entry = "Activity",
            Option = [new() { Name = "选择活动", SelectedCases = [activityName], SubOptions = [other, own] }]
        };
        Assert.Equal(entry, ActivityTaskResolver.ResolveEntry(task));
        Assert.Contains(own, ActivityTaskResolver.GetActiveOptions(task));
        Assert.DoesNotContain(other, ActivityTaskResolver.GetActiveOptions(task));
        Assert.Equal("SP_DragCaptain", CaptainSettingsDecision.GetDragNodeName(entry));
        task.Entry = entry;
        Assert.Same(task.Option, ActivityTaskResolver.GetActiveOptions(task));
    }

    [Fact]
    public void 未知活动拒绝运行而空白新任务使用当前活动()
    {
        var task = new MaaInterface.MaaInterfaceTask { Entry = "Activity" };
        Assert.Null(ActivityTaskResolver.ResolveEntry(task));
        task.Option = [new() { Name = "选择活动", SelectedCases = ["未知"] }];
        Assert.Throws<InvalidOperationException>(() => ActivityTaskResolver.ResolveEntry(task));
        Assert.Throws<InvalidOperationException>(() => ActivityTaskResolver.GetActiveOptions(task));
    }

    [Theory]
    [InlineData("入口=[Activity] 实际活动=[RegimentBattle]")]
    [InlineData("入口=[RegimentBattle]")]
    public void 综合与历史记录均按实际活动归属(string definition)
    {
        var time = new DateTime(2026, 12, 2, 10, 0, 0);
        var records = WorkRecordBuilder.Build([
            new LogEntry(time, "INF", "名称=[综合测试] " + definition),
            new LogEntry(time.AddSeconds(1), "INF", "开始任务：综合测试"),
            new LogEntry(time.AddSeconds(2), "INF", "[Record] [联队战] 完成一圈"),
            new LogEntry(time.AddSeconds(3), "INF", "停止前状态：SUCCEEDED")]);
        var record = Assert.Single(records);
        Assert.Equal("RegimentBattle", record.Entry);
        Assert.Equal(1, record.RoundCount);
    }

    [Fact]
    public void 同名综合项完成后分别归属活动且单项多轮仍聚合()
    {
        var time = new DateTime(2026, 12, 2, 10, 0, 0);
        var records = WorkRecordBuilder.Build([
            new LogEntry(time, "INF", "名称=[活动综合] 入口=[Activity] 实际活动=[Underground]"),
            new LogEntry(time, "INF", "名称=[活动综合] 入口=[Activity] 实际活动=[Hanapai]"),
            new LogEntry(time.AddSeconds(1), "INF", "开始任务：活动综合"),
            new LogEntry(time.AddSeconds(2), "INF", "[Record] [大阪挖地] 完成一圈"),
            new LogEntry(time.AddSeconds(5), "INF", "开始任务：活动综合"),
            new LogEntry(time.AddSeconds(8), "INF", "[Record] [大阪挖地] 完成一圈"),
            new LogEntry(time.AddSeconds(9), "INF", "任务完成：活动综合"),
            new LogEntry(time.AddSeconds(10), "INF", "开始任务：活动综合"),
            new LogEntry(time.AddSeconds(12), "INF", "[Record] [秘宝之里] 完成一圈"),
            new LogEntry(time.AddSeconds(13), "INF", "任务完成：活动综合"),
            new LogEntry(time.AddSeconds(14), "INF", "停止前状态：SUCCEEDED")]);
        Assert.Equal(2, records.Count);
        Assert.Equal("Underground", records[0].Entry);
        Assert.Equal(2, records[0].RoundCount);
        Assert.Equal("Hanapai", records[1].Entry);
        Assert.Equal(1, records[1].RoundCount);
    }

    [Fact]
    public void 同名综合项失败后继续时应创建下一活动记录()
    {
        var time = new DateTime(2026, 12, 2, 10, 0, 0);
        var records = WorkRecordBuilder.Build([
            new LogEntry(time, "INF", "名称=[活动综合] 入口=[Activity] 实际活动=[Underground]"),
            new LogEntry(time, "INF", "名称=[活动综合] 入口=[Activity] 实际活动=[Hanapai]"),
            new LogEntry(time.AddSeconds(1), "INF", "开始任务：活动综合"),
            new LogEntry(time.AddSeconds(2), "INF", "[Record] [大阪挖地] 出阵"),
            new LogEntry(time.AddSeconds(3), "ERR", "任务失败：活动综合"),
            new LogEntry(time.AddSeconds(4), "INF", "开始任务：活动综合"),
            new LogEntry(time.AddSeconds(6), "INF", "[Record] [秘宝之里] 完成一圈"),
            new LogEntry(time.AddSeconds(7), "INF", "任务完成：活动综合")]);
        Assert.Equal(2, records.Count);
        Assert.Equal("Underground", records[0].Entry);
        Assert.Equal("失败", records[0].Status);
        Assert.Equal("Hanapai", records[1].Entry);
        Assert.Equal(1, records[1].RoundCount);
    }

    [Fact]
    public void 含空格的综合任务备注保持活动归属()
    {
        var time = new DateTime(2026, 12, 2, 10, 0, 0);
        var records = WorkRecordBuilder.Build([
            new LogEntry(time, "INF", "名称=[活动 日常] 入口=[Activity] 实际活动=[Hanapai]"),
            new LogEntry(time.AddSeconds(1), "INF", "开始任务：活动 日常"),
            new LogEntry(time.AddSeconds(2), "INF", "[Record] [秘宝之里] 完成一圈"),
            new LogEntry(time.AddSeconds(3), "INF", "任务完成：活动 日常")]);
        var record = Assert.Single(records);
        Assert.Equal("活动 日常", record.TaskName);
        Assert.Equal("Hanapai", record.Entry);
    }

    [Fact]
    public void 战术目标名单随活动选择生效且切走不读取()
    {
        var names = new MaaInterface.MaaInterfaceSelectOption { Name = TacticalTargetSwordSettings.ListOptionName };
        TacticalTargetSwordSettings.SaveNames(names, ["三日月宗近"]);
        var selector = new MaaInterface.MaaInterfaceSelectOption
        {
            Name = "选择活动", SelectedCases = ["战术强化训练"],
            SubOptions = [new() { Name = TacticalTargetSwordSettings.FilterOptionName, Index = 1, SubOptions = [names] }]
        };
        var task = new MaaInterface.MaaInterfaceTask { Entry = "Activity", Option = [selector] };
        var filter = Assert.Single(ActivityTaskResolver.GetActiveOptions(task), o => o.Name == TacticalTargetSwordSettings.FilterOptionName);
        Assert.Equal(["三日月宗近"], TacticalTargetSwordSettings.ReadNames(Assert.Single(filter.SubOptions!)));
        selector.SelectedCases = ["沉眠于地下的千两箱"];
        Assert.DoesNotContain(ActivityTaskResolver.GetActiveOptions(task), o => o.Name == TacticalTargetSwordSettings.FilterOptionName);
        Assert.Equal(["三日月宗近"], TacticalTargetSwordSettings.ReadNames(names));
    }

    [Fact]
    public void 关闭综合换队长时清空跳过位置()
    {
        var captain = new MaaInterface.MaaInterfaceSelectOption
        {
            Name = "A_换队长", SelectedCases = [""],
            SubOptions = [new() { Name = "A_跳过位置", SelectedCases = ["位置二"] }]
        };
        var task = new MaaInterface.MaaInterfaceTask { Entry = "Activity", Option = [captain] };
        Assert.Equal(["位置二"], CaptainSettingsHelper.GetSelectedSkipPositions(task));
        captain.SelectedCases = [];
        Assert.Empty(CaptainSettingsHelper.GetSelectedSkipPositions(task));
        Assert.Equal("SP_DragCaptain", CaptainSettingsDecision.GetDragNodeName("Sortie"));
        Assert.Equal("SP_DragCaptain", CaptainSettingsDecision.GetDragNodeName("Harvest"));
    }
}
