using System;
using System.IO;
using System.Linq;
using MFAAvalonia.Extensions.MaaFW;
using MFAAvalonia.Services;
using Newtonsoft.Json;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class CurrentActivityTests
{
    internal static MaaInterface LoadDefinition()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "assets", "interface.json")))
            directory = directory.Parent;
        return JsonConvert.DeserializeObject<MaaInterface>(File.ReadAllText(
            Path.Combine(directory!.FullName, "assets", "interface.json")),
            new JsonSerializerSettings { Converters = { new MFAAvalonia.Helper.Converters.MaaInterfaceSelectOptionConverter(true) } })!;
    }

    [Theory]
    [InlineData("Underground", "U_层数选择")]
    [InlineData("RegimentBattle", "RB_选择难度")]
    [InlineData("Hanapai", "HP_选择难度")]
    [InlineData("HyakkiEnhance", "HE_选择难度")]
    [InlineData("Hyakki", "HK_防卫线难度")]
    [InlineData("EdoCastle", "EC_手动行动策略")]
    [InlineData("TacticalTraining", "TT_选择难度")]
    public void 自动识别按所选活动读取已保存设置且不改原配置(string entry, string difficultyName)
    {
        var definition = LoadDefinition();
        var source = definition.Task!.Single(task => task.Entry == "Activity").Clone();
        var selector = source.Option!.Single(option => option.Name == "选择活动");
        selector.Index = 0;
        source.Option!.Single(option => option.Name == ActivityTaskResolver.AutomaticOption).Index = 0;
        selector.SubOptions = [new() { Name = difficultyName, Index = 1 }, new() { Name = "无关_选择难度", Index = 9 }];
        var original = JsonConvert.SerializeObject(source);
        Assert.True(ActivityTaskResolver.IsAutomatic(source, definition));
        var runtime = ActivityTaskResolver.CreateResolvedTask(source, entry, definition);
        Assert.False(ActivityTaskResolver.IsAutomatic(runtime, definition));
        Assert.Equal(entry, ActivityTaskResolver.ResolveEntry(runtime));
        var active = ActivityTaskResolver.GetActiveOptions(runtime);
        Assert.Equal(1, active.Single(option => option.Name == difficultyName).Index);
        Assert.DoesNotContain(active, option => option.Name == "无关_选择难度");
        Assert.Equal(original, JsonConvert.SerializeObject(source));
        runtime.Option!.Single(option => option.Name == "选择活动").SubOptions![0].Index = 0;
        Assert.Equal(1, selector.SubOptions[0].Index);
    }

    [Fact]
    public void 秘宝之里固定行军且战术强化可以独立保存行军设置()
    {
        var definition = LoadDefinition();
        var task = definition.Task!.Single(t => t.Entry == "Activity").Clone();
        foreach (var option in task.Option!) TaskLoader.SetDefaultOptionValue(definition, option);
        MaaInterface.MaaInterfaceSelectOption March(MaaInterface.MaaInterfaceTask t)
            => t.Option!.Single(o => o.Name == "A_自动行军");
        March(task).SelectedCases = [];
        ActivityTaskResolver.InitializeProfiles(task);
        Assert.Contains("", March(ActivityTaskResolver.CreateResolvedTask(task, "Hanapai", definition)).SelectedCases!);
        Assert.Empty(March(task).SelectedCases!);
        ActivityTaskResolver.SelectActivity(task, 6, definition);
        Assert.Empty(March(task).SelectedCases!);
        March(task).SelectedCases = [""];
        ActivityTaskResolver.SelectActivity(task, 2, definition);
        Assert.Contains("", March(task).SelectedCases!);
        March(task).SelectedCases = [];
        task = task.Clone();
        ActivityTaskResolver.InitializeProfiles(task);
        Assert.Contains("", March(task).SelectedCases!);
        ActivityTaskResolver.SelectActivity(task, 6, definition);
        Assert.Contains("", March(task).SelectedCases!);
        March(task).SelectedCases = [];
        Assert.Empty(March(ActivityTaskResolver.CreateResolvedTask(task, "TacticalTraining", definition)).SelectedCases!);
    }

    [Fact]
    public void 七个活动分别保存复选框和队伍并按识别结果加载()
    {
        var definition = LoadDefinition();
        var task = definition.Task!.Single(t => t.Entry == "Activity").Clone();
        foreach (var option in task.Option!) TaskLoader.SetDefaultOptionValue(definition, option);
        var cases = definition.Option!["选择活动"].Cases!;
        Assert.Equal(7, cases.Count);
        for (var i = 0; i < cases.Count; i++)
        {
            ActivityTaskResolver.SelectActivity(task, i, definition);
            task.Option!.Single(o => o.Name == "A_选择部队").Index = i % 5;
            task.Option!.Single(o => o.Name == "A_同步后勤").SelectedCases = i % 2 == 0 ? [""] : [];
        }
        var saved = task.ToString();
        for (var i = 0; i < cases.Count; i++)
        {
            var entry = cases[i].PipelineOverride!["Activity"]["next"]![0]!.ToString();
            var runtime = ActivityTaskResolver.CreateResolvedTask(task, entry, definition);
            Assert.Equal(entry, ActivityTaskResolver.ResolveEntry(runtime));
            Assert.Equal(i % 5, runtime.Option!.Single(o => o.Name == "A_选择部队").Index);
            Assert.Equal(i % 2 == 0, runtime.Option!.Single(o => o.Name == "A_同步后勤").SelectedCases!.Contains(""));
        }
        Assert.Equal(saved, task.ToString());
    }

    [Theory]
    [InlineData(7, null, true, 0)]
    [InlineData(null, "当前活动", true, 0)]
    [InlineData(5, null, false, 5)]
    [InlineData(null, "联队战", false, 1)]
    public void 旧版选择迁移保留运行方式(int? index, string? name, bool automatic, int expected)
    {
        var selector = new MaaInterface.MaaInterfaceSelectOption
        {
            Name = "选择活动", Index = index, SelectedCases = name == null ? null : [name]
        };
        var task = new MaaInterface.MaaInterfaceTask { Entry = "Activity", Option = [selector] };
        ActivityTaskResolver.MigrateSelection(task);
        ActivityTaskResolver.MigrateSelection(task);
        Assert.Equal(automatic, ActivityTaskResolver.IsAutomatic(task));
        Assert.Equal(expected, selector.Index);
        Assert.Single(task.Option!, o => o.Name == ActivityTaskResolver.AutomaticOption);
    }

    [Fact]
    public void 旧通用设置按活动独立保存且自动选择不覆盖编辑对象()
    {
        var definition = LoadDefinition();
        var task = definition.Task!.Single(t => t.Entry == "Activity").Clone();
        foreach (var option in task.Option!) TaskLoader.SetDefaultOptionValue(definition, option);
        MaaInterface.MaaInterfaceSelectOption Get(string name) => task.Option!.Single(o => o.Name == name);
        Get("A_选择部队").Index = 2;
        Get("A_首次出阵前执行自定编队").Index = 0;
        Get("A_疲劳处理").SubOptions = [new() { Name = "测试齿轮", Data = new() { ["数值"] = "旧值" } }];
        ActivityTaskResolver.InitializeProfiles(task);
        Assert.Equal(6, task.InactiveActivityOptions!.Count);
        Assert.Equal(0, Get("A_首次出阵前执行自定编队").Index);
        Assert.All(task.InactiveActivityOptions.Values, options =>
        {
            Assert.Equal(9, options.Count);
            Assert.Contains(options, option => option.Name == "A_首次出阵前执行自定编队"
                && option.Index == 1);
        });
        Get("A_选择部队").Index = 1;
        Get("A_疲劳处理").SubOptions![0].Data!["数值"] = "新值";
        ActivityTaskResolver.SelectActivity(task, 5, definition);
        Assert.Equal(2, Get("A_选择部队").Index);
        Assert.Equal("旧值", Get("A_疲劳处理").SubOptions![0].Data!["数值"]);
        Get("A_选择部队").Index = 4;
        task = JsonConvert.DeserializeObject<MaaInterface.MaaInterfaceTask>(JsonConvert.SerializeObject(task))!;
        ActivityTaskResolver.InitializeProfiles(task);
        var runtime = ActivityTaskResolver.CreateResolvedTask(task, "Underground", definition);
        Assert.Equal(1, runtime.Option!.Single(o => o.Name == "A_选择部队").Index);
        Assert.Equal(5, Get("选择活动").Index);
        Assert.Equal(4, Get("A_选择部队").Index);
        Assert.True(ActivityTaskResolver.IsAutomatic(task));
        ActivityTaskResolver.SelectActivity(task, 0, definition);
        Assert.Equal("新值", Get("A_疲劳处理").SubOptions![0].Data!["数值"]);
        ActivityTaskResolver.SelectActivity(task, 5, definition);
        Assert.Equal(4, Get("A_选择部队").Index);
        Get(ActivityTaskResolver.AutomaticOption).Index = 1;
        Assert.False(ActivityTaskResolver.IsAutomatic(task));
        Assert.Equal("EdoCastle", ActivityTaskResolver.ResolveEntry(task));
    }

    [Theory]
    [InlineData("AD_IsUndergroundEventPage", "Underground")]
    [InlineData("AD_IsRegimentBattleEventPage", "RegimentBattle")]
    [InlineData("AD_IsHanapaiEventPage", "Hanapai")]
    [InlineData("AD_IsHyakkiEnhanceEventPage", "HyakkiEnhance")]
    [InlineData("AD_IsHyakkiEventPage", "Hyakki")]
    [InlineData("AD_IsEdoCastleEventPage", "EdoCastle")]
    [InlineData("AD_IsTacticalTrainingEventPage", "TacticalTraining")]
    [InlineData("AD_IsHome", null)]
    public void 只接受七个活动页识别终点(string name, string? entry)
    {
        Assert.Equal(entry, ActivityTaskResolver.GetDetectedEntry(name));
    }

    [Theory]
    [InlineData("AD_DetectCurrentActivity", "AD_IsHyakkiEnhanceEventPage", "HyakkiEnhance")]
    [InlineData("AD_DetectCurrentActivity", "AD_IsHyakkiEventPage", "Hyakki")]
    [InlineData("AD_DetectCurrentActivity", "AD_IsRegimentBattleEventPage", "RegimentBattle")]
    [InlineData("AD_IsHyakkiEnhanceEventPage", "AD_IsHome", null)]
    public void 成功回调读取实际命中结果而非来源枢纽(string source, string hit, string? expected)
    {
        var details = new Newtonsoft.Json.Linq.JObject
        {
            ["name"] = source,
            ["node_details"] = new Newtonsoft.Json.Linq.JObject { ["name"] = hit, ["completed"] = true }
        };
        Assert.Equal(expected, ActivityTaskResolver.GetDetectedEntryFromCallback(details.ToString()));
        Assert.Null(ActivityTaskResolver.GetDetectedEntryFromCallback("{\"name\":\"AD_IsHyakkiEnhanceEventPage\"}"));
    }

    [Fact]
    public void 未识别前不擅自选择活动或读取专属设置()
    {
        var source = new MaaInterface.MaaInterfaceTask
        {
            Entry = "Activity",
            Option = [new() { Name = "选择活动", SelectedCases = ["当前活动"],
                SubOptions = [new() { Name = "TT_目标PT", Index = 1 }] }]
        };
        Assert.True(ActivityTaskResolver.IsAutomatic(source));
        Assert.Null(ActivityTaskResolver.ResolveEntry(source));
        Assert.DoesNotContain(ActivityTaskResolver.GetActiveOptions(source), option => option.Name == "TT_目标PT");
    }

    [Fact]
    public void 未配置过的活动补齐默认专属配置()
    {
        var definition = LoadDefinition();
        var source = definition.Task!.Single(task => task.Entry == "Activity").Clone();
        var runtime = ActivityTaskResolver.CreateResolvedTask(source, "EdoCastle", definition);
        Assert.Contains(ActivityTaskResolver.GetActiveOptions(runtime), option => option.Name == "EC_手动行动策略" && option.Index.HasValue);
        var hyakkiRuntime = ActivityTaskResolver.CreateResolvedTask(source, "Hyakki", definition);
        Assert.Contains(ActivityTaskResolver.GetActiveOptions(hyakkiRuntime), option => option.Name == "HK_防卫线难度" && option.Index.HasValue);
    }

    [Fact]
    public void 运行时识别日志补充当前记录而不污染下一个同名项()
    {
        var time = new DateTime(2026, 12, 2, 10, 0, 0);
        var records = WorkRecordBuilder.Build([
            new LogEntry(time, "INF", "名称=[活动综合] 入口=[Activity] 实际活动=[当前活动]"),
            new LogEntry(time, "INF", "名称=[活动综合] 入口=[Activity] 实际活动=[Hanapai]"),
            new LogEntry(time.AddSeconds(1), "INF", "开始任务：活动综合"),
            new LogEntry(time.AddSeconds(2), "INF", "[当前活动识别] 任务=[活动综合] 实际活动=[RegimentBattle]"),
            new LogEntry(time.AddSeconds(3), "INF", "[Record] [联队战] 完成一圈"),
            new LogEntry(time.AddSeconds(4), "INF", "任务完成：活动综合"),
            new LogEntry(time.AddSeconds(5), "INF", "开始任务：活动综合"),
            new LogEntry(time.AddSeconds(6), "INF", "[Record] [秘宝之里] 完成一圈"),
            new LogEntry(time.AddSeconds(7), "INF", "任务完成：活动综合")]);
        Assert.Equal(2, records.Count);
        Assert.Equal("RegimentBattle", records[0].Entry);
        Assert.Equal("Hanapai", records[1].Entry);
    }
}
