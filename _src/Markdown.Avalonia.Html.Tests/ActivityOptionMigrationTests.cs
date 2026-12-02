using MFAAvalonia.Extensions.MaaFW;
using Xunit;
using System.Linq;
using System;
using System.IO;
using System.Collections.Generic;
using System.Reflection;
using MFAAvalonia.Configuration;
using MFAAvalonia.Helper;
using Newtonsoft.Json;

namespace Markdown.Avalonia.Html.Tests;

[Collection("实例配置迁移")]
public class ActivityOptionMigrationTests
{
    [Theory]
    [InlineData("Underground", "U_", false)]
    [InlineData("RegimentBattle", "RB_", false)]
    [InlineData("Hanapai", "HP_", true)]
    [InlineData("HyakkiEnhance", "HE_", true)]
    [InlineData("Hyakki", "HK_", true)]
    [InlineData("EdoCastle", "EC_", true)]
    [InlineData("TacticalTraining", "TT_", false)]
    public void 应逐项保留任务身份并转换通用和专属配置(string entry, string prefix, bool autoMarch)
    {
        var task = new MaaInterface.MaaInterfaceTask
        {
            Name = "自定义任务", Entry = entry, RepeatCount = 7, Check = true,
            Option = [new() { Name = prefix + "选择部队", Index = 2 }, new() { Name = prefix + "未知选项", Index = 4 }]
        };
        var result = ActivityOptionMigration.Migrate(task, new MaaInterface());
        Assert.Equal("Activity", result.Entry);
        Assert.Equal("自定义任务", result.DisplayNameOverride);
        Assert.Equal(7, result.RepeatCount);
        Assert.True(result.Check);
        Assert.Equal(2, result.Option!.Single(o => o.Name == "A_选择部队").Index);
        var activity = result.Option!.Single(o => o.Name == "选择活动");
        Assert.Contains(ActivityTaskResolver.GetActivityName(entry), activity.SelectedCases!);
        Assert.Contains(activity.SubOptions!, o => o.Name == prefix + "未知选项" && o.Index == 4);
        Assert.Equal(autoMarch, result.Option!.Single(o => o.Name == "A_自动行军").SelectedCases!.Count > 0);
        Assert.Equal(entry, task.Entry);
        Assert.Same(result, ActivityOptionMigration.Migrate(result, new MaaInterface()));
    }

    [Fact]
    public void 大阪疲劳顺序必须按含义转换()
    {
        var task = new MaaInterface.MaaInterfaceTask { Entry = "Underground", Option = [new() { Name = "U_疲劳处理", Index = 1 }] };
        var result = ActivityOptionMigration.Migrate(task, new MaaInterface());
        Assert.Equal(2, result.Option!.Single(o => o.Name == "A_疲劳处理").Index);
    }

    [Fact]
    public void 江户自动行军应转为开关且手动策略保守()
    {
        var task = new MaaInterface.MaaInterfaceTask { Entry = "EdoCastle", Option = [new() { Name = "EC_行动策略", Index = 0 }] };
        var result = ActivityOptionMigration.Migrate(task, new MaaInterface());
        Assert.NotEmpty(result.Option!.Single(o => o.Name == "A_自动行军").SelectedCases!);
        Assert.Equal(1, result.Option!.Single(o => o.Name == "选择活动").SubOptions!.Single(o => o.Name == "EC_手动行动策略").Index);
    }

    [Fact]
    public void 同活动多项必须保留独立可变配置()
    {
        var source = new MaaInterface.MaaInterfaceTask { Entry = "Hanapai", Option = [new() { Name = "HP_目标PT", Data = new() { ["pt"] = "123" } }] };
        var first = ActivityOptionMigration.Migrate(source, new MaaInterface());
        var second = ActivityOptionMigration.Migrate(source, new MaaInterface());
        first.Option![0].SubOptions![0].Data!["pt"] = "456";
        Assert.Equal("123", second.Option![0].SubOptions![0].Data!["pt"]);
        Assert.Equal("123", source.Option![0].Data!["pt"]);
    }

    [Fact]
    public void 不认识的疲劳策略必须中止而不覆盖原配置()
    {
        var source = new MaaInterface.MaaInterfaceTask { Entry = "Hanapai", Option = [new() { Name = "HP_疲劳处理", Index = 99 }] };
        Assert.Throws<InvalidOperationException>(() => ActivityOptionMigration.Migrate(source, new MaaInterface()));
        Assert.Equal("Hanapai", source.Entry);
        Assert.Equal(99, source.Option![0].Index);
    }

    [Fact]
    public void 批量保存失败必须恢复全部内存值和原文件()
    {
        var directory = Path.Combine(Path.GetTempPath(), "MATR-activity-" + Guid.NewGuid().ToString("N"));
        var field = typeof(AppPaths).GetField("_configDirectory", BindingFlags.NonPublic | BindingFlags.Static)!;
        var previous = field.GetValue(null);
        try
        {
            field.SetValue(null, directory);
            var config = new InstanceConfiguration("test");
            config.SetValues(new() { ["items"] = "旧队列", ["history"] = "旧历史" });
            var path = config.GetConfigFilePath();
            var original = File.ReadAllText(path);
            using (var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
                Assert.ThrowsAny<Exception>(() => config.SetValues(new() { ["items"] = "新队列", ["history"] = "新历史" }));
            Assert.Equal("旧队列", config.GetValue("items", ""));
            Assert.Equal("旧历史", config.GetValue("history", ""));
            Assert.Equal(original, File.ReadAllText(path));
        }
        finally
        {
            field.SetValue(null, previous);
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }
}
