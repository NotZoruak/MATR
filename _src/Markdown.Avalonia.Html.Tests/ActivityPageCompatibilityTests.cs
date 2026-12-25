using System;
using System.IO;
using System.Linq;
using MFAAvalonia.Extensions.MaaFW;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class ActivityPageCompatibilityTests
{
    [Fact]
    public void 百鬼迎击活动页与当前活动使用独立模板()
    {
        var root = FindRepositoryRoot();
        var hyakki = JObject.Parse(File.ReadAllText(Path.Combine(root, "assets", "resource", "base", "pipeline", "Hyakki.json")));
        var activityDetect = JObject.Parse(File.ReadAllText(Path.Combine(root, "assets", "resource", "base", "pipeline", "ActivityDetect.json")));

        AssertHyakkiTemplate(hyakki["HK_IsEventPage1"]?["recognition"]);
        AssertHyakkiTemplate(activityDetect["AD_IsHyakkiEventPage"]?["recognition"]);
    }

    [Fact]
    public void 恢复独立活动时保留当前通用设置且不修改综合项()
    {
        var source = new MaaInterface.MaaInterfaceTask { Name = "活动综合", Entry = "Activity", RepeatCount = 8,
            Option = [new() { Name = "A_选择部队", Index = 3 }, new() { Name = "选择活动", SubOptions = [new() { Name = "HE_选择难度", Index = 2 }] }] };
        var schema = new MaaInterface { Task = [new() { Name = "百鬼强化", Entry = "HyakkiEnhance", Option = [new() { Name = "HE_选择部队" }, new() { Name = "HE_选择难度" }] }], Option = new() };
        var restored = ActivityOptionMigration.RestoreOriginal(source, "HyakkiEnhance", schema);
        Assert.Equal("HyakkiEnhance", restored.Entry);
        Assert.Equal(8, restored.RepeatCount);
        Assert.Equal(3, restored.Option!.Single(option => option.Name == "HE_选择部队").Index);
        Assert.Equal(2, restored.Option.Single(option => option.Name == "HE_选择难度").Index);
        Assert.Equal("Activity", source.Entry);
        Assert.Equal("A_选择部队", source.Option![0].Name);
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    public void 大阪恢复疲劳策略时按原顺序还原(int selected, int expected)
    {
        var schema = new MaaInterface { Task = [new() { Name = "地下城", Entry = "Underground", Option = [new() { Name = "U_疲劳处理" }] }], Option = new() };
        var task = new MaaInterface.MaaInterfaceTask { Entry = "Activity", Option = [new() { Name = "A_疲劳处理", Index = selected }] };
        var restored = ActivityOptionMigration.RestoreOriginal(task, "Underground", schema);
        Assert.Equal(expected, Assert.Single(restored.Option!).Index);
    }

    [Theory]
    [InlineData("远征", true, 0)]
    [InlineData("远征", false, 1)]
    [InlineData("修刀", true, 1)]
    [InlineData("内番", false, 0)]
    [InlineData("派遣前校验编队", true, 0)]
    [InlineData("长期远征计划", true, 1)]
    [InlineData("自动使用堆肥", false, 0)]
    [InlineData("联动本丸刀帐", true, 1)]
    [InlineData("自动刷取内番服", false, 0)]
    [InlineData("耕作加成满值时跳过内番", true, 1)]
    public void 后勤恢复滑动开关时保留勾选状态(string name, bool enabled, int expected)
    {
        var definition = new MaaInterface.MaaInterfaceOption { Type = "switch", Cases = name is "远征" or "派遣前校验编队" ? [new() { Name = "Yes" }, new() { Name = "No" }] : [new() { Name = "No" }, new() { Name = "Yes" }] };
        var option = new MaaInterface.MaaInterfaceSelectOption { Name = name, SelectedCases = enabled ? ["Yes"] : [] };
        CheckboxOptionMigration.Apply(option, definition);
        Assert.Equal(expected, option.Index);
        Assert.Null(option.SelectedCases);
    }

    private static void AssertHyakkiTemplate(JToken? recognition)
    {
        var recognitionObject = Assert.IsType<JObject>(recognition);
        Assert.Equal("TemplateMatch", recognitionObject["type"]?.Value<string>());
        var param = Assert.IsType<JObject>(recognitionObject["param"]);
        Assert.Equal("templates/Common/activity/entry/hyakki_intercept.png", param["template"]?.Value<string>());
        Assert.True(param["green_mask"]?.Value<bool>());
        Assert.Equal([427, 69, 388, 52], Assert.IsType<JArray>(param["roi"]).Values<int>().ToArray());
        Assert.Equal(0.97, Assert.IsType<JArray>(param["threshold"]).Values<double>().Single());
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "assets", "interface.json")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("未找到项目根目录。");
    }
}
