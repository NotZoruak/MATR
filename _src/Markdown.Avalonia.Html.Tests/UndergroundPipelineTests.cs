using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class UndergroundPipelineTests
{
    [Fact]
    public void 地下城确认出阵成功后才记录出阵()
    {
        var path = FindPipelinePath();
        var pipeline = JsonNode.Parse(File.ReadAllText(path))!;
        var sortie = JsonNode.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(path)!, "Sortie.json")))!;
        var confirm = pipeline["U_ConfirmEnterUnderground"]!;
        Assert.Null(confirm["focus"]);
        Assert.Null(confirm["next"]);
        Assert.Null(confirm["repeat"]);
        Assert.Equal(new[] { "AC_CheckDamage", "AC_CheckEquipment", "[JumpBack]U_ConfirmEnterUnderground", "U_SortieSuccess", "U_IsPreSortieConfirm" },
            pipeline["U_PostSortieHub"]!["next"]!.AsArray().Select(item => item!.GetValue<string>()));
        var success = pipeline["U_SortieSuccess"]!;
        Assert.True(JsonNode.DeepEquals(sortie["S_SortieSuccess"]!["recognition"], success["recognition"]));
        Assert.Equal("U_DetectWhereAmI", Assert.Single(success["next"]!.AsArray())!.GetValue<string>());
        var log = success["focus"]!["Node.Action.Succeeded"]!;
        Assert.Equal("[大阪挖地] 出阵", log["content"]!.GetValue<string>());
        Assert.Equal("file", log["display"]!.GetValue<string>());
    }

    [Fact]
    public void 地下城主枢纽挂载公共修刀刀装与刷花出口锚点()
    {
        var pipelinePath = FindPipelinePath();
        Assert.True(File.Exists(pipelinePath), "应提供 Underground.json。\n" + pipelinePath);

        var pipeline = JsonNode.Parse(File.ReadAllText(pipelinePath))!.AsObject();
        var hub = pipeline["U_DetectWhereAmI"]!.AsObject();
        var anchors = hub["anchor"]!.AsObject();

        Assert.Equal("U_DetectWhereAmI", anchors["Hub"]!.GetValue<string>());
        Assert.Equal("U_DetectWhereAmI", anchors["PublicFlowDone"]!.GetValue<string>());
        Assert.Equal("U_DetectWhereAmI", anchors["SupplyDone"]!.GetValue<string>());
        Assert.Equal("U_DetectWhereAmI", anchors["GrindDone"]!.GetValue<string>());

        var postSortieNext = pipeline["U_PostSortieHub"]!["next"]!.AsArray()
            .Select(item => item!.GetValue<string>())
            .ToArray();
        Assert.Contains("AC_CheckDamage", postSortieNext);
        Assert.Contains("AC_CheckEquipment", postSortieNext);
        var common = JsonNode.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(pipelinePath)!, "SortiePrepare.json")))!;
        Assert.Contains("TF_EnterFromTeamSelect", common["SP_FatigueCheck"]!["next"]!.AsArray().Select(n => n!.GetValue<string>()));
        Assert.Contains("[JumpBack]U_ConfirmEnterUnderground", postSortieNext);

    }

    [Fact]
    public void 地下城重伤停止使用日志与系统通知焦点()
    {
        var pipelinePath = FindPipelinePath();
        var pipeline = JsonNode.Parse(File.ReadAllText(pipelinePath))!.AsObject();
        var common = JsonNode.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(pipelinePath)!, "ActivityCommon.json")))!;
        var node = common["AC_LogStopOnDamage"]!.AsObject();

        Assert.Null(node["action"]);
        var focus = node["focus"]!["Node.Action.Succeeded"]!.AsObject();
        Assert.Equal("special:[重伤检测] 检测到刀剑男士重伤，停止任务", focus["content"]!.GetValue<string>());
        var display = focus["display"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray();
        Assert.Contains("log", display);
        Assert.Contains("notification", display);
        Assert.Null(node["on_error"]);
    }

    [Fact]
    public void 地下城疲劳刷花撤退应转入刷花主枢纽并只在刷花选项启用()
    {
        var pipelinePath = FindPipelinePath();
        var repositoryRoot = Directory.GetParent(Path.GetDirectoryName(pipelinePath)!)!.Parent!.Parent!.Parent!.FullName;
        var pipeline = JsonNode.Parse(File.ReadAllText(pipelinePath))!.AsObject();
        var sortiePrepare = JsonNode.Parse(File.ReadAllText(Path.Combine(repositoryRoot, "assets", "resource", "base", "pipeline", "SortiePrepare.json")))!.AsObject();
        var taskFlower = JsonNode.Parse(File.ReadAllText(Path.Combine(repositoryRoot, "assets", "resource", "base", "pipeline", "TaskFlowerBrush.json")))!.AsObject();
        var interfaceConfig = JsonNode.Parse(File.ReadAllText(Path.Combine(repositoryRoot, "assets", "interface.json")))!.AsObject();

        Assert.Equal(
            ["TF_FatigueBrushClickRetreat", "U_ReturnHomeAfterMarch"],
            pipeline["U_FatigueDetect"]!["next"]!.AsArray().Select(item => item!.GetValue<string>()));
        Assert.Equal(
            "file",
            pipeline["U_FatigueDetect"]!["focus"]!["Node.Action.Succeeded"]!["display"]!.GetValue<string>());
        Assert.False(sortiePrepare.ContainsKey("SP_FatigueBrushClickRetreat"));
        Assert.False(sortiePrepare.ContainsKey("SP_FatigueBrushConfirmRetreat"));
        Assert.False(taskFlower["TF_FatigueBrushClickRetreat"]!["enabled"]!.GetValue<bool>());
        Assert.Equal(
            ["TF_FatigueBrushConfirmRetreat", "TF_FatigueBrushClickRetreat"],
            taskFlower["TF_FatigueBrushClickRetreat"]!["next"]!.AsArray().Select(item => item!.GetValue<string>()));
        Assert.Equal(["[Anchor]Hub"], taskFlower["TF_FatigueBrushClickRetreat"]!["on_error"]!.AsArray().Select(item => item!.GetValue<string>()));
        Assert.Equal(["TF_FatigueBrushConfirmRetreat", "TF_StartFlowerBrushLog"], taskFlower["TF_FatigueBrushConfirmRetreat"]!["next"]!.AsArray().Select(item => item!.GetValue<string>()));
        Assert.False(pipeline.ContainsKey("U_FatigueBrushReturnHome"));
        Assert.False(pipeline.ContainsKey("U_FatigueBrushConfirmReturnHome"));

        var cases = interfaceConfig["option"]!["U_疲劳处理"]!["cases"]!.AsArray()
            .Select(item => item!.AsObject())
            .ToDictionary(item => item["name"]!.GetValue<string>());
        Assert.True(cases["刷花"]["pipeline_override"]!["TF_FatigueBrushClickRetreat"]!["enabled"]!.GetValue<bool>());
        Assert.Null(cases["无"]["pipeline_override"]);
        Assert.Null(cases["停止"]["pipeline_override"]!["TF_FatigueBrushClickRetreat"]);
    }

    private static string FindPipelinePath()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var pipelinePath = Path.Combine(directory.FullName, "assets", "resource", "base", "pipeline", "Underground.json");
            if (Directory.Exists(Path.Combine(directory.FullName, ".git")))
                return pipelinePath;
        }

        throw new DirectoryNotFoundException("找不到 Underground.json 所在的仓库根目录。");
    }
}
