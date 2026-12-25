using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class TeamSelectionPipelineTests
{
    public static IEnumerable<object[]> 普通选队入口()
    {
        yield return ["Harvest", "HV_IsTeamSelect", "HV_ConfirmTeam", "HV_选择部队"];
        yield return ["FlowerBrush", "FB_ClickTeam", "FB_ConfirmTeam", "FB_选择部队"];
        yield return ["DailyTask", "DT_DrillSelectTeam", "DT_DrillConfirmTeam", "DT_演练部队"];
        yield return ["TaskFlowerBrush", "TF_IsTeamSelect", "TF_ConfirmTeam", "S_选择部队"];
        yield return ["TaskHakusanRepair", "THR_IsTeamSelect", "THR_ConfirmTeam", "S_选择部队"];
    }

    [Theory]
    [MemberData(nameof(普通选队入口))]
    public void 未选中检测必须先于业务分支且跟随五队选项(string file, string click, string confirm, string option)
    {
        var pipeline = ReadPipeline(file);
        Assert.Equal(confirm, pipeline[click]!["next"]![0]!.GetValue<string>());
        var check = pipeline[confirm]!;
        Assert.Equal("ColorMatch", check["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal(new[] { click }, Strings(check["next"]!));
        var hub = file switch
        {
            "TaskFlowerBrush" => "TF_Hub",
            "TaskHakusanRepair" => "THR_Hub",
            _ => click.Split('_')[0] + "_DetectWhereAmI",
        };
        if (pipeline[click]!["recognition"] is null)
            Assert.Null(check["on_error"]);
        else
            Assert.Equal(new[] { hub }, Strings(check["on_error"]!));
        Assert.Equal(new[] { 165, 14, 14 }, Numbers(check["recognition"]!["param"]!["lower"]!));
        Assert.Equal(new[] { 185, 34, 34 }, Numbers(check["recognition"]!["param"]!["upper"]!));

        var cases = ReadInterface()["option"]![option]!["cases"]!.AsArray();
        for (var index = 0; index < 5; index++)
        {
            var roi = cases[index]!["pipeline_override"]![confirm]!["recognition"]!["param"]!["roi"]!;
            Assert.Equal(ExpectedRoi(index), Numbers(roi));
        }
    }

    [Theory]
    [InlineData("S")]
    [InlineData("A")]
    [InlineData("RB")]
    [InlineData("U")]
    [InlineData("HP")]
    [InlineData("HK")]
    [InlineData("HE")]
    [InlineData("EC")]
    [InlineData("TT")]
    public void 公共反向验证和点击使用同一队伍(string prefix)
    {
        var cases = ReadInterface()["option"]![prefix + "_选择部队"]!["cases"]!.AsArray();
        Assert.Equal(5, cases.Count);
        for (var index = 0; index < cases.Count; index++)
        {
            var selection = cases[index]!["pipeline_override"]!["SP_SelectTeam"]!;
            Assert.Equal(ExpectedRoi(index), Numbers(selection["recognition"]!["param"]!["roi"]!));
            Assert.Equal(Numbers(cases[index]!["pipeline_override"]!["TF_IsTeamSelect"]!["target"]!), Numbers(selection["target"]!));
        }
    }

    [Fact]
    public void 公共刷花和白山修刀验证应随所有调用方选队选项更新()
    {
        foreach (var option in ReadInterface()["option"]!.AsObject())
        {
            if (option.Value?["cases"] is not JsonArray cases) continue;
            for (var index = 0; index < cases.Count; index++)
            {
                if (cases[index]?["pipeline_override"] is not JsonObject overrides) continue;
                foreach (var (click, confirm) in new[] { ("TF_IsTeamSelect", "TF_ConfirmTeam"), ("THR_IsTeamSelect", "THR_ConfirmTeam") })
                {
                    if (!overrides.ContainsKey(click)) continue;
                    Assert.Equal(ExpectedRoi(index), Numbers(overrides[confirm]!["recognition"]!["param"]!["roi"]!));
                }
            }
        }
    }

    [Fact]
    public void 战术强化必须先确认当前尝试部队再决定是否尝试下一队()
    {
        var pipeline = ReadPipeline("TacticalTraining");
        for (var team = 1; team <= 5; team++)
        {
            var click = $"TT_TryTeam{team}";
            var confirm = $"TT_ConfirmTryTeam{team}";
            var next = Strings(pipeline[click]!["next"]!);
            Assert.Equal(confirm, next[0]);
            var businessNext = next.Skip(1).ToArray();
            // 兼容通过空操作路由进入队长判断的既有写法，验证只约束选队后的业务顺序。
            if (businessNext.Length == 1 && pipeline[businessNext[0]]!["recognition"] is null && pipeline[businessNext[0]]!["action"] is null)
                businessNext = Strings(pipeline[businessNext[0]]!["next"]!);
            Assert.Equal(new[] { "TT_CaptainHub", team < 5 ? $"TT_TryTeam{team + 1}" : "TT_AllTeamsExhausted" }, businessNext);
            Assert.Equal(new[] { click }, Strings(pipeline[confirm]!["next"]!));
            Assert.Null(pipeline[confirm]!["on_error"]);
            Assert.Equal(ExpectedRoi(team - 1), Numbers(pipeline[confirm]!["recognition"]!["param"]!["roi"]!));
        }
    }

    [Fact]
    public void 普通任务的直接选队入口应单击且坐标接近同一队伍位置()
    {
        var entries = new List<(string File, string Node, int Team)>
        {
            ("SortiePrepare", "SP_SelectTeam", 1),
            ("Harvest", "HV_IsTeamSelect", 1),
            ("FlowerBrush", "FB_ClickTeam", 1),
            ("FormationConfig", "FC_ClickTeam", 1),
            ("TaskFlowerBrush", "TF_IsTeamSelect", 1),
            ("TaskHakusanRepair", "THR_IsTeamSelect", 1),
            ("DailyTask", "DT_DrillSelectTeam", 1),
        };

        for (var team = 1; team <= 5; team++)
        {
            entries.Add(("TacticalTraining", $"TT_TryTeam{team}", team));
        }

        var expectedTargets = new[]
        {
            new[] { 154, 93 },
            new[] { 282, 94 },
            new[] { 398, 91 },
            new[] { 519, 89 },
            new[] { 635, 91 },
        };

        foreach (var (file, nodeName, team) in entries)
        {
            var node = ReadPipeline(file)[nodeName]!;
            Assert.Equal("Click", node["action"]!["type"]!.GetValue<string>());
            var target = Numbers(node["action"]!["param"]!["target"]!);
            Assert.InRange(target[0], expectedTargets[team - 1][0] - 10, expectedTargets[team - 1][0] + 10);
            Assert.InRange(target[1], expectedTargets[team - 1][1] - 10, expectedTargets[team - 1][1] + 10);
            Assert.Null(node["repeat"]);
            Assert.Null(node["repeat_delay"]);
        }
    }

    [Fact]
    public void 右下角部队选择按钮使用公共按钮模板()
    {
        foreach (var (file, name) in new[]
        {
            ("RegimentBattle", "RB_EnterEvent"),
            ("Underground", "U_EnterUnderground"),
        })
        {
            var node = ReadPipeline(file)[name]!;
            var recognition = node["recognition"]!;
            Assert.Equal("TemplateMatch", recognition["type"]!.GetValue<string>());
            var param = recognition["param"]!;
            Assert.Equal("templates/Common/troops/部队选择按钮.png", param["template"]!.GetValue<string>());
            Assert.Equal(new[] { 1138, 603, 128, 72 }, Numbers(param["roi"]!));
            Assert.False(param["green_mask"]!.GetValue<bool>());
            Assert.Equal(0.95, param["threshold"]![0]!.GetValue<double>());
            Assert.Equal("Click", node["action"]!["type"]!.GetValue<string>());
        }
    }

    [Fact]
    public void 所有选队选项覆盖应接近同一队伍点击位置()
    {
        var expectedTargets = new[]
        {
            new[] { 154, 93, 1, 1 },
            new[] { 282, 94, 1, 1 },
            new[] { 398, 91, 1, 1 },
            new[] { 519, 89, 1, 1 },
            new[] { 635, 91, 1, 1 },
        };

        foreach (var option in ReadInterface()["option"]!.AsObject())
        {
            if (!option.Key.EndsWith("选择部队", StringComparison.Ordinal) && option.Key != "DT_演练部队") continue;

            var cases = option.Value!["cases"]!.AsArray();
            Assert.Equal(expectedTargets.Length, cases.Count);

            for (var index = 0; index < cases.Count; index++)
            {
                var overrides = cases[index]!["pipeline_override"]!.AsObject();
                foreach (var (nodeName, node) in overrides)
                {
                    if (!nodeName.EndsWith("_IsTeamSelect", StringComparison.Ordinal) &&
                        !nodeName.EndsWith("_ClickTeam", StringComparison.Ordinal) &&
                        nodeName is not "SP_SelectTeam" and not "DT_DrillSelectTeam") continue;

                    var target = Numbers(node!["target"]!);
                    Assert.InRange(target[0], expectedTargets[index][0] - 10, expectedTargets[index][0] + 10);
                    Assert.InRange(target[1], expectedTargets[index][1] - 10, expectedTargets[index][1] + 10);
                }
            }
        }
    }

    [Fact]
    public void 自定编队兼容两种未选中颜色并先验证后判断远征状态()
    {
        var pipeline = ReadPipeline("FormationConfig");
        Assert.Equal(new[] { "FC_ConfirmTeam", "FC_IsTeamOnExpedition", "FC_SaveOnly", "FC_UseOnly", "FC_ClearFirst", "FC_IsTeamEmpty", "FC_DissolveTeam" }, Strings(pipeline["FC_ClickTeam"]!["next"]!));
        var check = pipeline["FC_ConfirmTeam"]!;
        Assert.Equal(new[] { "FC_ClickTeam" }, Strings(check["next"]!));
        Assert.Null(check["on_error"]);
        var colors = check["recognition"]!["param"]!;
        Assert.Equal(new[] { 201, 106, 0 }, Numbers(colors["lower"]![0]!));
        Assert.Equal(new[] { 221, 126, 18 }, Numbers(colors["upper"]![0]!));
        var sortie = ReadPipeline("SortiePrepare")["SP_SelectTeam"]!["recognition"]!["param"]!;
        foreach (var bound in new[] { "lower", "upper" })
            Assert.True(JsonNode.DeepEquals(sortie[bound], colors[bound]![1]));
    }

    [Fact]
    public void 自定编队从选队页就地开始并在使用或保存记录后留在原页()
    {
        var pipeline = ReadPipeline("FormationConfig");
        var start = pipeline["FC_IsTeamSelect"]!;
        Assert.Null(start["action"]);
        Assert.Equal(new[] { "FC_ClickTeam" }, Strings(start["next"]!));
        Assert.True(JsonNode.DeepEquals(start["next"], pipeline["FC_IsFormationOverview"]!["next"]));
        var templateSteps = Enumerable.Range(1, 6).Select(i => $"FC_ConfigureSwordSlot{i}")
            .Append("FC_OpenEquip");
        foreach (var name in templateSteps)
        {
            var recognition = pipeline[name]!["recognition"]!;
            Assert.Equal("TemplateMatch", recognition["type"]!.GetValue<string>());
            var param = recognition["param"]!;
            Assert.Equal(
                new[] { 561, 1, 160, 49 },
                param["roi"]!.AsArray().Select(item => item!.GetValue<int>()));
            Assert.Equal(
                new[]
                {
                    "templates/Common/troops/部队编成.png",
                    "templates/Common/troops/部队选择.png"
                },
                Strings(param["template"]!));
            Assert.Equal(
                new[] { 0.95, 0.95 },
                param["threshold"]!.AsArray().Select(item => item!.GetValue<double>()));
            Assert.False(param["green_mask"]!.GetValue<bool>());
        }
        var back = pipeline["FC_IsBackToFormation"]!["recognition"]!;
        Assert.Equal("OCR", back["type"]!.GetValue<string>());
        Assert.Equal(new[] { "部队编成", "部队选择" }, Strings(back["param"]!["expected"]!));
        var finish = pipeline["FC_FinishAtTeamSelect"]!;
        Assert.True(JsonNode.DeepEquals(start["recognition"], finish["recognition"]));
        Assert.Null(finish["action"]);
        Assert.Null(finish["next"]);
        foreach (var name in new[] { "FC_UseRecord_Step4", "FC_UseRecord_Step5", "FC_IsRecordSaveConfirm" })
        {
            var next = Strings(pipeline[name]!["next"]!);
            Assert.Contains("FC_FinishAtTeamSelect", next);
            Assert.Contains("FC_BackToHome", next);
        }
    }

    [Fact]
    public void 远征刷花的五个验证分支应返回刷花选队而非派遣流程()
    {
        var pipeline = ReadPipeline("Expedition");
        for (var team = 1; team <= 5; team++)
        {
            var check = pipeline[$"E_FlowerConfirmTeam{team}"]!;
            Assert.Equal(new[] { "E_FlowerTeamSelect" }, Strings(check["next"]!));
            Assert.Equal(new[] { "E_FlowerBattleHub" }, Strings(check["on_error"]!));
            Assert.Null(pipeline[$"E_ConfirmTeamBtn{team}"]);
            Assert.Equal(ExpectedRoi(team - 1), Numbers(check["recognition"]!["param"]!["roi"]!));
        }

        // 派遣改由批次选队与识别确认推进，刷花仍保留独立的五队验证分支。
        var selectTeam = pipeline["E_BatchSelectTeam"]!;
        Assert.Equal("ExpeditionBatchAction", selectTeam["action"]!["custom_action"]!.GetValue<string>());
        Assert.Equal("team", selectTeam["action"]!["custom_action_param"]!["stage"]!.GetValue<string>());
        Assert.Contains("E_BatchVerifyTeam", Strings(selectTeam["next"]!));
        var verifyTeam = pipeline["E_BatchVerifyTeam"]!;
        Assert.Equal("ExpeditionBatchRecognition", verifyTeam["recognition"]!["param"]!["custom_recognition"]!.GetValue<string>());
        Assert.Equal("team", verifyTeam["recognition"]!["param"]!["custom_recognition_param"]!["mode"]!.GetValue<string>());
        Assert.Equal(new[] { "E_BatchMarkTeam" }, Strings(verifyTeam["next"]!));
    }

    private static int[] ExpectedRoi(int index) => new[] { new[] { 89, 109, 1, 1 }, new[] { 210, 109, 1, 1 }, new[] { 332, 109, 1, 1 }, new[] { 453, 109, 1, 1 }, new[] { 576, 109, 1, 1 } }[index];
    private static int[] Numbers(JsonNode node) => node.AsArray().Select(value => value!.GetValue<int>()).ToArray();
    private static string[] Strings(JsonNode node) => node.AsArray().Select(value => value!.GetValue<string>()).ToArray();
    private static JsonNode ReadPipeline(string file) => JsonNode.Parse(File.ReadAllText(Path.Combine(Root(), "assets", "resource", "base", "pipeline", file + ".json")))!;
    private static JsonNode ReadInterface() => JsonNode.Parse(File.ReadAllText(Path.Combine(Root(), "assets", "interface.json")))!;

    private static string Root()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "assets", "interface.json"))) return directory.FullName;
        throw new DirectoryNotFoundException("找不到项目资源目录。");
    }
}
