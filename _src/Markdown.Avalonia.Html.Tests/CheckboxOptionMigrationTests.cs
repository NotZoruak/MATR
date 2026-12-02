using MFAAvalonia.Extensions.MaaFW;
using Xunit;
using Newtonsoft.Json;

namespace Markdown.Avalonia.Html.Tests;

public class CheckboxOptionMigrationTests
{
    [Theory]
    [InlineData("RB_目标PT", 1, true)]
    [InlineData("RB_目标PT", 0, false)]
    [InlineData("派遣前校验编队", 0, true)]
    [InlineData("派遣前校验编队", 1, false)]
    public void 旧开关按原顺序迁移且不遗留索引(string name, int index, bool expected)
    {
        var option = new MaaInterface.MaaInterfaceSelectOption { Name = name, Index = index };
        var definition = new MaaInterface.MaaInterfaceOption { Type = "checkbox", Cases = [new() { Name = "Yes" }] };
        CheckboxOptionMigration.Apply(option, definition);
        Assert.Equal(expected, option.SelectedCases!.Contains("Yes"));
        Assert.Null(option.Index);
        CheckboxOptionMigration.Apply(option, definition);
        Assert.Equal(expected, option.SelectedCases.Contains("Yes"));
    }

    [Fact]
    public void 新复选框默认开启不能被当成旧索引迁移()
    {
        var schema = new MaaInterface { Option = new() { ["长期远征计划"] = new() { Type = "checkbox", DefaultCases = ["Yes"], Cases = [new() { Name = "Yes" }] } } };
        var option = new MaaInterface.MaaInterfaceSelectOption { Name = "长期远征计划" };
        TaskLoader.SetDefaultOptionValue(schema, option);
        Assert.Contains("Yes", option.SelectedCases!);
        Assert.Null(option.Index);
    }

    [Fact]
    public void 资源字符串选项不冒充旧存档索引()
    {
        var schema = JsonConvert.DeserializeObject<MaaInterface>("""
            {"task":[{"name":"测试","entry":"Test","option":["卡死重启"]}],
             "option":{"卡死重启":{"type":"checkbox","default_case":[],"cases":[{"name":"Yes"}]}}}
            """, new JsonSerializerSettings { Converters = { new MFAAvalonia.Helper.Converters.MaaInterfaceSelectOptionConverter(true) } })!;
        var option = Assert.Single(Assert.Single(schema.Task!).Option!);
        Assert.Null(option.Index);
        TaskLoader.SetDefaultOptionValue(schema, option);
        Assert.Empty(option.SelectedCases!);
    }

    [Fact]
    public void 原空名称复选框改滑动开关仍保持勾选()
    {
        var option = new MaaInterface.MaaInterfaceSelectOption { Name = "S_王点前撤退", SelectedCases = [""] };
        CheckboxOptionMigration.Apply(option, new() { Type = "switch", Cases = [new() { Name = "No" }, new() { Name = "Yes" }] });
        Assert.Equal(1, option.Index);
        Assert.Null(option.SelectedCases);
    }

    [Fact]
    public void 已保存复选框选择不被旧索引覆盖()
    {
        var option = new MaaInterface.MaaInterfaceSelectOption { Name = "RB_目标PT", Index = 1, SelectedCases = [] };
        CheckboxOptionMigration.Apply(option, new() { Type = "checkbox" });
        Assert.Empty(option.SelectedCases);
        Assert.Null(option.Index);
    }
    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void 无响应重启改回开关保留已保存状态(bool enabled, int expectedIndex)
    {
        var option = new MaaInterface.MaaInterfaceSelectOption
        {
            Name = "卡死重启",
            SelectedCases = enabled ? ["Yes"] : []
        };
        var definition = new MaaInterface.MaaInterfaceOption
        {
            Type = "switch",
            Cases = [new() { Name = "Yes" }, new() { Name = "No" }]
        };
        CheckboxOptionMigration.Apply(option, definition);
        Assert.Equal(expectedIndex, option.Index);
        Assert.Null(option.SelectedCases);
        CheckboxOptionMigration.Apply(option, definition);
        Assert.Equal(expectedIndex, option.Index);
    }

}
