using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

/// <summary>校验内番耕作满值跳过条件覆盖四个数值格，并使用宽金色范围。</summary>
public sealed class NaibanGrowthSkipPipelineTests
{
    private static readonly int[] GoldLower = [170, 145, 90];
    private static readonly int[] GoldUpper = [255, 252, 220];

    [Fact]
    public void 生存与侦察满值都应在上下两格任一为金色时通过()
    {
        var pipeline = ReadPipeline();

        AssertAttribute(pipeline, "E_NaibanSkipSurvivalFull",
            [746, 428, 55, 14],
            [746, 523, 55, 15]);
        AssertAttribute(pipeline, "E_NaibanSkipScoutingFull",
            [803, 428, 58, 14],
            [803, 523, 58, 15]);
    }

    [Fact]
    public void 跳过条件只提供任一生存满和任一侦察满()
    {
        var interfaceRoot = ReadInterface();
        var cases = interfaceRoot["option"]!["内番耕作加成跳过条件"]!["cases"]!.AsArray();

        Assert.Equal(2, cases.Count);
        Assert.Equal("任一生存满", cases[0]!["label"]!.GetValue<string>());
        Assert.Equal("任一侦察满", cases[1]!["label"]!.GetValue<string>());
    }

    private static void AssertAttribute(JsonObject pipeline, string nodeName, int[] upperRoi, int[] lowerRoi)
    {
        var recognition = pipeline[nodeName]!["recognition"]!.AsObject();
        Assert.Equal("Or", recognition["type"]!.GetValue<string>());

        var matches = GetColorMatches(recognition).ToArray();
        Assert.Equal(2, matches.Length);
        Assert.Equal(upperRoi, ReadIntArray(matches[0]["param"]!["roi"]));
        Assert.Equal(lowerRoi, ReadIntArray(matches[1]["param"]!["roi"]));
        Assert.All(matches, AssertGoldColorMatch);
    }

    private static void AssertGoldColorMatch(JsonObject match)
    {
        var parameters = match["param"]!.AsObject();
        Assert.Equal(GoldLower, ReadIntArray(parameters["lower"]));
        Assert.Equal(GoldUpper, ReadIntArray(parameters["upper"]));
        Assert.Equal(360, parameters["count"]!.GetValue<int>());
    }

    private static IEnumerable<JsonObject> GetColorMatches(JsonObject recognition)
    {
        var groups = recognition["type"]!.GetValue<string>() switch
        {
            "And" => recognition["param"]!["all_of"]!.AsArray(),
            "Or" => recognition["param"]!["any_of"]!.AsArray(),
            _ => throw new InvalidOperationException("满值识别必须使用逻辑组合。")
        };

        foreach (var group in groups.OfType<JsonObject>())
        {
            var itemRecognition = group["recognition"]!.AsObject();
            Assert.Equal("ColorMatch", itemRecognition["type"]!.GetValue<string>());
            yield return itemRecognition;
        }
    }

    private static int[] ReadIntArray(JsonNode? value) =>
        value!.AsArray().Select(item => item!.GetValue<int>()).ToArray();

    private static JsonObject ReadPipeline()
    {
        var path = Path.Combine(FindRepositoryRoot(), "assets", "resource", "base", "pipeline", "Expedition.json");
        return JsonNode.Parse(File.ReadAllText(path))!.AsObject();
    }

    private static JsonObject ReadInterface()
    {
        var path = Path.Combine(FindRepositoryRoot(), "assets", "interface.json");
        return JsonNode.Parse(File.ReadAllText(path))!.AsObject();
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
