using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class SortiePipelineTests
{
    [Fact]
    public void 任务中刷花在本丸未识别到目录时回到刷花枢纽处理远征结算()
    {
        var directory = Path.GetDirectoryName(FindPipelinePath())!;
        var flower = JsonNode.Parse(File.ReadAllText(Path.Combine(directory, "TaskFlowerBrush.json")))!;
        var next = flower["TF_IsHome"]!["next"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray();

        Assert.Equal(["TF_ClickMenu", "TF_Hub"], next);
        var hub = flower["TF_Hub"]!["next"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray();
        Assert.Contains("[JumpBack]IsExpeditionReturn_Exp", hub);
        Assert.Contains("[JumpBack]IsExpeditionReturn_Title", hub);
        Assert.Equal("TF_Hub", flower["TF_ClickMenu"]!["next"]![0]!.GetValue<string>());
    }

    [Fact]
    public void 资源点识别优先使用模板匹配再回退到文字识别()
    {
        var pipelinePath = FindPipelinePath();
        var pipeline = JsonNode.Parse(File.ReadAllText(pipelinePath))!.AsObject();
        var anyOf = pipeline["S_IsResourcePoint"]!["recognition"]!["param"]!["any_of"]!.AsArray();

        Assert.Equal("TemplateMatch", anyOf[0]!["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal("OCR", anyOf[1]!["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal("Common/资源点.png", anyOf[0]!["recognition"]!["param"]!["template"]!.GetValue<string>());
        Assert.Equal("获得", anyOf[1]!["recognition"]!["param"]!["expected"]!.GetValue<string>());
        Assert.Equal(0.8, anyOf[0]!["recognition"]!["param"]!["threshold"]![0]!.GetValue<double>());
        Assert.Equal(
            [112, 594, 235, 27],
            anyOf[1]!["recognition"]!["param"]!["roi"]!.AsArray().Select(item => item!.GetValue<int>()));

        var actionParam = JsonNode.Parse(
            pipeline["S_IsResourcePoint"]!["action"]!["custom_action_param"]!.GetValue<string>())!.AsObject();
        var actionRois = actionParam["rois"]!.AsArray()
            .Select(item => item!.AsArray().Select(value => value!.GetValue<int>()).ToArray())
            .ToArray();
        Assert.Equal(
            [[112, 594, 235, 27], [112, 621, 235, 27]],
            actionRois);
    }

    [Fact]
    public void 常驻作战主枢纽挂载公共中断链但保留活动页专属识别()
    {
        var pipelinePath = FindPipelinePath();
        Assert.True(File.Exists(pipelinePath), "应提供 Sortie.json。\n" + pipelinePath);

        var pipeline = JsonNode.Parse(File.ReadAllText(pipelinePath))!.AsObject();
        var hub = pipeline["S_DetectWhereAmI"]!;
        var next = hub["next"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray();

        var expectedInterruptions = new[]
        {
            "[JumpBack]IsBattleResult_Exp",
            "[JumpBack]IsBattleResult_Title",
            "[JumpBack]IsExpeditionReturn_Exp",
            "[JumpBack]IsExpeditionReturn_Title",
            "[JumpBack]IsInMenu",
            "[JumpBack]IsAnnouncementPopup",
            "[JumpBack]IsTrainingLetter",
            "[JumpBack]IsLoginReward",
            "[JumpBack]IsAdvertisementPopup",
            "[JumpBack]IsGameIcon",
            "[JumpBack]IsLoginButton",
            "[JumpBack]IsGameUpdatePopup",
            "[JumpBack]IsInGameUpdatePopup",
            "[JumpBack]IsInternalReport",
            "[JumpBack]IsNetworkRequestTimeout",
            "[JumpBack]IsConnectionInterrupted",
            "IsServerMaintenance"
        };

        Assert.All(expectedInterruptions, interruption => Assert.Contains(interruption, next));
        Assert.Contains("S_IsInActivity", next);
        Assert.Equal("[JumpBack]FallbackWait", next[^1]);

        var formation = pipeline["S_IsFormationSelect"]!.AsObject();
        Assert.Equal("Click", formation["action"]!["type"]!.GetValue<string>());
        Assert.Equal(2, formation["repeat"]!.GetValue<int>());
        Assert.False(pipeline.ContainsKey("S_ClickFormation1"));
        Assert.False(pipeline.ContainsKey("S_ClickFormation2"));

        var team = pipeline["S_IsTeamSelect"]!.AsObject();
        Assert.Equal("Click", team["action"]!["type"]!.GetValue<string>());
        Assert.Null(team["repeat"]);
        Assert.Contains("S_CaptainHub", team["next"]!.AsArray().Select(item => item!.GetValue<string>()));
        Assert.False(pipeline.ContainsKey("S_ClickTeam"));

        var captainHub = pipeline["S_CaptainHub"]!.AsObject();
        Assert.Equal("S_DragCaptain", captainHub["next"]![0]!.GetValue<string>());
        Assert.False(pipeline["S_DragCaptain"]!["enabled"]!.GetValue<bool>());

        var teamNext = team["next"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray();
        Assert.DoesNotContain("S_CheckEquipmentPopup", teamNext);
        Assert.DoesNotContain("S_StopOnEquipmentPopup", teamNext);

        var postSortieNext = pipeline["S_PostSortieHub"]!["next"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray();
        var stopEquipmentIndex = Array.IndexOf(postSortieNext, "S_StopOnEquipmentPopup");
        Assert.Contains("IsEquipmentShortagePopup", postSortieNext);
        Assert.True(stopEquipmentIndex >= 0);
        Assert.False(pipeline.ContainsKey("S_CheckEquipmentPopup"));

        Assert.DoesNotContain(
            pipeline,
            pair => pair.Value?["action"]?["custom_action"]?.GetValue<string>() == "LogAction");
        Assert.DoesNotContain(
            pipeline,
            pair => pair.Value?["action"]?["custom_action"]?.GetValue<string>() == "GuiLogAction");
        Assert.Equal(
            "file",
            pipeline["S_SortieSuccess"]!["focus"]!["Node.Action.Succeeded"]!["display"]!.GetValue<string>());
        Assert.Equal(
            "[常驻作战] 道中撤退",
            pipeline["S_MidRetreat_E4_R1_1"]!["focus"]!["Node.Action.Succeeded"]!["content"]!.GetValue<string>());
        Assert.Equal(
            "file",
            pipeline["S_MidRetreat_E4_R1_1"]!["focus"]!["Node.Action.Succeeded"]!["display"]!.GetValue<string>());
        Assert.Equal(
            "file",
            pipeline["S_Boss_E4_R1"]!["focus"]!["Node.Action.Succeeded"]!["display"]!.GetValue<string>());
        Assert.Equal(
            "file",
            pipeline["S_IsIsekaiConfirmPurchase"]!["focus"]!["Node.Action.Succeeded"]!["display"]!.GetValue<string>());
        Assert.Null(pipeline["S_LogStopOnDamage"]!["action"]);
        Assert.Equal(
            "special:[重伤检测] 检测到刀剑男士重伤，停止任务",
            pipeline["S_LogStopOnDamage"]!["focus"]!["Node.Action.Succeeded"]!["content"]!.GetValue<string>());
        var damageDisplays = pipeline["S_LogStopOnDamage"]!["focus"]!["Node.Action.Succeeded"]!["display"]!
            .AsArray()
            .Select(item => item!.GetValue<string>())
            .ToArray();
        Assert.Contains("log", damageDisplays);
        Assert.Contains("notification", damageDisplays);

        var hubAnchors = pipeline["S_DetectWhereAmI"]!["anchor"]!.AsObject();
        Assert.Equal("S_DetectWhereAmI", hubAnchors["GrindDone"]!.GetValue<string>());
        Assert.Equal("S_DetectWhereAmI", pipeline["S_FatigueCheck"]!["on_error"]![0]!.GetValue<string>());
        Assert.DoesNotContain(pipeline.Select(pair => pair.Key), name => name.StartsWith("SF_", StringComparison.Ordinal));

        var firstJumpBack = Array.FindIndex(next, item => item.StartsWith("[JumpBack]", StringComparison.Ordinal));
        Assert.True(firstJumpBack >= 0);
        var maintenanceIndex = Array.IndexOf(next, "IsServerMaintenance");
        Assert.True(maintenanceIndex > firstJumpBack);
        Assert.All(next[(maintenanceIndex + 1)..], item => Assert.StartsWith("[JumpBack]", item));

        Assert.False(pipeline.ContainsKey("S_IsBattleResult_Exp"));
        Assert.False(pipeline.ContainsKey("S_IsBattleResult_Title"));
        Assert.False(pipeline.ContainsKey("S_IsMenuDirectory"));
        Assert.False(pipeline.ContainsKey("S_IsAnnouncementPopup"));
        Assert.False(pipeline.ContainsKey("S_IsConnectionInterrupted"));
    }

    [Fact]
    public void 常驻作战刀装补充开关不覆盖出阵后路由()
    {
        var pipelinePath = FindPipelinePath();
        var repositoryRoot = Directory.GetParent(Path.GetDirectoryName(pipelinePath)!)!.Parent!.Parent!.Parent!.FullName;
        var pipeline = JsonNode.Parse(File.ReadAllText(pipelinePath))!.AsObject();
        var interfaceConfig = JsonNode.Parse(File.ReadAllText(Path.Combine(repositoryRoot, "assets", "interface.json")))!.AsObject();

        var postSortieNext = pipeline["S_PostSortieHub"]!["next"]!.AsArray()
            .Select(item => item!.GetValue<string>())
            .ToArray();
        Assert.Contains("IsEquipmentShortagePopup", postSortieNext);

        var sortieTask = interfaceConfig["task"]!.AsArray()
            .Select(item => item!.AsObject())
            .Single(item => item["name"]!.GetValue<string>() == "合战场");
        Assert.False(sortieTask["pipeline_override"]!["IsEquipmentShortagePopup"]!["enabled"]!.GetValue<bool>());

        var supplyOption = interfaceConfig["option"]!["S_补充刀装"]!.AsObject();
        var enabledOverride = supplyOption["cases"]![0]!["pipeline_override"]!["IsEquipmentShortagePopup"]!["enabled"]!;
        Assert.True(enabledOverride.GetValue<bool>());
        Assert.Null(supplyOption["cases"]![0]!["pipeline_override"]!["S_PostSortieHub"]);
    }

    [Fact]
    public void 疲劳处理刷花与停止使用独立阈值()
    {
        var pipelinePath = FindPipelinePath();
        var repositoryRoot = Directory.GetParent(Path.GetDirectoryName(pipelinePath)!)!.Parent!.Parent!.Parent!.FullName;
        var interfaceConfig = JsonNode.Parse(File.ReadAllText(Path.Combine(repositoryRoot, "assets", "interface.json")))!.AsObject();
        var options = interfaceConfig["option"]!.AsObject();

        Assert.True(options.ContainsKey("疲劳处理刷花阈值"));
        Assert.True(options.ContainsKey("疲劳处理停止阈值"));
        Assert.Equal(
            options["疲劳处理刷花阈值"]!["pipeline_override"]!.ToJsonString(),
            options["疲劳处理停止阈值"]!["pipeline_override"]!.ToJsonString());

        var fatigueOptions = options
            .Where(pair => pair.Key.EndsWith("_疲劳处理", StringComparison.Ordinal))
            .Select(pair => (Name: pair.Key, Option: pair.Value!.AsObject()))
            .ToArray();
        Assert.NotEmpty(fatigueOptions);

        foreach (var (_, option) in fatigueOptions)
        {
            Assert.Null(option["inline_sub_options"]);
            var cases = option["cases"]!.AsArray()
                .Select(item => item!.AsObject())
                .ToDictionary(item => item["name"]!.GetValue<string>());
            Assert.Contains("疲劳处理刷花阈值", cases["刷花"]["option"]!.AsArray().Select(item => item!.GetValue<string>()));
            Assert.DoesNotContain("疲劳处理停止阈值", cases["刷花"]["option"]!.AsArray().Select(item => item!.GetValue<string>()));
            Assert.Contains("疲劳处理停止阈值", cases["停止"]["option"]!.AsArray().Select(item => item!.GetValue<string>()));
            Assert.DoesNotContain("疲劳处理刷花阈值", cases["停止"]["option"]!.AsArray().Select(item => item!.GetValue<string>()));
        }
    }

    [Fact]
    public void 单骑刷花强制开启自动行军()
    {
        var pipelinePath = FindPipelinePath();
        var repositoryRoot = Directory.GetParent(Path.GetDirectoryName(pipelinePath)!)!.Parent!.Parent!.Parent!.FullName;
        var flowerPath = Path.Combine(repositoryRoot, "assets", "resource", "base", "pipeline", "TaskFlowerBrush.json");
        var pipeline = JsonNode.Parse(File.ReadAllText(flowerPath))!.AsObject();

        Assert.Equal(
            ["TF_ConfirmTeam", "TF_EnableAutoMarch", "TF_DissolveHub"],
            pipeline["TF_IsTeamSelect"]!["next"]!.AsArray().Select(item => item!.GetValue<string>()));
        Assert.True(pipeline["TF_EnableAutoMarch"]!["enabled"]!.GetValue<bool>());
        Assert.Equal(
            [713, 580, 150, 50],
            pipeline["TF_ClickAutoMarchDelegate"]!["recognition"]!["param"]!["roi"]!.AsArray()
                .Select(item => item!.GetValue<int>()));
        Assert.Equal("TF_DissolveHub", pipeline["TF_ReturnFromAutoMarch"]!["next"]![0]!.GetValue<string>());
    }

    [Fact]
    public void 任务中刷花出阵后遇到重伤或刀装不足时停止任务()
    {
        var pipelinePath = FindPipelinePath();
        var repositoryRoot = Directory.GetParent(Path.GetDirectoryName(pipelinePath)!)!.Parent!.Parent!.Parent!.FullName;
        var flowerPath = Path.Combine(repositoryRoot, "assets", "resource", "base", "pipeline", "TaskFlowerBrush.json");
        var pipeline = JsonNode.Parse(File.ReadAllText(flowerPath))!.AsObject();

        var next = pipeline["TF_ClickSortieNow"]!["next"]!.AsArray()
            .Select(item => item!.GetValue<string>())
            .ToArray();
        Assert.Equal(
            ["IsPreDamage", "TF_StopOnDamagePopup", "IsEquipmentShortagePopup", "TF_StopOnEquipmentPopup", "TF_Hub"],
            next);
        Assert.Equal("TF_CompleteCurrentTaskAfterDamage", pipeline["TF_StopOnDamagePopup"]!["next"]![0]!.GetValue<string>());
        Assert.Equal("TF_CompleteCurrentTaskAfterEquipmentShortage", pipeline["TF_StopOnEquipmentPopup"]!["next"]![0]!.GetValue<string>());
    }

    private static string FindPipelinePath()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var pipelinePath = Path.Combine(directory.FullName, "assets", "resource", "base", "pipeline", "Sortie.json");
            if (Directory.Exists(Path.Combine(directory.FullName, ".git")))
                return pipelinePath;
        }

        throw new DirectoryNotFoundException("找不到 Sortie.json 所在的仓库根目录。");
    }
}
