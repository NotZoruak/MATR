using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class EquipSupplyPipelineTests
{
    [Fact]
    public void 合并远程修复后保留停止分支和本地自动装备入口()
    {
        var pipeline = JsonNode.Parse(File.ReadAllText(FindPipelinePath()))!.AsObject();
        var next = pipeline["IsEquipmentPanelVisible"]!["next"]!.AsArray()
            .Select(item => item!.GetValue<string>()).ToArray();
        Assert.Equal(new[] { "StopOnRemainingShortage", "FindEquipmentShortageSword", "LogSupplyDone" }, next);
        Assert.Equal("LogStopOnRemainingShortage", pipeline["StopOnRemainingShortage"]!["next"]![0]!.GetValue<string>());
        Assert.Equal("CompleteCurrentTaskAction", pipeline["LogStopOnRemainingShortage"]!["action"]!["custom_action"]!.GetValue<string>());
        Assert.Contains("EnsureRangedEquipmentEnabled", pipeline["FindEquipmentShortageSword"]!["next"]!.AsArray()
            .Select(item => item!.GetValue<string>()));
    }

    [Fact]
    public void 确认部队记录后处理记录刀装不足弹窗()
    {
        var pipelinePath = FindPipelinePath();
        Assert.True(File.Exists(pipelinePath), "应提供 EquipSupply.json。\n" + pipelinePath);

        var pipeline = JsonNode.Parse(File.ReadAllText(pipelinePath))!.AsObject();
        var confirm = pipeline["ConfirmEquipmentSupply"]!.AsObject();
        var next = confirm["next"]!.AsArray()
            .Select(item => item!.GetValue<string>())
            .ToArray();

        Assert.Contains("ConfirmRecordShortageWithoutFallback", next);
        Assert.Contains("ConfirmRecordEquipmentShortage", next);
        Assert.True(
            Array.IndexOf(next, "ConfirmRecordEquipmentShortage")
            < Array.IndexOf(next, "ConfirmRecordShortageWithoutFallback"));

        var equipmentShortage = pipeline["ConfirmRecordEquipmentShortage"]!.AsObject();
        Assert.False(equipmentShortage["enabled"]!.GetValue<bool>());
        Assert.Equal("OCR", equipmentShortage["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal(
            new[] { 568, 34, 142, 35 },
            equipmentShortage["recognition"]!["param"]!["roi"]!.AsArray()
                .Select(item => item!.GetValue<int>())
                .ToArray());
        Assert.Equal(
            "记录确认",
            equipmentShortage["recognition"]!["param"]!["expected"]!.GetValue<string>());
        Assert.Equal("Click", equipmentShortage["action"]!["type"]!.GetValue<string>());
        // 确认区域避开弹窗下方五号位的替换按钮，转场时不再点击确认。
        Assert.Equal(
            new[] { 1106, 542, 38, 19 },
            equipmentShortage["action"]!["param"]!["target"]!.AsArray()
                .Select(item => item!.GetValue<int>())
                .ToArray());
        Assert.Null(equipmentShortage["repeat"]);
        Assert.Equal(
            new[] { "VerifyEquipmentShortageTeamSelect", "[JumpBack]BackFromSwordSelect" },
            equipmentShortage["next"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray());
        Assert.Equal(
            new[] { "[Anchor]Hub" },
            equipmentShortage["on_error"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray());

        var shortage = pipeline["ConfirmRecordShortageWithoutFallback"]!.AsObject();
        Assert.Equal("OCR", shortage["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal(
            new[] { 568, 34, 142, 35 },
            shortage["recognition"]!["param"]!["roi"]!.AsArray()
                .Select(item => item!.GetValue<int>())
                .ToArray());
        Assert.Equal(
            "记录确认",
            shortage["recognition"]!["param"]!["expected"]!.GetValue<string>());
        Assert.Equal("Click", shortage["action"]!["type"]!.GetValue<string>());
        Assert.Equal(
            new[] { 776, 526, 56, 41 },
            shortage["action"]!["param"]!["target"]!.AsArray()
                .Select(item => item!.GetValue<int>())
                .ToArray());
        Assert.Equal(
            new[] { "LeaveTroopRecordSupply", "ConfirmRecordShortageWithoutFallback" },
            shortage["next"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray());

        var leave = pipeline["LeaveTroopRecordSupply"]!.AsObject();
        Assert.Equal("OCR", leave["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal(
            new[] { 571, 4, 146, 40 },
            leave["recognition"]!["param"]!["roi"]!.AsArray()
                .Select(item => item!.GetValue<int>())
                .ToArray());
        Assert.Equal("部队记录", leave["recognition"]!["param"]!["expected"]!.GetValue<string>());
        Assert.Equal("Click", leave["action"]!["type"]!.GetValue<string>());
        Assert.Equal(
            new[] { 57, 19, 31, 30 },
            leave["action"]!["param"]!["target"]!.AsArray()
                .Select(item => item!.GetValue<int>())
                .ToArray());
        Assert.Equal("LogRecordShortage", leave["next"]![0]!.GetValue<string>());

        var log = pipeline["LogRecordShortage"]!.AsObject();
        Assert.Equal("OCR", log["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal(
            new[] { 571, 4, 146, 40 },
            log["recognition"]!["param"]!["roi"]!.AsArray()
                .Select(item => item!.GetValue<int>())
                .ToArray());
        Assert.Equal("部队选择", log["recognition"]!["param"]!["expected"]!.GetValue<string>());
        Assert.Null(log["next"]);
        Assert.Equal("Custom", log["action"]!["type"]!.GetValue<string>());
        Assert.Equal(
            "CompleteCurrentTaskAction",
            log["action"]!["custom_action"]!.GetValue<string>());
        Assert.Equal(
            "刀装不足",
            log["action"]!["custom_action_param"]!["reason"]!.GetValue<string>());
    }

    [Fact]
    public void 自动装备前按配置同步远战勾选状态()
    {
        var pipeline = JsonNode.Parse(File.ReadAllText(FindPipelinePath()))!.AsObject();
        var enabled = pipeline["EnsureRangedEquipmentEnabled"]!.AsObject();
        var disabled = pipeline["EnsureRangedEquipmentDisabled"]!.AsObject();

        Assert.False(enabled["enabled"]!.GetValue<bool>());
        Assert.True(enabled["inverse"]!.GetValue<bool>());
        Assert.Equal("ColorMatch", enabled["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal(new[] { 434, 84, 24, 24 }, Numbers(enabled["recognition"]!["param"]!["roi"]!));
        Assert.Equal(new[] { 476, 93, 27, 9 }, Numbers(enabled["action"]!["param"]!["target"]!));

        Assert.False(disabled["enabled"]!.GetValue<bool>());
        Assert.Null(disabled["inverse"]);
        Assert.Equal("ColorMatch", disabled["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal(new[] { 434, 84, 24, 24 }, Numbers(disabled["recognition"]!["param"]!["roi"]!));
        Assert.Equal(new[] { 476, 93, 27, 9 }, Numbers(disabled["action"]!["param"]!["target"]!));
    }

    [Fact]
    public void 缺少刀装检查合并为大区域匹配并点击命中位置()
    {
        var pipeline = JsonNode.Parse(File.ReadAllText(FindPipelinePath()))!.AsObject();
        var panel = pipeline["IsEquipmentPanelVisible"]!.AsObject();
        Assert.Equal(
            new[] { "StopOnRemainingShortage", "FindEquipmentShortageSword", "LogSupplyDone" },
            panel["next"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray());

        var shortage = pipeline["FindEquipmentShortageSword"]!.AsObject();
        Assert.Equal("TemplateMatch", shortage["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal(
            new[] { 423, 123, 185, 560 },
            Numbers(shortage["recognition"]!["param"]!["roi"]!));
        Assert.Equal("Common/刀装不足.png", shortage["recognition"]!["param"]!["template"]!.GetValue<string>());
        Assert.Equal("Click", shortage["action"]!["type"]!.GetValue<string>());
        Assert.Null(shortage["action"]!["param"]);
        Assert.Equal(
            new[] { "EnsureRangedEquipmentEnabled", "EnsureRangedEquipmentDisabled", "ConfirmAutoEquip", "VerifyEquipmentShortageTeamSelect" },
            shortage["next"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray());
        Assert.Equal(
            new[] { "[Anchor]Hub" },
            shortage["on_error"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray());
    }

    [Fact]
    public void 记录刀装不足开关包含远程刀装内联子选项()
    {
        var root = JsonNode.Parse(File.ReadAllText(FindInterfacePath()))!.AsObject();
        var options = root["option"]!.AsObject();

        foreach (var prefix in new[] { "S", "U", "HV", "RB", "HP", "HE", "HK", "EC", "TT", "A" })
        {
            var recordOption = options[$"{prefix}_记录不足时自动装备刀装"]!.AsObject();
            Assert.True(recordOption["inline_sub_options"]!.GetValue<bool>());

            var rangedOption = options[$"{prefix}_使用远程刀装"]!.AsObject();
            Assert.Equal("switch", rangedOption["type"]!.GetValue<string>());
            Assert.Equal("No", rangedOption["default_case"]!.GetValue<string>());
            var noCase = rangedOption["cases"]!.AsArray()
                .Single(item => item!["name"]!.GetValue<string>() == "No");
            var yesCase = rangedOption["cases"]!.AsArray()
                .Single(item => item!["name"]!.GetValue<string>() == "Yes");
            Assert.True(noCase!["pipeline_override"]!["EnsureRangedEquipmentDisabled"]!["enabled"]!.GetValue<bool>());
            Assert.True(yesCase!["pipeline_override"]!["EnsureRangedEquipmentEnabled"]!["enabled"]!.GetValue<bool>());

            foreach (var @case in recordOption["cases"]!.AsArray())
            {
                Assert.Contains($"{prefix}_使用远程刀装", @case!["option"]!.AsArray().Select(item => item!.GetValue<string>()));
            }
        }
    }

    private static int[] Numbers(JsonNode node)
        => node.AsArray().Select(item => item!.GetValue<int>()).ToArray();

    private static string FindPipelinePath()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var pipelinePath = Path.Combine(directory.FullName, "assets", "resource", "base", "pipeline", "EquipSupply.json");
            if (Directory.Exists(Path.Combine(directory.FullName, ".git")))
                return pipelinePath;
        }

        throw new DirectoryNotFoundException("找不到 EquipSupply.json 所在的仓库根目录。");
    }

    private static string FindInterfacePath()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var interfacePath = Path.Combine(directory.FullName, "assets", "interface.json");
            if (Directory.Exists(Path.Combine(directory.FullName, ".git")))
                return interfacePath;
        }

        throw new DirectoryNotFoundException("找不到 assets/interface.json 所在的仓库根目录。");
    }
}
