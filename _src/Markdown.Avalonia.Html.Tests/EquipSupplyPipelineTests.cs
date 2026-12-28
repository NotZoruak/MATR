using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using MFAAvalonia.Extensions.MaaFW;
using MFAAvalonia.Extensions.MaaFW.Custom;
using Newtonsoft.Json;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class EquipSupplyPipelineTests
{
    [Theory]
    [InlineData("S")]
    [InlineData("U")]
    [InlineData("HV")]
    [InlineData("A")]
    [InlineData("RB")]
    [InlineData("HP")]
    [InlineData("HE")]
    [InlineData("HK")]
    [InlineData("EC")]
    [InlineData("TT")]
    public void 使用远程刀装选项切换对应操作(string prefix)
    {
        var root = JsonNode.Parse(File.ReadAllText(FindInterfacePath()))!.AsObject();
        var option = root["option"]![$"{prefix}_使用远程刀装"]!.AsObject();
        var noCase = option["cases"]!.AsArray()
            .Single(item => item!["name"]!.GetValue<string>() == "No")!;
        var yesCase = option["cases"]!.AsArray()
            .Single(item => item!["name"]!.GetValue<string>() == "Yes")!;

        Assert.False(noCase["pipeline_override"]!["EnsureRangedEquipmentEnabled"]!["enabled"]!.GetValue<bool>());
        Assert.True(noCase["pipeline_override"]!["EnsureRangedEquipmentDisabled"]!["enabled"]!.GetValue<bool>());
        Assert.True(yesCase["pipeline_override"]!["EnsureRangedEquipmentEnabled"]!["enabled"]!.GetValue<bool>());
        Assert.False(yesCase["pipeline_override"]!["EnsureRangedEquipmentDisabled"]!["enabled"]!.GetValue<bool>());
    }

    [Fact]
    public void 合并远程修复后保留停止分支和本地自动装备入口()
    {
        var pipeline = JsonNode.Parse(File.ReadAllText(FindPipelinePath()))!.AsObject();
        var next = pipeline["IsEquipmentPanelVisible"]!["next"]!.AsArray()
            .Select(item => item!.GetValue<string>()).ToArray();
        Assert.Equal(new[] { "StopOnRemainingShortage", "FindEquipmentShortageSword", "LogSupplyDone" }, next);
        Assert.Equal("LogStopOnRemainingShortage", pipeline["StopOnRemainingShortage"]!["next"]![0]!.GetValue<string>());
        Assert.Contains("EnsureRangedEquipmentEnabled", pipeline["FindEquipmentShortageSword"]!["next"]!.AsArray()
            .Select(item => item!.GetValue<string>()));
    }

    [Fact]
    public void 部队选择页标题使用公共模板()
    {
        var pipeline = JsonNode.Parse(File.ReadAllText(FindPipelinePath()))!.AsObject();
        foreach (var name in new[] { "VerifyEquipmentShortageTeamSelect", "LogSupplyDone" })
        {
            var recognition = pipeline[name]!["recognition"]!;
            Assert.Equal("TemplateMatch", recognition["type"]!.GetValue<string>());
            var param = recognition["param"]!;
            Assert.Equal("templates/Common/troops/部队选择.png", param["template"]!.GetValue<string>());
            Assert.Equal(new[] { 556, 0, 170, 55 }, param["roi"]!.AsArray().Select(item => item!.GetValue<int>()).ToArray());
            Assert.False(param["green_mask"]!.GetValue<bool>());
            Assert.Equal(0.95, param["threshold"]![0]!.GetValue<double>());
        }
        Assert.Equal("OCR", pipeline["LogRecordShortage"]!["recognition"]!["type"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("LogStopOnRemainingShortage")]
    [InlineData("StopOnAutoEquipShortage")]
    [InlineData("LogRecordShortage")]
    public void 刀装不足仅由当前任务输出结束原因且不额外通知(string name)
    {
        var pipeline = JsonNode.Parse(File.ReadAllText(FindPipelinePath()))!.AsObject();
        var stop = pipeline[name]!;
        Assert.Equal("CompleteCurrentTaskAction", stop["action"]!["custom_action"]!.GetValue<string>());
        Assert.Equal("刀装不足", stop["action"]!["custom_action_param"]!["reason"]!.GetValue<string>());
        Assert.Null(stop["action"]!["custom_action_param"]!["stop_queue"]);
        Assert.Null(stop["focus"]);
        Assert.Null(stop["next"]);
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
        Assert.Equal("TemplateMatch", equipmentShortage["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal(
            new[] { 577, 35, 127, 39 },
            equipmentShortage["recognition"]!["param"]!["roi"]!.AsArray()
                .Select(item => item!.GetValue<int>())
                .ToArray());
        Assert.Equal(
            "templates/Common/troops/记录确认页面.png",
            equipmentShortage["recognition"]!["param"]!["template"]!.GetValue<string>());
        Assert.False(equipmentShortage["recognition"]!["param"]!["green_mask"]!.GetValue<bool>());
        Assert.Equal(
            new[] { 0.95 },
            equipmentShortage["recognition"]!["param"]!["threshold"]!.AsArray().Select(item => item!.GetValue<double>()));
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
        Assert.Equal("TemplateMatch", shortage["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal(
            new[] { 577, 35, 127, 39 },
            shortage["recognition"]!["param"]!["roi"]!.AsArray()
                .Select(item => item!.GetValue<int>())
                .ToArray());
        Assert.Equal(
            "templates/Common/troops/记录确认页面.png",
            shortage["recognition"]!["param"]!["template"]!.GetValue<string>());
        Assert.False(shortage["recognition"]!["param"]!["green_mask"]!.GetValue<bool>());
        Assert.Equal(
            new[] { 0.95 },
            shortage["recognition"]!["param"]!["threshold"]!.AsArray().Select(item => item!.GetValue<double>()));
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
        Assert.Equal("TemplateMatch", leave["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal(
            new[] { 572, 3, 140, 45 },
            leave["recognition"]!["param"]!["roi"]!.AsArray()
                .Select(item => item!.GetValue<int>())
                .ToArray());
        Assert.Equal(
            "templates/Common/troops/部队记录页面.png",
            leave["recognition"]!["param"]!["template"]!.GetValue<string>());
        Assert.True(leave["recognition"]!["param"]!["green_mask"]!.GetValue<bool>());
        Assert.Equal(
            new[] { 0.95 },
            leave["recognition"]!["param"]!["threshold"]!.AsArray().Select(item => item!.GetValue<double>()));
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
    public void 自动装备稳定后仅在按钮变灰且刀装栏仍有空位时停止当前任务()
    {
        var pipeline = JsonNode.Parse(File.ReadAllText(FindPipelinePath()))!.AsObject();
        var confirm = pipeline["ConfirmAutoEquip"]!;
        var button = new[] { 550, 77, 137, 35 };
        Assert.Equal(500, confirm["post_wait_freezes"]!["time"]!.GetValue<int>());
        Assert.Equal(button, Numbers(confirm["post_wait_freezes"]!["target"]!));
        Assert.Equal(new[] { "CheckAutoEquipShortage", "LeaveAutoEquip" },
            confirm["next"]!.AsArray().Select(n => n!.GetValue<string>()).ToArray());

        var stop = pipeline["CheckAutoEquipShortage"]!;
        Assert.Equal(new[] { "EquipCraft", "StopOnAutoEquipShortage" },
            stop["next"]!.AsArray().Select(n => n!.GetValue<string>()).ToArray());
        Assert.Equal("And", stop["recognition"]!["type"]!.GetValue<string>());
        var checks = stop["recognition"]!["param"]!["all_of"]!.AsArray();
        var gray = checks.Single(c => c!["recognition"]!["type"]!.GetValue<string>() == "ColorMatch")!["recognition"]!["param"]!;
        Assert.Equal(button, Numbers(gray["roi"]!));
        var empty = checks.Single(c => c!["recognition"]!["type"]!.GetValue<string>() == "TemplateMatch")!["recognition"]!["param"]!;
        Assert.Equal(new[] { 322, 136, 57, 256 }, Numbers(empty["roi"]!));
        Assert.Equal("templates/Common/equipment/装备为空.png", empty["template"]!.GetValue<string>());
        var leave = pipeline["LeaveAutoEquip"]!;
        Assert.Equal("更换装备", leave["recognition"]!["param"]!["expected"]!.GetValue<string>());
        Assert.Equal("VerifyEquipmentShortageTeamSelect", Assert.Single(leave["next"]!.AsArray())!.GetValue<string>());
    }

    [Fact]
    public void 刀装不足先进入制作入口并输出日志()
    {
        var supply = JsonNode.Parse(File.ReadAllText(FindPipelinePath()))!.AsObject();
        var shortage = supply["CheckAutoEquipShortage"]!;
        Assert.Equal(
            new[] { "EquipCraft", "StopOnAutoEquipShortage" },
            shortage["next"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray());

        var craft = JsonNode.Parse(File.ReadAllText(FindPipelinePath("EquipCraft.json")))!.AsObject();
        var entry = craft["EquipCraft"]!;
        Assert.Null(entry["recognition"]);
        Assert.Null(entry["action"]);
        Assert.Equal(
            new[] { "EQC_CheckCraftLimit", "EQC_EnterMenu" },
            entry["next"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray());
        Assert.Equal("EQC_Hub", Assert.Single(entry["on_error"]!.AsArray())!.GetValue<string>());
        var log = entry["focus"]!["Node.Action.Succeeded"]!;
        Assert.Equal("special:[刀装补充] 刀装不足，开始制作刀装", log["content"]!.GetValue<string>());
        Assert.Equal("log", log["display"]!.GetValue<string>());
    }

    [Fact]
    public void 刀装制作仅在开启选项时启用()
    {
        var craft = JsonNode.Parse(File.ReadAllText(FindPipelinePath("EquipCraft.json")))!.AsObject();
        Assert.False(craft["EquipCraft"]!["enabled"]!.GetValue<bool>());

        var root = JsonNode.Parse(File.ReadAllText(FindInterfacePath()))!.AsObject();
        var options = root["option"]!.AsObject();
        foreach (var prefix in new[] { "S", "A" })
        {
            var option = options[$"{prefix}_刀装不足时自动制作"]!;
            var noCase = option["cases"]!.AsArray().Single(item => item!["name"]!.GetValue<string>() == "No");
            var yesCase = option["cases"]!.AsArray().Single(item => item!["name"]!.GetValue<string>() == "Yes");
            Assert.Null(noCase!["pipeline_override"]);
            Assert.True(yesCase!["pipeline_override"]!["EquipCraft"]!["enabled"]!.GetValue<bool>());
        }

        foreach (var prefix in new[] { "U", "HV", "RB", "HP", "HE", "HK", "EC", "TT" })
            Assert.False(options.ContainsKey($"{prefix}_刀装不足时自动制作"));

        foreach (var prefix in new[] { "S", "A" })
        {
            var tenCraft = options[$"{prefix}_十连制作刀装"]!;
            Assert.Contains("剩余刀装位不足十个时自动改为单次", tenCraft["description"]!.GetValue<string>());
            var enabled = tenCraft["cases"]!.AsArray()
                .Single(item => item!["name"]!.GetValue<string>() == "Yes");
            Assert.Null(enabled!["option"]);
            Assert.True(enabled["pipeline_override"]!["EQC_CraftTen"]!["enabled"]!.GetValue<bool>());
            Assert.False(options.ContainsKey($"{prefix}_刀装位不足时改单次"));
        }
    }

    [Theory]
    [InlineData(0, 3, false)]
    [InlineData(2, 3, false)]
    [InlineData(3, 3, true)]
    [InlineData(4, 3, true)]
    public void 刀装制作次数识别按成功批次判断上限(int successfulBatches, int limit, bool expected)
    {
        Assert.Equal(expected, EquipCraftRecognition.HasReachedLimit(successfulBatches, limit));
    }

    [Theory]
    [InlineData(10000, 10000, 10000, 10000, 10000, false)]
    [InlineData(10000, 9999, 10000, 10000, 10000, true)]
    [InlineData(12000, 11000, 13000, 14000, 10000, false)]
    public void 刀装制作资源识别按最小值判断下限(
        int charcoal,
        int steel,
        int coolant,
        int stone,
        int minimum,
        bool expected)
    {
        Assert.Equal(
            expected,
            EquipCraftRecognition.HasResourceShortage(
                new[] { charcoal, steel, coolant, stone },
                minimum));
    }

    [Theory]
    [InlineData(0, 100, false)]
    [InlineData(99, 100, false)]
    [InlineData(100, 100, true)]
    public void 刀装制作刀装位识别按持有上限判断(int current, int capacity, bool expected)
    {
        Assert.Equal(expected, EquipCraftRecognition.HasReachedInventoryLimit(current, capacity));
    }

    [Fact]
    public void 刀装制作入口先检查制作次数上限()
    {
        var pipeline = JsonNode.Parse(File.ReadAllText(FindPipelinePath("EquipCraft.json")))!.AsObject();
        var entry = pipeline["EquipCraft"]!;
        Assert.Equal(
            new[] { "EQC_CheckCraftLimit", "EQC_EnterMenu" },
            entry["next"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray());

        var check = pipeline["EQC_CheckCraftLimit"]!;
        Assert.Equal("Custom", check["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal("EquipCraftRecognition", check["recognition"]!["param"]!["custom_recognition"]!.GetValue<string>());
        Assert.Equal("count", check["recognition"]!["param"]!["custom_recognition_param"]!["mode"]!.GetValue<string>());
        Assert.Equal("EQC_StopOnCraftLimit", Assert.Single(check["next"]!.AsArray())!.GetValue<string>());

        var stop = pipeline["EQC_StopOnCraftLimit"]!;
        Assert.Equal("CompleteCurrentTaskAction", stop["action"]!["custom_action"]!.GetValue<string>());
        Assert.Equal("刀装制作次数已达上限", stop["action"]!["custom_action_param"]!["reason"]!.GetValue<string>());

        var enterMenu = pipeline["EQC_EnterMenu"]!;
        Assert.Equal("TemplateMatch", enterMenu["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal(
            new[] { 1181, 4, 91, 68 },
            Numbers(enterMenu["recognition"]!["param"]!["roi"]!));
        Assert.Equal(
            "templates/Common/navigation/目录按钮.png",
            enterMenu["recognition"]!["param"]!["template"]!.GetValue<string>());
        Assert.Equal(
            new[] { 0.95 },
            enterMenu["recognition"]!["param"]!["threshold"]!.AsArray().Select(item => item!.GetValue<double>()));
        Assert.False(enterMenu["recognition"]!["param"]!["green_mask"]!.GetValue<bool>());
        Assert.Equal("Click", enterMenu["action"]!["type"]!.GetValue<string>());
        Assert.Contains(
            "EQC_EnterCraftPage",
            enterMenu["next"]!.AsArray().Select(item => item!.GetValue<string>()));

        var enterCraftPage = pipeline["EQC_EnterCraftPage"]!;
        Assert.Equal("TemplateMatch", enterCraftPage["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal(
            new[] { 594, 31, 90, 53 },
            Numbers(enterCraftPage["recognition"]!["param"]!["roi"]!));
        Assert.Equal(
            "templates/Common/navigation/目录页面.png",
            enterCraftPage["recognition"]!["param"]!["template"]!.GetValue<string>());
        Assert.False(enterCraftPage["recognition"]!["param"]!["green_mask"]!.GetValue<bool>());
        Assert.Equal(
            new[] { 0.95 },
            enterCraftPage["recognition"]!["param"]!["threshold"]!.AsArray().Select(item => item!.GetValue<double>()));
        Assert.Equal("Click", enterCraftPage["action"]!["type"]!.GetValue<string>());
        Assert.Equal(
            new[] { 747, 381, 80, 34 },
            Numbers(enterCraftPage["action"]!["param"]!["target"]!));
    }

    [Fact]
    public void 刀装制作主枢纽受全局无响应重启选项控制()
    {
        var pipeline = JsonNode.Parse(File.ReadAllText(FindPipelinePath("EquipCraft.json")))!.AsObject();
        var hub = pipeline["EQC_Hub"]!;
        Assert.Equal(0, hub["pre_delay"]!.GetValue<int>());
        Assert.Equal(120000, hub["timeout"]!.GetValue<int>());
        Assert.Equal("EQC_RestartGame", Assert.Single(hub["on_error"]!.AsArray())!.GetValue<string>());
        Assert.Equal("[JumpBack]FallbackWait", hub["next"]!.AsArray()[^1]!.GetValue<string>());

        var root = JsonNode.Parse(File.ReadAllText(FindInterfacePath()))!.AsObject();
        var restartOption = root["option"]!["卡死重启"]!;
        var enabledCase = restartOption["cases"]!.AsArray()
            .Single(item => item!["name"]!.GetValue<string>() == "Yes");
        Assert.False(enabledCase!["pipeline_override"]!["FallbackWait"]!["enabled"]!.GetValue<bool>());
    }

    [Fact]
    public void 刀装制作资源投入页面仅负责识别()
    {
        var pipeline = JsonNode.Parse(File.ReadAllText(FindPipelinePath("EquipCraft.json")))!.AsObject();
        var resourcePage = pipeline["EQC_IsCraftResourcePage"]!;
        Assert.Equal("OCR", resourcePage["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal(
            new[] { 511, 65, 260, 29 },
            Numbers(resourcePage["recognition"]!["param"]!["roi"]!));
        Assert.Equal(
            "刀装制作资源投入",
            resourcePage["recognition"]!["param"]!["expected"]!.GetValue<string>());
        Assert.True(resourcePage["recognition"]!["param"]!["only_rec"]!.GetValue<bool>());
        Assert.Equal(
            new[] { "EQC_CheckCraftResources", "EQC_CheckCraftInventoryLimit", "EQC_OpenHistory" },
            resourcePage["next"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray());
        Assert.Equal(
            new[] { "EQC_Hub" },
            resourcePage["on_error"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray());

        var resourceCheck = pipeline["EQC_CheckCraftResources"]!;
        Assert.Equal("Custom", resourceCheck["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal(
            "EquipCraftRecognition",
            resourceCheck["recognition"]!["param"]!["custom_recognition"]!.GetValue<string>());
        Assert.Equal(
            "resource",
            resourceCheck["recognition"]!["param"]!["custom_recognition_param"]!["mode"]!.GetValue<string>());
        Assert.Equal(
            "EQC_StopOnResourceShortage",
            Assert.Single(resourceCheck["next"]!.AsArray())!.GetValue<string>());

        var stop = pipeline["EQC_StopOnResourceShortage"]!;
        Assert.Equal("CompleteCurrentTaskAction", stop["action"]!["custom_action"]!.GetValue<string>());
        Assert.Equal(
            "剩余资源低于资源下限",
            stop["action"]!["custom_action_param"]!["reason"]!.GetValue<string>());

        var inventoryCheck = pipeline["EQC_CheckCraftInventoryLimit"]!;
        Assert.Equal("Custom", inventoryCheck["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal(
            "EquipCraftRecognition",
            inventoryCheck["recognition"]!["param"]!["custom_recognition"]!.GetValue<string>());
        Assert.Equal(
            "inventory",
            inventoryCheck["recognition"]!["param"]!["custom_recognition_param"]!["mode"]!.GetValue<string>());
        Assert.Equal(
            "EQC_StopOnCraftInventoryLimit",
            Assert.Single(inventoryCheck["next"]!.AsArray())!.GetValue<string>());

        var inventoryStop = pipeline["EQC_StopOnCraftInventoryLimit"]!;
        Assert.Equal("CompleteCurrentTaskAction", inventoryStop["action"]!["custom_action"]!.GetValue<string>());
        Assert.Equal(
            "持有刀装数量已达上限",
            inventoryStop["action"]!["custom_action_param"]!["reason"]!.GetValue<string>());

        var openHistory = pipeline["EQC_OpenHistory"]!;
        Assert.Equal("ColorMatch", openHistory["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal(
            new[] { 983, 107, 105, 28 },
            Numbers(openHistory["recognition"]!["param"]!["roi"]!));
        Assert.Equal(
            new[] { 0, 93, 105 },
            Numbers(openHistory["recognition"]!["param"]!["lower"]!));
        Assert.Equal(
            new[] { 12, 113, 125 },
            Numbers(openHistory["recognition"]!["param"]!["upper"]!));
        Assert.Equal(170, openHistory["recognition"]!["param"]!["count"]!.GetValue<int>());
        Assert.Equal("Click", openHistory["action"]!["type"]!.GetValue<string>());
        Assert.Equal(
            new[] { "EQC_OpenHistory", "EQC_IsHistoryOpen" },
            openHistory["next"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray());

        var historyOpen = pipeline["EQC_IsHistoryOpen"]!;
        Assert.Equal("OCR", historyOpen["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal(
            new[] { 469, 93, 110, 29 },
            Numbers(historyOpen["recognition"]!["param"]!["roi"]!));
        Assert.Equal("我的收藏", historyOpen["recognition"]!["param"]!["expected"]!.GetValue<string>());
        Assert.True(historyOpen["recognition"]!["param"]!["only_rec"]!.GetValue<bool>());
        Assert.Equal(
            new[] { "EQC_Hub" },
            historyOpen["on_error"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray());
        Assert.Contains(
            "[JumpBack]EQC_ClickMyFavorites",
            historyOpen["next"]!.AsArray().Select(item => item!.GetValue<string>()));
        Assert.Contains(
            "[JumpBack]EQC_SelectRecipe",
            historyOpen["next"]!.AsArray().Select(item => item!.GetValue<string>()));
        Assert.Equal(
            "EQC_IsRecipeSelected",
            historyOpen["next"]!.AsArray()[2]!.GetValue<string>());

        var recipeSelectedNext = pipeline["EQC_IsRecipeSelected"]!;
        Assert.Equal(
            "EQC_CraftTen",
            recipeSelectedNext["next"]!.AsArray()[0]!.GetValue<string>());

        var clickMyFavorites = pipeline["EQC_ClickMyFavorites"]!;
        Assert.Equal("ColorMatch", clickMyFavorites["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal(
            new[] { 459, 91, 132, 34 },
            Numbers(clickMyFavorites["recognition"]!["param"]!["roi"]!));
        Assert.Equal(
            new[] { 179, 179, 179 },
            Numbers(clickMyFavorites["recognition"]!["param"]!["lower"]!));
        Assert.Equal(
            new[] { 199, 199, 199 },
            Numbers(clickMyFavorites["recognition"]!["param"]!["upper"]!));
        Assert.Equal(100, clickMyFavorites["recognition"]!["param"]!["count"]!.GetValue<int>());
        Assert.Equal("Click", clickMyFavorites["action"]!["type"]!.GetValue<string>());
        Assert.Equal(500, clickMyFavorites["post_wait_freezes"]!["time"]!.GetValue<int>());
        Assert.Equal(
            new[] { 459, 91, 132, 34 },
            Numbers(clickMyFavorites["post_wait_freezes"]!["target"]!));
        Assert.Null(clickMyFavorites["next"]);
        Assert.Null(clickMyFavorites["on_error"]);

        var selectRecipe = pipeline["EQC_SelectRecipe"]!;
        Assert.True(selectRecipe["enabled"]?.GetValue<bool>() ?? true);
        Assert.Equal("ColorMatch", selectRecipe["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal(
            new[] { 1040, 151, 46, 49 },
            Numbers(selectRecipe["recognition"]!["param"]!["roi"]!));
        Assert.Equal(
            new[] { 33, 33, 33 },
            Numbers(selectRecipe["recognition"]!["param"]!["lower"]!));
        Assert.Equal(
            new[] { 53, 53, 53 },
            Numbers(selectRecipe["recognition"]!["param"]!["upper"]!));
        Assert.Equal(200, selectRecipe["recognition"]!["param"]!["count"]!.GetValue<int>());
        Assert.Equal("Click", selectRecipe["action"]!["type"]!.GetValue<string>());
        Assert.Equal(500, selectRecipe["post_wait_freezes"]!["time"]!.GetValue<int>());
        Assert.Equal(
            new[] { 1040, 151, 46, 49 },
            Numbers(selectRecipe["post_wait_freezes"]!["target"]!));
        Assert.Null(selectRecipe["next"]);
        Assert.Null(selectRecipe["on_error"]);

        var recipeSelected = pipeline["EQC_IsRecipeSelected"]!;
        Assert.Equal("ColorMatch", recipeSelected["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal(
            new[] { 964, 583, 22, 95 },
            Numbers(recipeSelected["recognition"]!["param"]!["roi"]!));
        Assert.Equal(
            new[] { 0, 93, 105 },
            Numbers(recipeSelected["recognition"]!["param"]!["lower"]!));
        Assert.Equal(
            new[] { 12, 113, 125 },
            Numbers(recipeSelected["recognition"]!["param"]!["upper"]!));
        Assert.Equal(2090, recipeSelected["recognition"]!["param"]!["count"]!.GetValue<int>());
        Assert.Null(recipeSelected["action"]);
        Assert.Equal(
            "EQC_CraftTen",
            recipeSelected["next"]!.AsArray()[0]!.GetValue<string>());
        Assert.Equal(
            new[] { "EQC_Hub" },
            recipeSelected["on_error"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray());

        var craftTen = pipeline["EQC_CraftTen"]!;
        Assert.False(craftTen["enabled"]!.GetValue<bool>());
        Assert.Equal("ColorMatch", craftTen["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal(
            new[] { 1132, 585, 101, 89 },
            Numbers(craftTen["recognition"]!["param"]!["roi"]!));
        Assert.Equal(
            new[] { 0, 93, 105 },
            Numbers(craftTen["recognition"]!["param"]!["lower"]!));
        Assert.Equal(
            new[] { 12, 113, 125 },
            Numbers(craftTen["recognition"]!["param"]!["upper"]!));
        Assert.Equal(1000, craftTen["recognition"]!["param"]!["count"]!.GetValue<int>());
        Assert.Equal("Click", craftTen["action"]!["type"]!.GetValue<string>());
        Assert.Equal(500, craftTen["post_wait_freezes"]!["time"]!.GetValue<int>());
        Assert.Equal(
            new[] { 1132, 585, 101, 89 },
            Numbers(craftTen["post_wait_freezes"]!["target"]!));
        Assert.Equal(
            "EQC_CheckTenCraftSlotShortageTen",
            craftTen["next"]!.AsArray()[0]!.GetValue<string>());
        Assert.Equal(
            "EQC_CheckCraftSuccess",
            craftTen["next"]!.AsArray()[1]!.GetValue<string>());
        Assert.Equal(
            new[] { "EQC_Hub" },
            craftTen["on_error"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray());

        var tenCraftSlotShortage = pipeline["EQC_CheckTenCraftSlotShortageTen"]!;
        Assert.Equal("ColorMatch", tenCraftSlotShortage["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal(
            new[] { 596, 478, 82, 52 },
            Numbers(tenCraftSlotShortage["recognition"]!["param"]!["roi"]!));
        Assert.Equal(
            new[] { 221, 68, 96 },
            Numbers(tenCraftSlotShortage["recognition"]!["param"]!["lower"]!));
        Assert.Equal(
            new[] { 241, 88, 116 },
            Numbers(tenCraftSlotShortage["recognition"]!["param"]!["upper"]!));
        Assert.Equal(1000, tenCraftSlotShortage["recognition"]!["param"]!["count"]!.GetValue<int>());
        Assert.Equal("Click", tenCraftSlotShortage["action"]!["type"]!.GetValue<string>());
        Assert.Equal(
            new[] { 1004, 174, 41, 20 },
            Numbers(tenCraftSlotShortage["action"]!["param"]!["target"]!));

        var oneCraftSlotShortage = pipeline["EQC_CheckTenCraftSlotShortageOne"]!;
        Assert.Contains(
            "EQC_StopOnCraftSlotShortage",
            oneCraftSlotShortage["next"]!.AsArray().Select(item => item!.GetValue<string>()));

        var slotShortageStop = pipeline["EQC_StopOnCraftSlotShortage"]!;
        Assert.Equal("CompleteCurrentTaskAction", slotShortageStop["action"]!["custom_action"]!.GetValue<string>());
        Assert.Equal(
            "刀装位不足",
            slotShortageStop["action"]!["custom_action_param"]!["reason"]!.GetValue<string>());
        Assert.Null(slotShortageStop["next"]);

        var craftSuccess = pipeline["EQC_CheckCraftSuccess"]!;
        Assert.Equal("Custom", craftSuccess["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal(
            "EquipCraftRecognition",
            craftSuccess["recognition"]!["param"]!["custom_recognition"]!.GetValue<string>());
        Assert.Equal(
            "success",
            craftSuccess["recognition"]!["param"]!["custom_recognition_param"]!["mode"]!.GetValue<string>());
        Assert.Null(craftSuccess["action"]);
        Assert.Equal(
            new[] { "[JumpBack]EQC_LeaveCraftPage", "[JumpBack]EQC_LeaveCraftPageSuccess" },
            craftSuccess["next"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray());
        Assert.Equal(
            new[] { "[Anchor]Hub" },
            craftSuccess["on_error"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray());
        Assert.Equal(
            "special:[刀装补充] 刀装制作成功",
            craftSuccess["focus"]!["Node.Action.Succeeded"]!["content"]!.GetValue<string>());
        Assert.Equal(
            "log",
            craftSuccess["focus"]!["Node.Action.Succeeded"]!["display"]!.GetValue<string>());

        var craftOne = pipeline["EQC_CraftOne"]!;
        Assert.Equal(
            "EQC_CheckCraftSuccess",
            craftOne["next"]!.AsArray()[1]!.GetValue<string>());

        var leaveCraftPage = pipeline["EQC_LeaveCraftPage"]!;
        Assert.Equal("TemplateMatch", leaveCraftPage["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal(
            new[] { 1181, 4, 91, 68 },
            Numbers(leaveCraftPage["recognition"]!["param"]!["roi"]!));
        Assert.Equal(
            "templates/Common/navigation/目录按钮.png",
            leaveCraftPage["recognition"]!["param"]!["template"]!.GetValue<string>());
        Assert.Equal(
            new[] { 0.95 },
            leaveCraftPage["recognition"]!["param"]!["threshold"]!.AsArray().Select(item => item!.GetValue<double>()));
        Assert.False(leaveCraftPage["recognition"]!["param"]!["green_mask"]!.GetValue<bool>());
        Assert.Equal("Click", leaveCraftPage["action"]!["type"]!.GetValue<string>());
        Assert.Null(leaveCraftPage["next"]);
        Assert.Null(leaveCraftPage["on_error"]);

        var recipeRois = new[]
        {
            new[] { 1040, 151, 46, 49 },
            new[] { 1039, 254, 47, 50 },
            new[] { 1041, 356, 46, 50 },
            new[] { 1039, 458, 46, 49 },
            new[] { 1040, 561, 46, 50 }
        };
        var interfaceRoot = JsonNode.Parse(File.ReadAllText(FindInterfacePath()))!.AsObject();
        foreach (var optionPrefix in new[] { "S", "A" })
        {
            var recipeOption = interfaceRoot["option"]!.AsObject()[$"{optionPrefix}_刀装配方"]!;
            for (var index = 0; index < recipeRois.Length; index++)
            {
                var recipeCase = recipeOption["cases"]!.AsArray()[index]!;
                var recipeOverride = recipeCase["pipeline_override"]!["EQC_SelectRecipe"]!;
                Assert.True(recipeOverride["enabled"]!.GetValue<bool>());
                Assert.Equal(
                    recipeRois[index],
                    Numbers(recipeOverride["recognition"]!["param"]!["roi"]!));
                Assert.Equal(500, recipeOverride["post_wait_freezes"]!["time"]!.GetValue<int>());
                Assert.Equal(
                    recipeRois[index],
                    Numbers(recipeOverride["post_wait_freezes"]!["target"]!));
            }
        }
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
        Assert.Equal("templates/Common/equipment/刀装不足.png", shortage["recognition"]!["param"]!["template"]!.GetValue<string>());
        Assert.Equal("Click", shortage["action"]!["type"]!.GetValue<string>());
        Assert.Null(shortage["action"]!["param"]);
        Assert.Equal(
            new[] { "EnsureRangedEquipmentEnabled", "EnsureRangedEquipmentDisabled", "ConfirmAutoEquip", "FindEquipmentShortageSword" },
            shortage["next"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray());
        Assert.Equal(
            new[] { "[Anchor]Hub" },
            shortage["on_error"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray());
    }

    [Fact]
    public void 补充方式仅在使用一键装备时显示远程刀装()
    {
        var root = JsonNode.Parse(File.ReadAllText(FindInterfacePath()))!.AsObject();
        var options = root["option"]!.AsObject();

        foreach (var prefix in new[] { "S", "A", "HV", "U" })
        {
            var methodName = $"{prefix}_刀装补充方式";
            var supplement = options[$"{prefix}_补充刀装"]!;
            var supplementOptions = supplement["cases"]![0]!["option"]!.AsArray()
                .Select(item => item!.GetValue<string>()).ToArray();
            Assert.Equal(prefix is "S" or "A" ? 2 : 1, supplementOptions.Length);
            Assert.Equal(methodName, supplementOptions[0]);
            if (prefix is "S" or "A")
                Assert.Equal($"{prefix}_刀装不足时自动制作", supplementOptions[1]);

            var supplementOverride = supplement["cases"]![0]!["pipeline_override"]!.AsObject();
            Assert.True(supplementOverride["IsEquipmentShortagePopup"]!["enabled"]!.GetValue<bool>());
            if (prefix is "U" or "A")
            {
                Assert.True(supplementOverride["AC_SupplyEquipment"]!["enabled"]!.GetValue<bool>());
                Assert.False(supplementOverride["AC_StopOnEquipmentPopup"]!["enabled"]!.GetValue<bool>());
            }
            if (prefix is "HV")
                Assert.False(supplementOverride["HV_StopOnEquipmentPopup"]!["enabled"]!.GetValue<bool>());

            var method = options[methodName]!;
            Assert.True(method["inline_sub_options"]!.GetValue<bool>());
            Assert.Equal("使用部队记录", method["default_case"]!.GetValue<string>());
            Assert.Equal($"{prefix}_记录不足时自动装备刀装", Assert.Single(method["cases"]![0]!["option"]!.AsArray())!.GetValue<string>());
            Assert.Equal($"{prefix}_使用远程刀装", Assert.Single(method["cases"]![1]!["option"]!.AsArray())!.GetValue<string>());
            var recordOption = options[$"{prefix}_记录不足时自动装备刀装"]!.AsObject();
            Assert.True(recordOption["inline_sub_options"]!.GetValue<bool>());

            var rangedOption = options[$"{prefix}_使用远程刀装"]!.AsObject();
            Assert.Equal("switch", rangedOption["type"]!.GetValue<string>());
            Assert.Equal("No", rangedOption["default_case"]!.GetValue<string>());
            var noCase = rangedOption["cases"]!.AsArray()
                .Single(item => item!["name"]!.GetValue<string>() == "No");
            var yesCase = rangedOption["cases"]!.AsArray()
                .Single(item => item!["name"]!.GetValue<string>() == "Yes");
            Assert.False(noCase!["pipeline_override"]!["EnsureRangedEquipmentEnabled"]!["enabled"]!.GetValue<bool>());
            Assert.True(noCase["pipeline_override"]!["EnsureRangedEquipmentDisabled"]!["enabled"]!.GetValue<bool>());
            Assert.True(yesCase!["pipeline_override"]!["EnsureRangedEquipmentEnabled"]!["enabled"]!.GetValue<bool>());
            Assert.False(yesCase["pipeline_override"]!["EnsureRangedEquipmentDisabled"]!["enabled"]!.GetValue<bool>());

            var cases = recordOption["cases"]!.AsArray();
            Assert.Null(cases.Single(c => c!["name"]!.GetValue<string>() == "No")!["option"]);
            var enabled = cases.Single(c => c!["name"]!.GetValue<string>() == "Yes");
            Assert.Equal($"{prefix}_使用远程刀装", Assert.Single(enabled!["option"]!.AsArray())!.GetValue<string>());
        }
    }

    [Fact]
    public void 所有记录缺装开关都启用记录确认回退()
    {
        var root = JsonNode.Parse(File.ReadAllText(FindInterfacePath()))!.AsObject();
        var options = root["option"]!.AsObject();

        foreach (var prefix in new[] { "S", "U", "HV", "A", "RB", "HP", "HE", "HK", "EC", "TT" })
        {
            var recordOption = options[$"{prefix}_记录不足时自动装备刀装"]!.AsObject();
            var enabled = recordOption["cases"]!.AsArray()
                .Single(item => item!["name"]!.GetValue<string>() == "Yes");
            var pipelineOverride = enabled!["pipeline_override"]!.AsObject();
            Assert.True(pipelineOverride["ConfirmRecordEquipmentShortage"]!["enabled"]!.GetValue<bool>(), prefix);
            Assert.False(pipelineOverride["StopOnRemainingShortage"]!["enabled"]!.GetValue<bool>(), prefix);
        }
    }

    [Theory]
    [InlineData("S", 0, true)]
    [InlineData("HV", 1, false)]
    [InlineData("U", 0, false)]
    [InlineData("A", 1, true)]
    [InlineData("RB", 0, true)]
    public void 旧任务保留记录开关和远程刀装且重载不覆盖新方式(string prefix, int index, bool enabled)
    {
        var schema = CurrentActivityTests.LoadDefinition();
        var supply = new MaaInterface.MaaInterfaceSelectOption
        {
            Name = $"{prefix}_补充刀装", SelectedCases = enabled ? [""] : [],
            SubOptions = [new()
            {
                Name = $"{prefix}_记录不足时自动装备刀装", Index = index,
                SubOptions = [new() { Name = $"{prefix}_使用远程刀装", Index = 1 }]
            }]
        };
        TaskLoader.SetDefaultOptionValue(schema, supply);
        Assert.Equal(enabled, supply.SelectedCases!.Contains(""));
        var method = Assert.Single(supply.SubOptions!);
        Assert.Equal($"{prefix}_刀装补充方式", method.Name);
        Assert.Equal(0, method.Index);
        var fallback = Assert.Single(method.SubOptions!);
        Assert.Equal(index, fallback.Index);
        Assert.Equal(1, Assert.Single(fallback.SubOptions!).Index);

        method.Index = 1;
        TaskLoader.SetDefaultOptionValue(schema, method);
        var saved = JsonConvert.DeserializeObject<MaaInterface.MaaInterfaceSelectOption>(JsonConvert.SerializeObject(supply))!;
        TaskLoader.SetDefaultOptionValue(schema, saved);
        var reloaded = Assert.Single(saved.SubOptions!);
        Assert.Equal(1, reloaded.Index);
        Assert.Equal(0, reloaded.SubOptions!.Single(o => o.Name == $"{prefix}_使用远程刀装").Index);
        Assert.Equal(1, Assert.Single(reloaded.SubOptions!.Single(o => o.Name == fallback.Name).SubOptions!).Index);
    }

    [Fact]
    public void 自动选择活动时迁移未打开的旧复选框且不改变当前任务()
    {
        var schema = CurrentActivityTests.LoadDefinition();
        var task = schema.Task!.Single(t => t.Entry == "Activity").Clone();
        foreach (var option in task.Option!) TaskLoader.SetDefaultOptionValue(schema, option);
        ActivityTaskResolver.InitializeProfiles(task);
        var supply = task.InactiveActivityOptions!["EdoCastle"].Single(o => o.Name == "A_补充刀装");
        supply.SelectedCases = [""];
        supply.SubOptions = [new()
        {
            Name = "A_记录不足时自动装备刀装", SelectedCases = ["Yes"],
            SubOptions = [new() { Name = "A_使用远程刀装", Index = 1 }]
        }];
        var runtime = ActivityTaskResolver.CreateResolvedTask(task, "EdoCastle", schema);
        var active = runtime.Option!.Single(o => o.Name == "A_补充刀装");
        var method = Assert.Single(active.SubOptions!);
        Assert.Equal("A_刀装补充方式", method.Name);
        var fallback = Assert.Single(method.SubOptions!);
        Assert.Equal(1, fallback.Index);
        Assert.Null(fallback.SelectedCases);
        Assert.Equal(1, Assert.Single(fallback.SubOptions!).Index);
        Assert.Empty(task.Option!.Single(o => o.Name == "A_补充刀装").SelectedCases!);
    }

    [Fact]
    public void 地下城与活动综合互转时保留开关含义及远程设置()
    {
        var schema = CurrentActivityTests.LoadDefinition();
        // 独立活动入口已从正式 interface.json 删除，这里保留旧版任务模板作为迁移夹具。
        schema.Task!.Add(new MaaInterface.MaaInterfaceTask
        {
            Name = "地下城",
            Entry = "Underground",
            Option = [new() { Name = "U_补充刀装" }],
        });
        var task = new MaaInterface.MaaInterfaceTask
        {
            Entry = "Underground",
            Option = [new()
            {
                Name = "U_补充刀装", SelectedCases = [""],
                SubOptions = [new()
                {
                    Name = "U_记录不足时自动装备刀装", Index = 0,
                    SubOptions = [new() { Name = "U_使用远程刀装", Index = 1 }]
                }]
            }]
        };
        var suite = ActivityOptionMigration.Migrate(task, schema);
        var method = Assert.Single(suite.Option!.Single(o => o.Name == "A_补充刀装").SubOptions!);
        var fallback = Assert.Single(method.SubOptions!);
        Assert.Equal(1, fallback.Index);
        Assert.Equal("A_使用远程刀装", Assert.Single(fallback.SubOptions!).Name);
        var restored = ActivityOptionMigration.RestoreOriginal(suite, "Underground", schema);
        var original = Assert.Single(restored.Option!.Single(o => o.Name == "U_补充刀装").SubOptions!);
        Assert.Equal("U_刀装补充方式", original.Name);
        Assert.Equal(0, Assert.Single(original.SubOptions!).Index);
        Assert.Equal(1, Assert.Single(original.SubOptions![0].SubOptions!).Index);
    }

    private static int[] Numbers(JsonNode node)
        => node.AsArray().Select(item => item!.GetValue<int>()).ToArray();

    private static string FindPipelinePath(string fileName = "EquipSupply.json")
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var pipelinePath = Path.Combine(directory.FullName, "assets", "resource", "base", "pipeline", fileName);
            if (Directory.Exists(Path.Combine(directory.FullName, ".git")))
                return pipelinePath;
        }

        throw new DirectoryNotFoundException($"找不到 {fileName} 所在的仓库根目录。");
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
