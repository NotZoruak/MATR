using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using MFAAvalonia.Extensions.MaaFW;
using MFAAvalonia.Extensions.MaaFW.Custom;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class ExpeditionBatchTests
{
    [Fact]
    public void 待派队列应保持当前队伍直到派遣完成后推进()
    {
        var stateType = GetBatchStateType();
        var state = Activator.CreateInstance(stateType)!;

        stateType.GetMethod("LoadCandidates")!.Invoke(state, [new[] { 2, 3 }]);

        Assert.True((bool)stateType.GetProperty("HasPending")!.GetValue(state)!);
        Assert.Equal(2, (int)stateType.GetProperty("CurrentTeam")!.GetValue(state)!);

        stateType.GetMethod("CompleteCurrent")!.Invoke(state, null);

        Assert.True((bool)stateType.GetProperty("HasPending")!.GetValue(state)!);
        Assert.Equal(3, (int)stateType.GetProperty("CurrentTeam")!.GetValue(state)!);

        stateType.GetMethod("CompleteCurrent")!.Invoke(state, null);

        Assert.False((bool)stateType.GetProperty("HasPending")!.GetValue(state)!);
        Assert.Equal(0, (int)stateType.GetProperty("CurrentTeam")!.GetValue(state)!);
    }

    [Theory]
    [InlineData("待机中", 2, true)]
    [InlineData("机动队员", 3, true)]
    [InlineData("远征中（01:29:43）", 2, false)]
    [InlineData("待机中", 0, false)]
    public void 批量扫描应保留机或队员语义并排除休息队伍(string statusText, int mapIndex, bool expected)
    {
        var stateType = GetBatchStateType();
        var method = stateType.GetMethod("IsDispatchable", BindingFlags.Public | BindingFlags.Static)!;

        Assert.Equal(expected, (bool)method.Invoke(null, [statusText, mapIndex])!);
    }

    [Fact]
    public void 地图编号十六应描述为四之四且固定OCR区块使用OnlyRec()
    {
        var stateType = GetBatchStateType();
        var describeMap = stateType.GetMethod("DescribeMap", BindingFlags.Public | BindingFlags.Static)!;
        var target = describeMap.Invoke(null, [16])!;
        var targetType = target.GetType();

        Assert.Equal(4, (int)targetType.GetProperty("Era")!.GetValue(target)!);
        Assert.Equal(4, (int)targetType.GetProperty("Region")!.GetValue(target)!);
        Assert.Equal("四", (string)targetType.GetProperty("EraText")!.GetValue(target)!);
        Assert.Equal("四", (string)targetType.GetProperty("RegionText")!.GetValue(target)!);

        var createEraOcr = stateType.GetMethod("CreateEraOcrNode", BindingFlags.Public | BindingFlags.Static)!;
        var createRegionOcr = stateType.GetMethod("CreateRegionOcrNode", BindingFlags.Public | BindingFlags.Static)!;
        var eraNode = createEraOcr.Invoke(null, [target])!;
        var regionNode = createRegionOcr.Invoke(null, [target])!;
        var eraJson = JsonNode.Parse((string)eraNode.GetType().GetMethod("ToJson")!.Invoke(eraNode, null)!)!;
        var regionJson = JsonNode.Parse((string)regionNode.GetType().GetMethod("ToJson")!.Invoke(regionNode, null)!)!;
        var eraRecognition = eraJson.AsObject().First().Value!;
        var regionRecognition = regionJson.AsObject().First().Value!;

        Assert.True(eraRecognition["only_rec"]!.GetValue<bool>());
        Assert.True(regionRecognition["only_rec"]!.GetValue<bool>());
        Assert.Equal(new[] { 808, 87, 30, 31 }, eraRecognition["roi"]!.AsArray().Select(item => item!.GetValue<int>()));
        Assert.Equal(new[] { 1022, 87, 30, 31 }, regionRecognition["roi"]!.AsArray().Select(item => item!.GetValue<int>()));
        Assert.Equal(["四"], eraRecognition["expected"]!.AsArray().Select(item => item!.GetValue<string>()));
        Assert.Equal(["四"], regionRecognition["expected"]!.AsArray().Select(item => item!.GetValue<string>()));
    }

    [Fact]
    public void 远征入口应继续由Pipeline模板识别并点击()
    {
        var pipeline = LoadExpeditionPipeline();
        var hubNext = pipeline["E_IsTeamStatusPanel"]!["next"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray();

        Assert.Contains("E_BatchScan", hubNext);
        Assert.Contains("E_NaibanAnchorInit", hubNext);

        var openNode = pipeline["E_BatchOpenExpedition"]!;
        var recognition = openNode["recognition"]!;

        Assert.Equal("TemplateMatch", recognition["type"]!.GetValue<string>());
        Assert.Equal("templates/Common/expedition/home_expedition.png", recognition["param"]!["template"]!.GetValue<string>());
        Assert.Equal(new[] { 374, 42, 39, 108 }, recognition["param"]!["roi"]!.AsArray().Select(item => item!.GetValue<int>()));
        Assert.Equal("Click", openNode["action"]!["type"]!.GetValue<string>());
    }

    [Fact]
    public void 派遣日志后应先检查队列而不是直接返回本丸()
    {
        var pipeline = LoadExpeditionPipeline();
        var logNext = pipeline["E_LogDispatch"]!["next"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray();

        Assert.Equal(["E_BatchHasPending", "E_GoHome"], logNext);

        var pendingNext = pipeline["E_BatchHasPending"]!["next"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray();
        Assert.Equal(["E_BatchSelectMap"], pendingNext);

        var selectTeamNext = pipeline["E_BatchSelectTeam"]!["next"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray();
        Assert.Contains("E_BatchVerifyTeam", selectTeamNext);
        Assert.Equal("team", pipeline["E_BatchVerifyTeam"]!["recognition"]!["param"]!["custom_recognition_param"]!["mode"]!.GetValue<string>());
    }

    [Fact]
    public void 远征应移除按五支队伍复制的旧派遣链()
    {
        var pipeline = LoadExpeditionPipeline();
        var keys = pipeline.Select(item => item.Key).ToHashSet();

        foreach (var prefix in new[]
                 {
                     "E_CheckTeam", "E_SelectTeam", "E_VerifyScreen", "E_SelectMap",
                     "E_ClickSmallMap", "E_ConfirmDispatch", "E_SelectTeamBtn",
                     "E_ConfirmTeamBtn", "E_CheckConfiguredMembers", "E_MarkTeam",
                     "E_SkipTeam", "E_ExpSubHub"
                 })
        {
            for (var team = 1; team <= 5; team++)
                Assert.DoesNotContain($"{prefix}{team}", keys);
        }

        Assert.Equal(0, pipeline["E_BatchSelectMap"]!["pre_delay"]!.GetValue<int>());
        Assert.Equal(0, pipeline["E_BatchSelectMap"]!["post_delay"]!.GetValue<int>());
    }

    [Fact]
    public void 部队确认颜色范围不得上下界反转()
    {
        var stateType = GetBatchStateType();
        var createNode = stateType.GetMethod("CreateSelectedTeamNode", BindingFlags.Public | BindingFlags.Static);

        Assert.NotNull(createNode);
        var node = createNode!.Invoke(null, [1])!;
        var json = JsonNode.Parse((string)node.GetType().GetMethod("ToJson")!.Invoke(node, null)!)!;
        var recognition = json.AsObject().First().Value!;

        Assert.Equal("ColorMatch", recognition["recognition"]!.GetValue<string>());
        Assert.Equal([179, 179, 179], recognition["lower"]!.AsArray().Select(item => item!.GetValue<int>()));
        Assert.Equal([199, 199, 199], recognition["upper"]!.AsArray().Select(item => item!.GetValue<int>()));
        Assert.Equal([89, 109, 1, 1], recognition["roi"]!.AsArray().Select(item => item!.GetValue<int>()));
        Assert.Equal(1, recognition["count"]!.GetValue<int>());
    }

    [Fact]
    public void 派遣前编队校验开关应控制通用批次节点()
    {
        var interfacePath = FindRepositoryFile("assets", "interface.json");
        var interfaceJson = JsonNode.Parse(File.ReadAllText(interfacePath))!;
        var cases = interfaceJson["option"]!["派遣前校验编队"]!["cases"]!.AsArray();
        var enabled = cases.Single(item => item!["name"]!.GetValue<string>() == "Yes");
        var disabled = cases.Single(item => item!["name"]!.GetValue<string>() == "No");

        Assert.True(enabled!["pipeline_override"]!["E_BatchCheckConfiguredMembers"]!["enabled"]!.GetValue<bool>());
        Assert.False(disabled!["pipeline_override"]!["E_BatchCheckConfiguredMembers"]!["enabled"]!.GetValue<bool>());
    }

    [Fact]
    public void 通用编队节点应能从队伍选项读取成员名单()
    {
        var task = new MaaInterface.MaaInterfaceTask
        {
            Name = "后勤",
            Entry = "Expedition",
            Option =
            [
                new MaaInterface.MaaInterfaceSelectOption
                {
                    Name = "远征",
                    Index = 0,
                    SubOptions =
                    [
                        new MaaInterface.MaaInterfaceSelectOption
                        {
                            Name = "部队二",
                            Index = 5,
                            SubOptions =
                            [
                                new MaaInterface.MaaInterfaceSelectOption
                                {
                                    Name = "远征部队二成员名单",
                                    Data = new Dictionary<string, string?>
                                    {
                                        ["members"] = "五虎退"
                                    }
                                }
                            ]
                        }
                    ]
                }
            ]
        };

        Assert.Equal("五虎退", ExpeditionOptionResolver.FindTeamMembers(task, "部队二"));
    }

    private static Type GetBatchStateType()
    {
        var type = typeof(LogisticsRuntimeState).Assembly.GetType(
            "MFAAvalonia.Extensions.MaaFW.Custom.ExpeditionBatchState",
            throwOnError: false);

        Assert.NotNull(type);
        return type!;
    }

    private static JsonObject LoadExpeditionPipeline()
    {
        var path = FindRepositoryFile("assets", "resource", "base", "pipeline", "Expedition.json");
        return JsonNode.Parse(File.ReadAllText(path))!.AsObject();
    }

    private static string FindRepositoryFile(params string[] pathParts)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var path = Path.Combine([directory.FullName, .. pathParts]);
            if (Directory.Exists(Path.Combine(directory.FullName, ".git")))
                return path;
        }

        throw new DirectoryNotFoundException($"找不到仓库文件：{Path.Combine(pathParts)}");
    }
}
