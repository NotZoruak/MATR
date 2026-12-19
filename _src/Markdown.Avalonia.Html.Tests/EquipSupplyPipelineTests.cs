using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using MFAAvalonia.Extensions.MaaFW;
using Newtonsoft.Json;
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
        Assert.Contains("EnsureRangedEquipmentEnabled", pipeline["FindEquipmentShortageSword"]!["next"]!.AsArray()
            .Select(item => item!.GetValue<string>()));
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
        Assert.Equal("Common/装备为空.png", empty["template"]!.GetValue<string>());
        var leave = pipeline["LeaveAutoEquip"]!;
        Assert.Equal("更换装备", leave["recognition"]!["param"]!["expected"]!.GetValue<string>());
        Assert.Equal("VerifyEquipmentShortageTeamSelect", Assert.Single(leave["next"]!.AsArray())!.GetValue<string>());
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
    public void 补充方式仅在使用一键装备时显示远程刀装()
    {
        var root = JsonNode.Parse(File.ReadAllText(FindInterfacePath()))!.AsObject();
        var options = root["option"]!.AsObject();

        foreach (var prefix in new[] { "S", "U", "HV", "RB", "HP", "HE", "HK", "EC", "TT", "A" })
        {
            var methodName = $"{prefix}_刀装补充方式";
            foreach (var name in new[] { $"{prefix}_补充刀装", methodName, $"{prefix}_记录不足时自动装备刀装", $"{prefix}_使用远程刀装" })
            {
                foreach (var item in options[name]!["cases"]!.AsArray())
                {
                    foreach (var patch in item!["pipeline_override"]!.AsObject())
                        Assert.Equal("enabled", Assert.Single(patch.Value!.AsObject()).Key);
                }
            }
            Assert.Equal(methodName, options[$"{prefix}_补充刀装"]!["cases"]![0]!["option"]![0]!.GetValue<string>());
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
            Assert.True(noCase!["pipeline_override"]!["EnsureRangedEquipmentDisabled"]!["enabled"]!.GetValue<bool>());
            Assert.True(yesCase!["pipeline_override"]!["EnsureRangedEquipmentEnabled"]!["enabled"]!.GetValue<bool>());

            var cases = recordOption["cases"]!.AsArray();
            Assert.Null(cases.Single(c => c!["name"]!.GetValue<string>() == "No")!["option"]);
            var enabled = cases.Single(c => c!["name"]!.GetValue<string>() == "Yes");
            Assert.Equal($"{prefix}_使用远程刀装", Assert.Single(enabled!["option"]!.AsArray())!.GetValue<string>());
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

    [Fact]
    public void 两种制作均在本次点击位置冻结并返回库存与资源检查()
    {
        var file = Path.Combine(Path.GetDirectoryName(FindPipelinePath())!, "EquipCraft.json");
        var pipeline = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
        Assert.False(pipeline["EquipCraft"]!["enabled"]!.GetValue<bool>());
        Assert.Equal("EQC_Stop", pipeline["EquipCraft"]!["next"]![0]!.GetValue<string>());
        foreach (var name in new[] { "EQC_Ten", "EQC_Single" })
        {
            var item = pipeline[name]!;
            Assert.Equal(800, item["post_wait_freezes"]!["time"]!.GetValue<int>());
            Assert.Equal(Numbers(item["action"]!["param"]!["target"]!), Numbers(item["post_wait_freezes"]!["target"]!));
            Assert.Equal("EQC_Read", item["next"]![0]!.GetValue<string>());
            var checks = item["recognition"]!["param"]!["all_of"]!.AsArray();
            foreach (var guard in new[] { "EQC_SameInventory", "EQC_Enough", "EQC_Recipe" })
                Assert.Contains(checks, check => check?.ToString() == guard);
        }
        Assert.Equal(4, pipeline["EQC_Enough"]!["recognition"]!["param"]!["all_of"]!.AsArray().Count);
        var routes = pipeline["EQC_Read"]!["next"]!.AsArray().Select(x => x!.ToString()).ToArray();
        Assert.Equal(new[] { "EQC_Stop", "EQC_Success", "EQC_CheckResources" }, routes.Take(3));
        Assert.Equal("[Anchor]Hub", Assert.Single(pipeline["EQC_Return"]!["next"]!.AsArray())!.ToString());
        foreach (var item in pipeline.Select(pair => pair.Value!))
        {
            Assert.Null(item["max_hit"]);
            if (item["action"]?["custom_action"]?.ToString() != "CompleteCurrentTaskAction") continue;
            Assert.Null(item["focus"]);
            Assert.Null(item["action"]!["custom_action_param"]!["stop_queue"]);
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
