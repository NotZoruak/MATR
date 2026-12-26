using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class ExpeditionTimerRoutingTests
{
    public static IEnumerable<object[]> SynchronizedOptionCases()
    {
        yield return ["RegimentBattle", "RB_同步后勤", "RB_IsTeamSelect", "RB_NavigateToActivity", new[] { "E_CheckTimerExpired", "SP_InitialFormation", "[JumpBack]SP_SelectTeam", "RB_CloseImmediateSortiePopup", "SP_DisableAutoMarch", "SP_EnableAutoMarch", "SP_ClickAutoMarchConfirm", "[JumpBack]SP_DragCaptain", "SP_FatigueCheck", "RB_IsPreSortieConfirm" }, new[] { "E_GoHome" }];
        yield return ["Hanapai", "HP_同步远征", "HP_IsTeamSelect", "HP_NavigateToActivity", new[] { "E_CheckTimerExpired", "SP_InitialFormation", "[JumpBack]SP_SelectTeam", "SP_DisableAutoMarch", "SP_EnableAutoMarch", "SP_ClickAutoMarchConfirm", "[JumpBack]SP_DragCaptain", "SP_FatigueCheck", "HP_IsPreSortieConfirm" }, new[] { "E_GoHome" }];
        yield return ["EdoCastle", "EC_同步后勤", "EC_IsTeamSelect", "EC_NavigateToActivity", new[] { "E_CheckTimerExpired", "SP_InitialFormation", "[JumpBack]SP_SelectTeam", "SP_DisableAutoMarch", "SP_EnableAutoMarch", "SP_ClickAutoMarchConfirm", "[JumpBack]SP_DragCaptain", "SP_FatigueCheck", "EC_IsPreSortieConfirm" }, new[] { "E_GoHome" }];
        yield return ["Sortie", "S_同步远征", "S_IsHome", "S_NavigateToSortie", new[] { "E_CheckTimerExpired", "S_NavigateToSortie" }, new[] { "E_CheckHomeBrightness", "E_GoHome" }];
        yield return ["Underground", "U_同步远征", "U_CheckRoundComplete", "U_NavigateToActivity", new[] { "E_CheckTimerExpired", "U_GoHomeAfterRound", "U_ContinueNextRound" }, new[] { "E_GoHome" }];
        yield return ["TacticalTraining", "TT_同步远征", "TT_IsTeamSelect", "TT_NavigateToActivity", new[] { "E_CheckTimerExpired", "SP_InitialFormation", "[JumpBack]SP_SelectTeam", "TT_CaptainHub", "TT_SortieSuccess", "TT_TryTeam1", "TT_RecordStrategyEntry" }, new[] { "E_GoHome" }];
        yield return ["Hyakki", "HK_同步远征", "HK_IsTeamSelect", "HK_NavigateToActivity", new[] { "E_CheckTimerExpired", "SP_InitialFormation", "[JumpBack]SP_SelectTeam", "SP_DisableAutoMarch", "SP_EnableAutoMarch", "SP_ClickAutoMarchConfirm", "[JumpBack]SP_DragCaptain", "SP_FatigueCheck", "HK_IsPreSortieConfirm" }, new[] { "E_GoHome" }];
        yield return ["HyakkiEnhance", "HE_同步远征", "HE_IsTeamSelect", "HE_NavigateToActivity", new[] { "E_CheckTimerExpired", "SP_InitialFormation", "[JumpBack]SP_SelectTeam", "SP_DisableAutoMarch", "SP_EnableAutoMarch", "SP_ClickAutoMarchConfirm", "[JumpBack]SP_DragCaptain", "SP_FatigueCheck", "HE_IsPreSortieConfirm" }, new[] { "E_GoHome" }];
    }

    [Theory]
    [MemberData(nameof(SynchronizedOptionCases))]
    public void 战斗同步选中时启用计时检查并覆盖忙碌路由(string entry, string optionName, string checkSourceName, string timerNext, string[] sourceNext, string[] expirationNext)
    {
        var root = ReadInterface();
        var overrides = ReadEmptyCase(root, optionName)["pipeline_override"]!.AsObject();
        var timer = overrides["E_CheckTimerExpired"]!.AsObject();
        var busy = overrides["E_AllTeamsBusy"]!.AsObject();

        Assert.True(timer["enabled"]!.GetValue<bool>());
        Assert.Equal("DoNothing", busy["action"]!.GetValue<string>());
        Assert.Equal(["E_TimerStart"], ReadStringArray(busy["next"]));
        Assert.Equal([timerNext], ReadStringArray(overrides["E_TimerStart"]!["next"]));
        Assert.Equal(expirationNext, ReadStringArray(timer["next"]));
        Assert.Null(timer["on_error"]);

        var taskPipeline = ReadPipeline(entry);
        var source = taskPipeline[checkSourceName]!.AsObject();
        Assert.Equal(sourceNext, ReadStringArray(source["next"]));
        Assert.Null(overrides[checkSourceName]?["next"]);
    }

    [Theory]
    [InlineData("Underground", "U")]
    [InlineData("RegimentBattle", "RB")]
    [InlineData("Hanapai", "HP")]
    [InlineData("HyakkiEnhance", "HE")]
    [InlineData("Hyakki", "HK")]
    [InlineData("EdoCastle", "EC")]
    [InlineData("TacticalTraining", "TT")]
    public void 进入选队页先检查后勤再按需选队(string entry, string prefix)
    {
        var pipeline = ReadPipeline(entry);
        var pageName = prefix + "_IsTeamSelect";
        var page = pipeline[pageName]!;
        Assert.Equal("TemplateMatch", page["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal(
            "templates/Common/troops/部队选择.png",
            page["recognition"]!["param"]!["template"]!.GetValue<string>());
        Assert.Equal(
            new[] { 561, 1, 160, 49 },
            page["recognition"]!["param"]!["roi"]!.AsArray().Select(item => item!.GetValue<int>()));
        Assert.Null(page["action"]);
        var candidates = ReadStringArray(page["next"]);
        Assert.Equal("E_CheckTimerExpired", candidates[0]);
        Assert.Single(candidates, name => name == "E_CheckTimerExpired");
        Assert.Equal("SP_InitialFormation", candidates[1]);
        Assert.Equal("[JumpBack]SP_SelectTeam", candidates[2]);
        Assert.DoesNotContain("AC_SupplyEquipment", candidates);
        Assert.DoesNotContain("AC_StopOnEquipmentPopup", candidates);
        Assert.Equal(prefix + "_DetectWhereAmI", page["on_error"]![0]!.GetValue<string>());
        var options = ReadInterface()["option"]!;
        foreach (var selection in new[] { prefix + "_选择部队", "A_选择部队" })
        {
            var cases = options[selection]!["cases"]!.AsArray();
            Assert.Equal(5, cases.Count);
            for (var team = 0; team < cases.Count; team++)
            {
                var overrides = cases[team]!["pipeline_override"]!;
                var reference = options["S_选择部队"]!["cases"]![team]!["pipeline_override"]!["SP_SelectTeam"]!;
                Assert.Null(overrides[pageName]);
                Assert.True(JsonNode.DeepEquals(reference, overrides["SP_SelectTeam"]));
            }
        }
    }

    [Fact]
    public void 未选中同步时保留基础计时关闭和忙碌点击行为()
    {
        var pipeline = ReadPipeline("Expedition");
        var timer = pipeline["E_CheckTimerExpired"]!.AsObject();
        var busy = pipeline["E_AllTeamsBusy"]!.AsObject();

        Assert.False(timer["enabled"]!.GetValue<bool>());
        Assert.Equal("Custom", timer["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal("ExpeditionTimerRecognition", timer["recognition"]!["param"]!["custom_recognition"]!.GetValue<string>());
        Assert.Null(timer["action"]);
        Assert.Equal("Click", busy["action"]!["type"]!.GetValue<string>());
        Assert.Equal(["E_StandaloneFinishHub", "E_GoHome"], ReadStringArray(busy["next"]));
        Assert.Null(timer["on_error"]);
    }

    [Fact]
    public void 活动同步合并后才覆盖忙碌路由且活动分支只保留各自后续路由()
    {
        var root = ReadInterface();
        var activity = ReadEmptyCase(root, "A_同步后勤")["pipeline_override"]!.AsObject();
        var busy = activity["E_AllTeamsBusy"]!.AsObject();

        Assert.Equal("DoNothing", busy["action"]!.GetValue<string>());
        Assert.Equal(["E_TimerStart"], ReadStringArray(busy["next"]));
        Assert.True(activity["E_CheckTimerExpired"]!["enabled"]!.GetValue<bool>());

        var activityBranchCount = 0;
        foreach (var item in root["option"]!["选择活动"]!["cases"]!.AsArray())
        {
            var overrideNodes = item!["pipeline_override"]!.AsObject();
            if (overrideNodes["E_TimerStart"] is null)
                continue;

            activityBranchCount++;
            Assert.Null(overrideNodes["E_AllTeamsBusy"]);
            Assert.NotNull(overrideNodes["E_TimerStart"]);
            Assert.NotNull(overrideNodes["E_CheckTimerExpired"]);
            Assert.Null(overrideNodes["E_CheckTimerExpired"]!["enabled"]);
            Assert.Equal(["E_GoHome"], ReadStringArray(overrideNodes["E_CheckTimerExpired"]!["next"]));
        }

        Assert.Equal(7, activityBranchCount);
    }

    [Fact]
    public void 日课同步保留显式点击重复和一次性跳过路由()
    {
        var overrides = ReadEmptyCase(ReadInterface(), "DT_同步后勤")["pipeline_override"]!.AsObject();
        var busy = overrides["E_AllTeamsBusy"]!.AsObject();

        Assert.Equal("Click", busy["action"]!["type"]!.GetValue<string>());
        Assert.Equal(2, busy["repeat"]!.GetValue<int>());
        Assert.Equal(["DT_SyncLogisticsSkipCurrentRun"], ReadStringArray(busy["next"]));
        Assert.Equal(["DT_WaitRefresh"], ReadStringArray(overrides["E_ClickBackToHome"]!["next"]));
        Assert.Null(overrides["E_TimerStart"]);
        Assert.Null(overrides["E_CheckTimerExpired"]);
    }

    [Fact]
    public void 独立后勤在任务覆盖中启用忙碌智能等待路由()
    {
        var root = ReadInterface();
        var logistics = root["task"]!.AsArray()
            .Select(item => item!.AsObject())
            .Single(item => item["entry"]!.GetValue<string>() == "Expedition");
        var overrideNodes = logistics["pipeline_override"]!.AsObject();

        Assert.Equal("DoNothing", overrideNodes["E_AllTeamsBusy"]!["action"]!.GetValue<string>());
        Assert.Equal(["E_TrackerOCR"], ReadStringArray(overrideNodes["E_AllTeamsBusy"]!["next"]));
        Assert.True(overrideNodes["E_TrackerOCR"]!["enabled"]!.GetValue<bool>());
        var pipeline = ReadPipeline("Expedition");
        Assert.False(pipeline["E_StandaloneWaitMenu"]!["enabled"]!.GetValue<bool>());
        Assert.Equal(["E_SmartWait"], ReadStringArray(pipeline["E_StandaloneWaitMenu"]!["next"]));
        Assert.Equal(["Expedition"], ReadStringArray(pipeline["E_SmartWait"]!["next"]));
    }

    private static JsonObject ReadInterface()
    {
        return JsonNode.Parse(File.ReadAllText(Path.Combine(FindRepositoryRoot(), "assets", "interface.json")))!.AsObject();
    }

    private static JsonObject ReadPipeline(string entry)
    {
        return JsonNode.Parse(File.ReadAllText(Path.Combine(FindRepositoryRoot(), "assets", "resource", "base", "pipeline", $"{entry}.json")))!.AsObject();
    }

    private static JsonObject ReadEmptyCase(JsonObject root, string optionName)
    {
        return root["option"]![optionName]!["cases"]!.AsArray()
            .Select(item => item!.AsObject())
            .Single(item => item["name"]!.GetValue<string>() == "");
    }

    private static string[] ReadStringArray(JsonNode? value)
    {
        return value!.AsArray().Select(item => item!.GetValue<string>()).ToArray();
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
