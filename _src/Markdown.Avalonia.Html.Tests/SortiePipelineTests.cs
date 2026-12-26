using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class SortiePipelineTests
{
    [Fact]
    public void 常驻作战误入选刀页后经公共流程确认部队选择再跳回()
    {
        var path = FindPipelinePath();
        var pipeline = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        var common = JsonNode.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(path)!, "Interruption.json")))!;
        foreach (var source in new[] { "S_DetectWhereAmI", "S_IsTeamSelect", "S_PostSortieHub" })
            Assert.Contains(pipeline[source]!["next"]!.AsArray(), item => item!.GetValue<string>() == "[JumpBack]BackFromSwordSelect");

        var recovery = common["BackFromSwordSelect"]!;
        var recognition = recovery["recognition"]!;
        Assert.Equal("TemplateMatch", recognition["type"]!.GetValue<string>());
        Assert.Equal("templates/Common/interruption/刀剑男士选择.png", recognition["param"]!["template"]!.GetValue<string>());
        Assert.Equal("[530,6,224,45]", recognition["param"]!["roi"]!.ToJsonString());
        Assert.False(recognition["param"]!["green_mask"]!.GetValue<bool>());
        Assert.Equal("[0.95]", recognition["param"]!["threshold"]!.ToJsonString());
        Assert.Equal("Click", recovery["action"]!["type"]!.GetValue<string>());
        Assert.Equal("[137,11,31,30]", recovery["action"]!["param"]!["target"]!.ToJsonString());
        Assert.Null(recovery["repeat"]);
        Assert.Equal(["VerifyTeamSelectAfterSwordBack", "BackFromSwordSelect"],
            recovery["next"]!.AsArray().Select(item => item!.GetValue<string>()));
        var verify = common["VerifyTeamSelectAfterSwordBack"]!;
        Assert.Equal("TemplateMatch", verify["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal("templates/Common/troops/部队选择.png", verify["recognition"]!["param"]!["template"]!.GetValue<string>());
        Assert.Equal(
            new[] { 561, 1, 160, 49 },
            verify["recognition"]!["param"]!["roi"]!.AsArray().Select(item => item!.GetValue<int>()));
        Assert.Null(verify["action"]);
        Assert.Null(verify["next"]);
    }

    [Fact]
    public void 常驻作战与活动综合分别挂载首次编队选项()
    {
        var root = Directory.GetParent(Path.GetDirectoryName(FindPipelinePath())!)!.Parent!.Parent!.Parent!.FullName;
        var configuration = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "assets", "interface.json")))!.AsObject();
        var tasks = configuration["task"]!.AsArray();
        var optionDefinitions = configuration["option"]!.AsObject();

        foreach (var pair in new[]
        {
            (Entry: "Sortie", Option: "S_首次出阵前执行自定编队"),
            (Entry: "Activity", Option: "A_首次出阵前执行自定编队")
        })
        {
            var task = tasks.Single(item => item!["entry"]!.GetValue<string>() == pair.Entry)!;
            Assert.Contains(pair.Option, task["option"]!.AsArray().Select(item => item!.GetValue<string>()));
            Assert.Equal("No", optionDefinitions[pair.Option]!["default_case"]!.GetValue<string>());
            Assert.Equal(
                "FC_选择预设",
                optionDefinitions[pair.Option]!["cases"]![0]!["option"]![0]!.GetValue<string>());
        }
    }

    [Fact]
    public void 常驻疲劳处理独立于换队长且购买门票仅在开启后可用()
    {
        var root = Directory.GetParent(Path.GetDirectoryName(FindPipelinePath())!)!.Parent!.Parent!.Parent!.FullName;
        var options = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "assets", "interface.json")))!["option"]!;
        var cases = options["S_疲劳处理"]!["cases"]!.AsArray();
        foreach (var mode in new[] { "停止", "刷花" })
        {
            var settings = cases.Single(item => item!["name"]!.GetValue<string>() == mode)!["pipeline_override"]!;
            Assert.True(settings["SP_FatigueCheck"]!["enabled"]!.GetValue<bool>());
            Assert.Null(settings["SP_DragCaptain"]);
            Assert.Equal(mode == "停止", settings["SP_CompleteCurrentTaskAfterFatigue"]?["enabled"]?.GetValue<bool>() ?? false);
        }

        var sortie = JsonNode.Parse(File.ReadAllText(FindPipelinePath()))!;
        Assert.Equal("S_CompleteCurrentTaskAfterIsekaiNoTicket", sortie["S_IsIsekaiNoTicket"]!["next"]![0]!.GetValue<string>());
        var buy = options["异去_购买门票"]!["cases"]![0]!["pipeline_override"]!;
        Assert.Equal("S_IsIsekaiConfirmPurchase", buy["S_IsIsekaiNoTicket"]!["next"]![0]!.GetValue<string>());
    }

    [Fact]
    public void 任务中刷花在本丸未识别到目录时回到刷花枢纽处理远征结算()
    {
        var directory = Path.GetDirectoryName(FindPipelinePath())!;
        var flower = JsonNode.Parse(File.ReadAllText(Path.Combine(directory, "TaskFlowerBrush.json")))!;
        var next = flower["TF_IsHome"]!["next"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray();

        Assert.Equal(["TF_ClickMenu", "TF_Hub"], next);
        var hub = flower["TF_Hub"]!["next"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray();
        Assert.Contains("[JumpBack]IsBattleOrExpeditionExp", hub);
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
        Assert.Equal("templates/Common/drop/资源点.png", anyOf[0]!["recognition"]!["param"]!["template"]!.GetValue<string>());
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
    public void 常驻检非识别合并模板并从调用枢纽回跳()
    {
        var pipelinePath = FindPipelinePath();
        var repositoryRoot = Directory.GetParent(Path.GetDirectoryName(pipelinePath)!)!.Parent!.Parent!.Parent!.FullName;
        var pipeline = JsonNode.Parse(File.ReadAllText(pipelinePath))!.AsObject();
        var kebiishi = pipeline["S_IsKebiishi"]!;
        var anyOf = kebiishi["recognition"]!["param"]!["any_of"]!.AsArray();

        Assert.Equal("Or", kebiishi["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal(2, anyOf.Count);
        Assert.Equal("templates/Common/battle/检非.png", anyOf[0]!["recognition"]!["param"]!["template"]!.GetValue<string>());
        Assert.Equal("templates/Common/battle/检非2.png", anyOf[1]!["recognition"]!["param"]!["template"]!.GetValue<string>());
        Assert.Equal("Click", kebiishi["action"]!["type"]!.GetValue<string>());
        Assert.Equal(3, kebiishi["repeat"]!.GetValue<int>());
        Assert.Equal(500, kebiishi["repeat_delay"]!.GetValue<int>());
        Assert.Null(kebiishi["next"]);

        foreach (var hubName in new[] { "S_DetectWhereAmI", "S_PostSortieHub", "S_IsMarchingGone" })
        {
            var next = pipeline[hubName]!["next"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray();
            Assert.Contains("[JumpBack]S_IsKebiishi", next);
        }
        Assert.Equal(200, pipeline["S_IsMarchingGone"]!["rate_limit"]!.GetValue<int>());

        Assert.False(pipeline.ContainsKey("S_IsKebiishi1"));
        Assert.False(pipeline.ContainsKey("S_IsKebiishi2"));
        Assert.False(pipeline.ContainsKey("S_PostKebiishi1"));
        Assert.False(pipeline.ContainsKey("S_PostKebiishi2"));

        var interfaceConfig = JsonNode.Parse(File.ReadAllText(Path.Combine(repositoryRoot, "assets", "interface.json")))!.AsObject();
        var option = interfaceConfig["option"]!["S_避战检非"]!["cases"]![0]!["pipeline_override"]!;
        Assert.Equal(1, option["S_IsKebiishi"]!["repeat"]!.GetValue<int>());
        Assert.Equal("S_AvoidKebiRestart", option["S_IsKebiishi"]!["next"]![0]!.GetValue<string>());
        Assert.Null(option["S_IsKebiishi1"]);
        Assert.Null(option["S_IsKebiishi2"]);
        Assert.Null(option["S_PostKebiishi1"]);
        Assert.Null(option["S_PostKebiishi2"]);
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
            "[JumpBack]IsBattleOrExpeditionExp",
            "[JumpBack]IsBattleResult_Title",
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

        var prepare = JsonNode.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(pipelinePath)!, "SortiePrepare.json")))!;
        var team = prepare["SP_SelectTeam"]!;
        Assert.Equal("Click", team["action"]!["type"]!.GetValue<string>());
        Assert.Equal("ColorMatch", team["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal("[165,14,14]", team["recognition"]!["param"]!["lower"]!.ToJsonString());
        Assert.Equal("[185,34,34]", team["recognition"]!["param"]!["upper"]!.ToJsonString());
        Assert.Null(team["next"]);
        Assert.Null(team["repeat"]);
        Assert.Null(pipeline["S_IsTeamSelect"]!["action"]);
        Assert.Null(pipeline["S_CaptainHub"]);
        var teamNext = pipeline["S_IsTeamSelect"]!["next"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray();
        Assert.Equal(new[] { "[JumpBack]BackFromSwordSelect", "E_CheckTimerExpired", "SP_InitialFormation", "[JumpBack]SP_SelectTeam", "SP_DisableAutoMarch",
            "SP_EnableAutoMarch", "SP_ClickAutoMarchConfirm", "[JumpBack]SP_DragCaptain",
            "SP_FatigueCheck", "S_IsPreSortieConfirm" }, teamNext);
        Assert.False(prepare["SP_DragCaptain"]!["enabled"]!.GetValue<bool>());
        Assert.Equal("DragCaptainRecognition", prepare["SP_DragCaptain"]!["recognition"]!["param"]!["custom_recognition"]!.GetValue<string>());
        Assert.Null(prepare["SP_DragCaptain"]!["next"]);
        Assert.Equal("SP_VerifyTeamSelect", prepare["SP_ReturnFromAutoMarch"]!["next"]![0]!.GetValue<string>());
        Assert.Equal("[Anchor]Hub", prepare["SP_VerifyTeamSelect"]!["next"]![0]!.GetValue<string>());
        Assert.Null(prepare["SP_DragCaptain"]!["on_error"]);
        Assert.Equal("SP_CompleteCurrentTaskAfterFatigue", prepare["SP_FatigueCheck"]!["next"]![0]!.GetValue<string>());
        Assert.Equal("TF_EnterFromTeamSelect", prepare["SP_FatigueCheck"]!["next"]![1]!.GetValue<string>());
        Assert.Null(prepare["SP_ConfirmSortie"]!["next"]);
        Assert.Null(prepare["SP_ConfirmSortie"]!["on_error"]);
        Assert.Contains(pipeline["S_PostSortieHub"]!["next"]!.AsArray(), item => item!.GetValue<string>() == "[JumpBack]SP_ConfirmSortie");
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
        Assert.Equal("S_CompleteCurrentTaskAfterDamage", pipeline["S_StopOnDamagePopup"]!["next"]![0]!.GetValue<string>());
        var stop = pipeline["S_CompleteCurrentTaskAfterDamage"]!["action"]!;
        Assert.Equal("CompleteCurrentTaskAction", stop["custom_action"]!.GetValue<string>());
        Assert.Equal("重伤停止", stop["custom_action_param"]!["reason"]!.GetValue<string>());

        var hubAnchors = pipeline["S_DetectWhereAmI"]!["anchor"]!.AsObject();
        Assert.Equal("S_DetectWhereAmI", hubAnchors["GrindDone"]!.GetValue<string>());
        Assert.Equal("[Anchor]Hub", prepare["SP_FatigueCheck"]!["on_error"]![0]!.GetValue<string>());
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
    public void 异去结算识别合并两种模板并保留完成一圈出口()
    {
        var pipeline = JsonNode.Parse(File.ReadAllText(FindPipelinePath()))!.AsObject();
        var battleEnd = pipeline["S_IsIsekaiBattleEnd"]!;
        var templates = battleEnd["recognition"]!["param"]!["template"]!.AsArray();

        Assert.Equal("TemplateMatch", battleEnd["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal(["templates/Sortie/expedition_variant/异去结算_1.png", "templates/Sortie/expedition_variant/异去结算_5.png"], templates.Select(item => item!.GetValue<string>()));
        Assert.Equal("S_IsIsekaiRegionEnd", battleEnd["next"]![0]!.GetValue<string>());
        Assert.Equal("S_DetectWhereAmI", battleEnd["on_error"]![0]!.GetValue<string>());
        Assert.Equal("[常驻作战] 完成一圈", battleEnd["focus"]!["Node.Action.Succeeded"]!["content"]!.GetValue<string>());
        Assert.False(pipeline.ContainsKey("S_IsIsekaiBattleEnd_1"));
        Assert.False(pipeline.ContainsKey("S_IsIsekaiBattleEnd_5"));

        var hubNext = pipeline["S_DetectWhereAmI"]!["next"]!.AsArray()
            .Select(item => item!.GetValue<string>())
            .ToArray();
        Assert.Contains("S_IsIsekaiBattleEnd", hubNext);
        Assert.DoesNotContain("S_IsIsekaiBattleEnd_1", hubNext);
        Assert.DoesNotContain("S_IsIsekaiBattleEnd_5", hubNext);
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
        Assert.False(sortieTask.ContainsKey("pipeline_override"));

        var supplyPipeline = JsonNode.Parse(File.ReadAllText(Path.Combine(
            Path.GetDirectoryName(pipelinePath)!, "EquipSupply.json")))!.AsObject();
        Assert.False(supplyPipeline["IsEquipmentShortagePopup"]!["enabled"]!.GetValue<bool>());

        var supplyOption = interfaceConfig["option"]!["S_补充刀装"]!.AsObject();
        var enabledOverride = supplyOption["cases"]![0]!["pipeline_override"]!["IsEquipmentShortagePopup"]!["enabled"]!;
        Assert.True(enabledOverride.GetValue<bool>());

        var supplyMethod = interfaceConfig["option"]!["S_刀装补充方式"]!.AsObject();
        foreach (var supplyCase in supplyMethod["cases"]!.AsArray())
            Assert.False(supplyCase!.AsObject().ContainsKey("IsEquipmentShortagePopup"));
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
    public void 任务中刷花应先换队长再移除队员()
    {
        var pipelinePath = FindPipelinePath();
        var repositoryRoot = Directory.GetParent(Path.GetDirectoryName(pipelinePath)!)!.Parent!.Parent!.Parent!.FullName;
        var flowerPath = Path.Combine(repositoryRoot, "assets", "resource", "base", "pipeline", "TaskFlowerBrush.json");
        var pipeline = JsonNode.Parse(File.ReadAllText(flowerPath))!.AsObject();

        Assert.Equal(
            ["[JumpBack]SP_DragCaptain", "TF_DissolveCheck", "TF_CheckFatigue", "TF_ClickSortieNow"],
            pipeline["TF_DissolveHub"]!["next"]!.AsArray().Select(item => item!.GetValue<string>()));
    }

    [Fact]
    public void 常驻疲劳刷花撤退应转入刷花主枢纽并只在刷花选项启用()
    {
        var pipelinePath = FindPipelinePath();
        var repositoryRoot = Directory.GetParent(Path.GetDirectoryName(pipelinePath)!)!.Parent!.Parent!.Parent!.FullName;
        var pipeline = JsonNode.Parse(File.ReadAllText(pipelinePath))!.AsObject();
        var sortiePrepare = JsonNode.Parse(File.ReadAllText(Path.Combine(repositoryRoot, "assets", "resource", "base", "pipeline", "SortiePrepare.json")))!.AsObject();
        var taskFlowerPath = Path.Combine(repositoryRoot, "assets", "resource", "base", "pipeline", "TaskFlowerBrush.json");
        var taskFlower = JsonNode.Parse(File.ReadAllText(taskFlowerPath))!.AsObject();
        var interfaceConfig = JsonNode.Parse(File.ReadAllText(Path.Combine(repositoryRoot, "assets", "interface.json")))!.AsObject();

        Assert.Equal(
            ["TF_FatigueBrushClickRetreat", "S_ClickRetreat", "S_DetectWhereAmI"],
            pipeline["S_GuiFatigueLog"]!["next"]!.AsArray().Select(item => item!.GetValue<string>()));
        Assert.Equal(
            "file",
            pipeline["S_FatigueDetect"]!["focus"]!["Node.Action.Succeeded"]!["display"]!.GetValue<string>());
        Assert.False(sortiePrepare.ContainsKey("SP_FatigueBrushClickRetreat"));
        Assert.False(sortiePrepare.ContainsKey("SP_FatigueBrushConfirmRetreat"));
        Assert.False(taskFlower["TF_FatigueBrushClickRetreat"]!["enabled"]!.GetValue<bool>());
        Assert.Equal(
            ["TF_FatigueBrushConfirmRetreat", "TF_FatigueBrushClickRetreat"],
            taskFlower["TF_FatigueBrushClickRetreat"]!["next"]!.AsArray().Select(item => item!.GetValue<string>()));
        Assert.Equal(["[Anchor]Hub"], taskFlower["TF_FatigueBrushClickRetreat"]!["on_error"]!.AsArray().Select(item => item!.GetValue<string>()));
        Assert.Equal(["TF_FatigueBrushConfirmRetreat", "TF_StartFlowerBrushLog"], taskFlower["TF_FatigueBrushConfirmRetreat"]!["next"]!.AsArray().Select(item => item!.GetValue<string>()));
        Assert.False(pipeline.ContainsKey("S_FatigueBrushClickRetreat"));
        Assert.False(pipeline.ContainsKey("S_FatigueBrushConfirmRetreat"));

        var cases = interfaceConfig["option"]!["S_疲劳处理"]!["cases"]!.AsArray()
            .Select(item => item!.AsObject())
            .ToDictionary(item => item["name"]!.GetValue<string>());
        Assert.True(cases["刷花"]["pipeline_override"]!["TF_FatigueBrushClickRetreat"]!["enabled"]!.GetValue<bool>());
        Assert.Null(cases["无"]["pipeline_override"]);
        Assert.Null(cases["停止"]["pipeline_override"]!["TF_FatigueBrushClickRetreat"]);

        var startLog = taskFlower["TF_StartFlowerBrushLog"]!.AsObject();
        Assert.Null(startLog["recognition"]);
        Assert.Null(startLog["on_error"]);
        Assert.Equal(["TF_Hub"], startLog["next"]!.AsArray().Select(item => item!.GetValue<string>()));
        Assert.Equal(
            "special:[出阵疲劳检测] 有刀剑疲劳低于阈值，开始刷花",
            startLog["focus"]!["Node.Action.Succeeded"]!["content"]!.GetValue<string>());
        Assert.Equal(["TF_StartFlowerBrushLog"], taskFlower["TF_VerifyMenuOpenedForEntry"]!["next"]!.AsArray().Select(item => item!.GetValue<string>()));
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
