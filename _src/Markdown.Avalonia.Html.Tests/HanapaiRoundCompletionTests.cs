using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class HanapaiRoundCompletionTests
{
    [Fact]
    public void 出阵成功或点击行军后应在再次识别到活动页时完成一圈()
    {
        var pipeline = ReadPipeline();
        var stateAnchor = pipeline["Hanapai"]!["anchor"]!["RoundInProgress"];

        Assert.NotNull(stateAnchor);
        Assert.Equal(string.Empty, stateAnchor!.GetValue<string>());

        foreach (var nodeName in new[] { "HP_IsMarching", "HP_SortieSuccessDone" })
        {
            var anchor = pipeline[nodeName]!["anchor"]!["RoundInProgress"];
            Assert.Equal("HP_RoundReturned", anchor!.GetValue<string>());
        }

        var hubNext = pipeline["HP_DetectWhereAmI"]!["next"]!.AsArray()
            .Select(item => item!.GetValue<string>())
            .ToList();
        var anchorIndex = hubNext.IndexOf("[Anchor]RoundInProgress");
        var eventPageIndex = hubNext.IndexOf("HP_IsEventPage");

        Assert.True(anchorIndex >= 0);
        Assert.True(eventPageIndex > anchorIndex);

        var returned = pipeline["HP_RoundReturned"]!;
        Assert.True(JsonNode.DeepEquals(
            pipeline["HP_IsEventPage"]!["recognition"],
            returned["recognition"]));
    }

    [Fact]
    public void 两个完成出口都应清除本轮状态并记录完成一圈()
    {
        var pipeline = ReadPipeline();

        foreach (var nodeName in new[] { "HP_RoundReturned", "HP_TerminateRound" })
        {
            var node = pipeline[nodeName]!;
            Assert.Equal(string.Empty, node["anchor"]!["RoundInProgress"]!.GetValue<string>());
            Assert.Equal(
                "[秘宝之里] 完成一圈",
                node["focus"]!["Node.Action.Succeeded"]!["content"]!.GetValue<string>());
        }

        Assert.Null(pipeline["HP_RoundReturned"]!["next"]);
        var specialDropNext = pipeline["HP_IsSpecialDrop2"]!["next"]!.AsArray()
            .Select(item => item!.GetValue<string>());
        Assert.Contains("HP_TerminateRound", specialDropNext);
    }

    private static JsonObject ReadPipeline()
    {
        var path = Path.Combine(
            FindRepositoryRoot(),
            "assets",
            "resource",
            "base",
            "pipeline",
            "Hanapai.json");
        return JsonNode.Parse(File.ReadAllText(path))!.AsObject();
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "assets", "interface.json")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("找不到 assets/interface.json 所在的仓库根目录。");
    }
}
