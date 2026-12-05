using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using MFAAvalonia.Helper;
using MFAAvalonia.Extensions.MaaFW;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class AutoGoalPtTests
{
    [Theory]
    [InlineData("RB")]
    [InlineData("HP")]
    [InlineData("HE")]
    [InlineData("HK")]
    [InlineData("TT")]
    public void 新配置默认自动十四天且旧配置经加载仍保留手动日期(string prefix)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "assets/interface.json")))
            dir = dir.Parent;
        var root = JObject.Parse(File.ReadAllText(Path.Combine(dir!.FullName, "assets/interface.json")));
        var schema = new MaaInterface { Option = root["option"]!
            .ToObject<Dictionary<string, MaaInterface.MaaInterfaceOption>>()! };
        var plan = new MaaInterface.MaaInterfaceSelectOption { Name = prefix + "_日期计划", Index = 1 };
        TaskLoader.SetDefaultOptionValue(schema, plan);
        var mode = Assert.Single(plan.SubOptions!);
        Assert.Equal(0, mode.Index);
        var duration = Assert.Single(mode.SubOptions!);
        Assert.Equal("14", duration.Data!["duration_days"]);
        Assert.DoesNotContain(mode.SubOptions!, item => item.Name!.EndsWith("日期"));

        var start = new MaaInterface.MaaInterfaceSelectOption { Name = prefix + "_计划开始日期",
            Data = new() { ["start_date"] = "2026-11-26" } };
        var old = new MaaInterface.MaaInterfaceSelectOption { Name = prefix + "_目标PT", Index = 0,
            SubOptions = [new() { Name = prefix + "_日期计划", Index = 1, SubOptions = [start] }] };
        TaskLoader.SetDefaultOptionValue(schema, old);
        var migrated = old.SubOptions!.Single(item => item.Name == prefix + "_日期计划");
        var manual = Assert.Single(migrated.SubOptions!);
        Assert.Equal(1, manual.Index);
        Assert.Equal("2026-11-26", manual.SubOptions!.Single(item => item.Name == start.Name).Data!["start_date"]);
    }

    [Theory]
    [InlineData("2026-12-1005:00:00")]
    [InlineData("2026-12-10 05:00:00")]
    [InlineData("2026-12-10\n05：00：00")]
    public void OCR省略空格或换行时仍可识别完整结束时间(string text)
    {
        Assert.True(System.Text.RegularExpressions.Regex.IsMatch(text, ActivityGoalPtSettings.EndTimePattern));
        var settings = ActivityGoalPtSettings.ParseAuto(true, "10000", "14").ResolveEndTime(text);
        Assert.Equal(new DateOnly(2026, 11, 26), settings.StartDay);
        Assert.Equal(new DateOnly(2026, 12, 9), settings.EndDay);
    }

    [Fact]
    public void 自动计划按十四天和五点边界计算()
    {
        var settings = ActivityGoalPtSettings.ParseAuto(true, "10000", "14");
        var resolved = settings.ResolveEndTime("2026-12-10 05:00:00");
        Assert.Equal(new DateOnly(2026, 11, 26), resolved.StartDay);
        Assert.Equal(new DateOnly(2026, 12, 9), resolved.EndDay);
        Assert.Equal(7143L, ActivityGoalPtPlanner.GetAbsoluteGoal(10000, resolved.StartDay!.Value,
            resolved.EndDay!.Value, new DateOnly(2026, 12, 5)));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1.5")]
    [InlineData("abc")]
    [InlineData("999999999999")]
    public void 非法持续天数不得启用(string days)
        => Assert.False(ActivityGoalPtSettings.ParseAuto(true, "10000", days).Enabled);

    [Theory]
    [InlineData("")]
    [InlineData("2026-02-30 05:00:00")]
    [InlineData("12-10 05:00:00")]
    [InlineData("2026-12-10 05:00:00 2026-12-11 05:00:00")]
    public void 无效或歧义时间不得推算(string text)
        => Assert.Null(ActivityGoalPtSettings.ParseAuto(true, "10000", "14").ResolveEndTime(text).EndDay);

    [Fact]
    public void 支持中文冒号及跨年且结束瞬间不多算一天()
    {
        var resolved = ActivityGoalPtSettings.ParseAuto(true, "100", "14")
            .ResolveEndTime("结束时间：2027-01-05 05：00：00");
        Assert.Equal(new DateOnly(2026, 12, 22), resolved.StartDay);
        Assert.Equal(new DateOnly(2027, 1, 4), resolved.EndDay);
    }

    [Fact]
    public void 已保存的日期应迁入手动模式且重复迁移不改变选择()
    {
        var start = new MaaInterface.MaaInterfaceSelectOption { Name = "TT_计划开始日期",
            Data = new() { ["start_date"] = "2026-11-26" } };
        var option = new MaaInterface.MaaInterfaceSelectOption { Name = "TT_日期计划", SubOptions = [start] };
        ActivityGoalPtSettings.MigrateDateOptions(option);
        var mode = Assert.Single(option.SubOptions!);
        Assert.Equal("TT_时间设置", mode.Name);
        Assert.Equal(1, mode.Index);
        Assert.Same(start, Assert.Single(mode.SubOptions!));
        ActivityGoalPtSettings.MigrateDateOptions(option);
        Assert.Same(mode, Assert.Single(option.SubOptions!));
    }
}
