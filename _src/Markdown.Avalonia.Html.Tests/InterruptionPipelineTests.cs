using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class InterruptionPipelineTests
{
    [Fact]
    public void 通用中断处理文件提供无前缀的JumpBack接口()
    {
        var pipelinePath = FindPipelinePath();
        var pipeline = JsonNode.Parse(File.ReadAllText(pipelinePath))!.AsObject();
        var expectedNodes = new[]
        {
            "IsAnnouncementPopup",
            "IsConfirmPopup",
            "IsTrainingLetter",
            "IsLoginReward",
            "LoginRewardClick",
            "IsExpeditionReturn_Exp",
            "IsExpeditionReturn_Title",
            "IsBattleResult_Exp",
            "IsBattleResult_Title",
            "IsAdvertisementPopup",
            "IsGameIcon",
            "IsLoginButton",
            "IsGameUpdatePopup",
            "IsInGameUpdatePopup",
            "IsInSortie",
            "IsInMenu",
            "IsInternalReport",
            "IsFatigueRecoveryPage",
            "IsTrainingApplication",
            "ClickTrainingApplication",
            "CancelTrainingApplication",
            "IsNetworkRequestTimeout",
            "IsConnectionInterrupted",
            "IsServerMaintenance",
            "IsOtherDeviceLogin",
            "IsOtherEventPage",
            "IsServerSelection",
            "IsSettlementPrompt",
            "IsSystemErrorFeedback",
            "IsTeamStatusPanel",
            "FallbackWait"
        };

        Assert.Equal(expectedNodes.OrderBy(name => name), pipeline.Select(pair => pair.Key).OrderBy(name => name));
        var underscoredNodes = new[]
        {
            "IsExpeditionReturn_Exp",
            "IsExpeditionReturn_Title",
            "IsBattleResult_Exp",
            "IsBattleResult_Title"
        };
        Assert.DoesNotContain(
            pipeline.Select(pair => pair.Key),
            name => name.Contains('_', StringComparison.Ordinal) && !underscoredNodes.Contains(name));

        Assert.Equal(200, pipeline["IsAnnouncementPopup"]!["post_wait_freezes"]!["time"]!.GetValue<int>());
        Assert.Equal("LoginRewardClick", pipeline["IsLoginReward"]!["next"]![0]!.GetValue<string>());
        Assert.Equal(2, pipeline["LoginRewardClick"]!["repeat"]!.GetValue<int>());
        Assert.Null(pipeline["LoginRewardClick"]!["next"]);

        Assert.Equal("远征结果", pipeline["IsExpeditionReturn_Title"]!["recognition"]!["param"]!["expected"]!.GetValue<string>());
        Assert.Equal("战斗结果", pipeline["IsBattleResult_Title"]!["recognition"]!["param"]!["expected"]!.GetValue<string>());
        Assert.All(underscoredNodes, name => Assert.Null(pipeline[name]!["next"]));

        Assert.Equal("Common/合战场选中.png", pipeline["IsInSortie"]!["recognition"]!["param"]!["template"]!.GetValue<string>());
        Assert.Equal(8, pipeline["IsInSortie"]!["action"]!["param"]!["target"]![0]!.GetValue<int>());
        Assert.Null(pipeline["IsInSortie"]!["next"]);

        Assert.Equal("ClickTrainingApplication", pipeline["IsTrainingApplication"]!["next"]![0]!.GetValue<string>());
        Assert.Equal("CancelTrainingApplication", pipeline["ClickTrainingApplication"]!["next"]![0]!.GetValue<string>());
        Assert.Equal("[Anchor]Hub", pipeline["CancelTrainingApplication"]!["next"]![0]!.GetValue<string>());

        var maintenanceParam = pipeline["IsServerMaintenance"]!["recognition"]!["param"]!;
        Assert.Equal("OCR", pipeline["IsServerMaintenance"]!["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal(480, maintenanceParam["roi"]![0]!.GetValue<int>());
        Assert.Equal(285, maintenanceParam["roi"]![1]!.GetValue<int>());
        Assert.Equal("服务器开始维护", maintenanceParam["expected"]!.GetValue<string>());
        Assert.Equal("CompleteCurrentTaskAction", pipeline["IsServerMaintenance"]!["action"]!["custom_action"]!.GetValue<string>());
        Assert.True(pipeline["IsServerMaintenance"]!["action"]!["custom_action_param"]!["stop_queue"]!.GetValue<bool>());
        Assert.Null(pipeline["IsServerMaintenance"]!["next"]);

        Assert.Empty(pipeline["FallbackWait"]!.AsObject());
    }

    [Fact]
    public void 所有公共中断链都在连接中断后挂载服务器维护终止分支()
    {
        var interruptionPath = FindPipelinePath();
        var pipelineDirectory = Path.GetDirectoryName(interruptionPath)!;

        foreach (var path in Directory.EnumerateFiles(pipelineDirectory, "*.json"))
        {
            var pipeline = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            foreach (var (nodeName, node) in pipeline)
            {
                if (node?["next"] is not JsonArray next)
                    continue;

                var names = next.Select(item => item!.GetValue<string>()).ToArray();
                var connectionIndex = Array.IndexOf(names, "[JumpBack]IsConnectionInterrupted");
                if (connectionIndex < 0)
                    continue;

                Assert.True(connectionIndex + 1 < names.Length,
                    $"{Path.GetFileName(path)} / {nodeName} 的连接中断后缺少服务器维护分支");
                Assert.Equal("IsServerMaintenance", names[connectionIndex + 1]);
            }
        }
    }

    private static string FindPipelinePath()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var pipelinePath = Path.Combine(directory.FullName, "assets", "resource", "base", "pipeline", "Interruption.json");
            if (Directory.Exists(Path.Combine(directory.FullName, ".git")))
                return pipelinePath;
        }

        throw new DirectoryNotFoundException("找不到 Interruption.json 所在的仓库根目录。");
    }
}
