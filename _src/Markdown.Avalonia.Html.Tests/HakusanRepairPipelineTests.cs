using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class HakusanRepairPipelineTests
{
    [Fact]
    public void 白山修刀已确认路由使用重伤入口并固定前往一一()
    {
        var pipelinePath = FindPipelinePath();
        Assert.True(File.Exists(pipelinePath), "应提供 TaskHakusanRepair.json。\n" + pipelinePath);

        var pipeline = JsonNode.Parse(File.ReadAllText(pipelinePath))!.AsObject();

        Assert.Equal("THR_NavigateClickMenu", pipeline["THR_IsPreDamage"]!["next"]![0]!.GetValue<string>());
        Assert.Equal(
            ["THR_NavigateIsInMenu", "THR_NavigateClickMenu"],
            ReadNext(pipeline["THR_NavigateClickMenu"]!));
        Assert.Equal("[Anchor]Hub", pipeline["THR_NavigateClickMenu"]!["on_error"]![0]!.GetValue<string>());
        Assert.Equal(
            [599, 36, 80, 43],
            pipeline["THR_NavigateIsInMenu"]!["recognition"]!["param"]!["roi"]!
                .AsArray().Select(item => item!.GetValue<int>()).ToArray());
        Assert.Equal("TemplateMatch", pipeline["THR_NavigateIsInMenu"]!["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal(
            "templates/Common/navigation/目录页面.png",
            pipeline["THR_NavigateIsInMenu"]!["recognition"]!["param"]!["template"]!.GetValue<string>());
        Assert.Equal("THR_Hub", pipeline["THR_NavigateIsInMenu"]!["next"]![0]!.GetValue<string>());

        Assert.DoesNotContain("THR_IsTeamSelect", ReadNext(pipeline["THR_Hub"]!));
        Assert.Equal("THR_RestartGame", pipeline["THR_Hub"]!["on_error"]![0]!.GetValue<string>());
        Assert.Equal("RestartGameAction", pipeline["THR_RestartGame"]!["action"]!["custom_action"]!.GetValue<string>());
        Assert.Equal("THR_Hub", pipeline["THR_RestartGame"]!["next"]![0]!.GetValue<string>());
        var teamSelect = pipeline["THR_IsTeamSelect"]!;
        Assert.Equal("TemplateMatch", teamSelect["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal("templates/Common/troops/部队选择.png", teamSelect["recognition"]!["param"]!["template"]!.GetValue<string>());
        Assert.Equal(
            [561, 1, 160, 49],
            teamSelect["recognition"]!["param"]!["roi"]!.AsArray().Select(item => item!.GetValue<int>()).ToArray());
        Assert.False(teamSelect["recognition"]!["param"]!["green_mask"]!.GetValue<bool>());
        Assert.Equal(0.95, teamSelect["recognition"]!["param"]!["threshold"]![0]!.GetValue<double>());
        Assert.Equal(["THR_ConfirmTeam", "THR_IsDamagedSword", "THR_LogNoDamagedSword"], ReadNext(teamSelect));
        Assert.Equal(["THR_IsDamagedSwordInSlot1", "THR_TouchDownDamagedSword"], ReadNext(pipeline["THR_IsDamagedSword"]!));
        Assert.Equal(["THR_DissolveExtraMembersHub"], ReadNext(pipeline["THR_IsDamagedSwordInSlot1"]!));
        Assert.Equal(["THR_IsDamagedSwordInSlot1"], ReadNext(pipeline["THR_TouchUpDamagedSwordToSlot1"]!));

        // 清理包含二号位，编入白山后才能开始交换，避免向空位拖动队长。
        Assert.Equal([1074, 211, 37, 421], pipeline["THR_DissolveExtraMembersCheck"]!["recognition"]!["param"]!["roi"]!
            .AsArray().Select(item => item!.GetValue<int>()).ToArray());
        Assert.Equal(["THR_DissolveExtraMembersCheck", "THR_ClickConfigureSlot2"], ReadNext(pipeline["THR_DissolveExtraMembersHub"]!));
        Assert.Equal([1021, 230, 32, 65], pipeline["THR_ClickConfigureSlot2"]!["action"]!["param"]!["target"]!
            .AsArray().Select(item => item!.GetValue<int>()).ToArray());
        Assert.Equal(["THR_IsHakusanInSlot2"], ReadNext(pipeline["THR_SelectHakusan"]!));
        Assert.Equal(["THR_TouchDownHakusan"], ReadNext(pipeline["THR_IsHakusanInSlot2"]!));
        Assert.Equal("THR_IsHakusanInSlot2", pipeline["THR_TouchDownHakusan"]!["action"]!["param"]!["target"]!.GetValue<string>());
        Assert.Equal(["THR_TouchMoveHakusanToSlot1"], ReadNext(pipeline["THR_TouchDownHakusan"]!));
        Assert.Equal("THR_IsDamagedSwordInSlot1", pipeline["THR_TouchMoveHakusanToSlot1"]!["action"]!["param"]!["target"]!.GetValue<string>());
        Assert.Equal(["THR_TouchUpHakusanToSlot1"], ReadNext(pipeline["THR_TouchMoveHakusanToSlot1"]!));
        Assert.Equal(["THR_IsDamagedSwordInSlot2"], ReadNext(pipeline["THR_TouchUpHakusanToSlot1"]!));
        Assert.Equal(["THR_IsHakusanInSlot1"], ReadNext(pipeline["THR_IsDamagedSwordInSlot2"]!));
        Assert.Equal(["THR_ClickEquipSlot2"], ReadNext(pipeline["THR_IsHakusanInSlot1"]!));
        Assert.Equal(["THR_UseRecord_Step1"], ReadNext(pipeline["THR_LogNoDamagedSword"]!));
    }

    [Fact]
    public void 新增及调整的白山编队流程在后续全部需要识别时提供异常出口()
    {
        var pipeline = JsonNode.Parse(File.ReadAllText(FindPipelinePath()))!.AsObject();
        var names = new[]
        {
            "THR_IsDamagedSword", "THR_IsDamagedSwordInSlot1", "THR_IsDamagedSwordInSlot2",
            "THR_DissolveExtraMembersHub", "THR_DissolveExtraMembersCheck", "THR_ClickConfigureSlot2",
            "THR_SelectHakusan", "THR_IsHakusanInSlot2", "THR_IsHakusanInSlot1",
            "THR_TouchDownDamagedSword", "THR_TouchMoveDamagedSwordToSlot1", "THR_TouchUpDamagedSwordToSlot1",
            "THR_TouchDownHakusan", "THR_TouchMoveHakusanToSlot1", "THR_TouchUpHakusanToSlot1"
        };
        foreach (var name in names)
        {
            var node = pipeline[name]!;
            var next = ReadNext(node);
            if (next.Length > 0 && next.All(target => pipeline[target]!["recognition"] is not null
                && pipeline[target]!["recognition"]!["type"]!.GetValue<string>() != "DirectHit"))
            {
                Assert.True(node["on_error"] is JsonArray { Count: > 0 }, name + " 缺少 on_error");
            }
        }
    }

    [Fact]
    public void 修刀公共流程统一从公共流程出口返回()
    {
        var repositoryRoot = FindRepositoryRoot();
        var pipelineDirectory = Path.Combine(repositoryRoot, "assets", "resource", "base", "pipeline");
        var pipelineFiles = new[]
        {
            "Repair.json",
            "TaskHakusanRepair.json",
            "TaskFlowerBrush.json",
            "Sortie.json",
            "Underground.json",
            "TacticalTraining.json",
            "EdoCastle.json",
            "Hanapai.json",
            "Harvest.json",
            "RegimentBattle.json"
        };

        foreach (var fileName in pipelineFiles)
        {
            var content = File.ReadAllText(Path.Combine(pipelineDirectory, fileName));
            Assert.DoesNotContain("[Anchor]RepairDone", content, StringComparison.Ordinal);
            Assert.DoesNotContain("\"RepairDone\":", content, StringComparison.Ordinal);
            Assert.Contains("PublicFlowDone", content, StringComparison.Ordinal);
        }
    }

    private static string[] ReadNext(JsonNode node) => node["next"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray();

    private static string FindPipelinePath()
    {
        return Path.Combine(FindRepositoryRoot(), "assets", "resource", "base", "pipeline", "TaskHakusanRepair.json");
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, ".git")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("找不到仓库根目录。");
    }
}
