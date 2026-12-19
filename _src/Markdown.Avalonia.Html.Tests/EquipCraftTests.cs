using System.Linq;
using MFAAvalonia.Extensions.MaaFW;
using MFAAvalonia.Extensions.MaaFW.Custom;
using Newtonsoft.Json.Linq;
using Xunit;
using Decision = MFAAvalonia.Extensions.MaaFW.EquipCraftRun.Decision;

namespace Markdown.Avalonia.Html.Tests;

public class EquipCraftTests
{
    private static JObject Settings(bool ten = false, bool fallback = false) =>
        new() { ["limit"] = "3", ["minimum"] = "10000", ["row"] = 2, ["ten"] = ten, ["fallback"] = fallback };

    [Theory]
    [InlineData("200/200", false, false, "Full")]
    [InlineData("199/200", true, false, "Insufficient")]
    [InlineData("191/200", true, true, "Single")]
    [InlineData("192/200", false, false, "Single")]
    [InlineData("190/200", true, true, "Ten")]
    [InlineData("189/200", true, false, "Ten")]
    [InlineData("201/200", false, false, "Abnormal")]
    [InlineData("0/0", false, false, "Abnormal")]
    [InlineData("", false, false, "Abnormal")]
    public void 容量决定当前批次(string inventory, bool ten, bool fallback, string expected)
    {
        var run = new EquipCraftRun();
        Assert.Equal(Decision.Ready, run.Begin(Settings(ten, fallback)));
        Assert.Equal(expected, run.Observe(inventory).ToString());
    }

    [Fact]
    public void 九十九轮共用上限且只有持有量增加才结算一次()
    {
        var run = new EquipCraftRun();
        for (var round = 1; round <= 99; round++)
        {
            if (round is not (5 or 12 or 30 or 47)) continue;
            var decision = run.Begin(Settings(true));
            if (round == 47)
            {
                Assert.Equal(Decision.Limit, decision);
                break;
            }
            Assert.Equal(Decision.Ready, decision);
            Assert.Equal(Decision.Ten, run.Observe("180/200"));
            Assert.True(run.Prepare());
            if (round == 12)
            {
                Assert.Equal(Decision.Ten, run.Observe("180/200"));
                Assert.Equal(1, run.Successes);
                Assert.True(run.Prepare());
                Assert.Equal(Decision.Ready, run.Begin(Settings(true)));
            }
            var result = round == 30 ? "190/200" : "181/200";
            Assert.Equal(Decision.Success, run.Observe(result));
            Assert.NotEqual(Decision.Success, run.Observe(result));
        }
        Assert.Equal(3, run.Successes);
        Assert.Equal(0, new EquipCraftRun().Successes);
    }

    [Fact]
    public void 迟到的成功优先于满仓且异常读数不能触发下一次提交()
    {
        var run = new EquipCraftRun();
        run.Begin(Settings());
        run.Observe("199/200");
        Assert.True(run.Prepare());
        foreach (var text in new[] { "", "198/200", "200/201" })
        {
            Assert.Equal(Decision.Abnormal, run.Observe(text));
            Assert.False(run.Prepare());
        }
        Assert.Equal(Decision.Single, run.Observe("199/200"));
        Assert.Equal(Decision.Success, run.Observe("200/200"));
        Assert.Equal(1, run.Successes);
    }

    [Fact]
    public void 仅允许正确的框架和有效配置且四项资源执行严格比较()
    {
        var run = new EquipCraftRun();
        foreach (var (key, value) in new[] { ("limit", "0"), ("minimum", "-1"), ("minimum", ""), ("row", "6") })
        {
            var settings = Settings();
            settings[key] = value;
            Assert.Equal(Decision.Invalid, run.Begin(settings));
        }
        Assert.True((bool)EquipCraftAction.Begin(run, Settings(), "v5.16.0")["EQC_Stop"]!["enabled"]!);
        var patch = EquipCraftAction.Begin(run, Settings(), "v6.1.0-rc.1+cpu-nospin");
        Assert.False((bool)patch["EQC_Stop"]!["enabled"]!);
        Assert.True((bool)patch["EQC_Row2"]!["enabled"]!);
        Assert.False((bool)patch["EQC_Row1"]!["enabled"]!);
        foreach (var name in new[] { "EQC_Charcoal", "EQC_Steel", "EQC_Coolant", "EQC_Stone" })
        {
            Assert.Equal("$1 > 10000", patch[name]!["recognition"]!["param"]!["condition"]!.ToString());
            Assert.Equal("$1 <= 10000", patch[name + "Low"]!["recognition"]!["param"]!["condition"]!.ToString());
        }
        var recipe = EquipCraftAction.Recipe(["50", "50", "50", "250"]);
        Assert.Equal("^050$", recipe["EQC_Amount1"]!["recognition"]!["param"]!["expected"]!.ToString());
        Assert.Equal("^250$", recipe["EQC_Amount4"]!["recognition"]!["param"]!["expected"]!.ToString());
    }

    [Fact]
    public void 补充方式与制作开关并列且参数能合并()
    {
        var schema = CurrentActivityTests.LoadDefinition();
        foreach (var prefix in new[] { "S_", "U_", "A_", "HV_" })
        {
            var options = schema.Option!;
            var children = options[prefix + "补充刀装"].Cases!.Single().Option!;
            Assert.Equal(new[] { prefix + "刀装补充方式", prefix + "刀装不足时自动制作" }, children);
            var craft = options[children[1]];
            Assert.Equal("No", craft.DefaultCase);
            var token = new MaaToken();
            foreach (var key in new[] { "刀装不足时自动制作", "十连制作刀装", "刀装位不足时改单次", "刀装配方" })
                token.Merge(options[prefix + key].Cases!.Last().PipelineOverride!);
            foreach (var key in new[] { "资源下限", "最多制作次数" })
            {
                var input = options[prefix + key];
                var json = input.GenerateProcessedPipeline(new() { [key == "资源下限" ? "minimum" : "limit"] = "23" });
                token.Merge(Newtonsoft.Json.JsonConvert.DeserializeObject<System.Collections.Generic.Dictionary<string, JToken>>(json)!);
            }
            var param = JArray.Parse(token.ToString()).Last!["EquipCraft"]!["action"]!["custom_action_param"]!;
            Assert.True((bool)param["ten"]!);
            Assert.True((bool)param["fallback"]!);
            Assert.Equal(5, (int)param["row"]!);
            Assert.Equal("23", (string?)param["limit"]);
            Assert.Equal("23", (string?)param["minimum"]);
        }
    }
}
