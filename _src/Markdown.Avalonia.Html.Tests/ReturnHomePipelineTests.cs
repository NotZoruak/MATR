using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class ReturnHomePipelineTests
{
    [Theory]
    [InlineData("GoHome", "G_LeaveTeamSwitch", "G_DetectWhereAmI")]
    [InlineData("WakeHome", "WH_LeaveTeamSwitch", "WH_MainHub")]
    public void 回本丸和唤醒本丸可点击左上离开部队交替(
        string file, string nodeName, string hubName)
    {
        var pipeline = JsonNode.Parse(File.ReadAllText(
            Path.Combine(FindRepositoryRoot(), "assets", "resource", "base", "pipeline", file + ".json")))!.AsObject();
        Assert.Contains(nodeName, pipeline[hubName]!["next"]!.AsArray()
            .Select(item => item!.GetValue<string>()));

        var node = pipeline[nodeName]!;
        Assert.Equal("TemplateMatch", node["recognition"]!["type"]!.GetValue<string>());
        var param = node["recognition"]!["param"]!;
        Assert.Equal("templates/Common/battle/leave_team_rotation.png", param["template"]!.GetValue<string>());
        Assert.Equal([19, 3, 31, 35], param["roi"]!.AsArray()
            .Select(item => item!.GetValue<int>()).ToArray());
        Assert.True(param["green_mask"]!.GetValue<bool>());
        Assert.Equal(0.97, param["threshold"]!.AsArray()
            .Select(item => item!.GetValue<double>()).Single());
        Assert.Equal("Click", node["action"]!["type"]!.GetValue<string>());
        Assert.Null(node["action"]!["param"]);
        Assert.Equal([hubName], node["next"]!.AsArray()
            .Select(item => item!.GetValue<string>()).ToArray());
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "assets", "interface.json")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("未找到项目根目录。");
    }
}
