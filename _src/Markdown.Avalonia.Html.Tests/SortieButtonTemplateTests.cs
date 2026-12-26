using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class SortieButtonTemplateTests
{
    [Fact]
    public void 即刻出阵按钮统一使用公共模板()
    {
        var root = FindRepositoryRoot();
        var nodes = new Dictionary<string, string[]>
        {
            ["EdoCastle"] = ["EC_IsPreSortieConfirm"],
            ["Expedition"] = ["E_FlowerSortie"],
            ["FlowerBrush"] = ["FB_ClickSortieNow"],
            ["Hanapai"] = ["HP_IsPreSortieConfirm"],
            ["Harvest"] = ["HV_IsPreSortieConfirm"],
            ["Hyakki"] = ["HK_IsPreSortieConfirm"],
            ["HyakkiEnhance"] = ["HE_IsPreSortieConfirm"],
            ["RegimentBattle"] = ["RB_IsPreSortieConfirm"],
            ["Sortie"] = ["S_IsPreSortieConfirm"],
            ["TacticalTraining"] = ["TT_IsPreSortieConfirm"],
            ["TaskFlowerBrush"] = ["TF_ClickSortieNow"],
            ["TaskHakusanRepair"] = ["THR_IsBackAtTeamSelect", "THR_ClickSortieNow"],
            ["Underground"] = ["U_IsPreSortieConfirm"],
        };
        foreach (var (file, names) in nodes)
        {
            var pipeline = ReadPipeline(root, file);
            foreach (var name in names)
            {
                var node = pipeline[name]!;
                var recognition = node["recognition"]!;
                Assert.Equal("TemplateMatch", recognition["type"]!.GetValue<string>());
                var param = recognition["param"]!;
                Assert.Equal(
                    new[]
                    {
                        "templates/Common/battle/即刻出阵按钮_1.png",
                        "templates/Common/battle/即刻出阵按钮_2.png",
                    },
                    param["template"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray());
                Assert.Equal(new[] { 1151, 577, 104, 101 }, Numbers(param["roi"]!));
                Assert.False(param["green_mask"]!.GetValue<bool>());
                Assert.Equal(
                    new[] { 0.95 },
                    param["threshold"]!.AsArray().Select(item => item!.GetValue<double>()).ToArray());
                if (name == "THR_IsBackAtTeamSelect")
                    Assert.Null(node["action"]);
                else
                    Assert.Equal("Click", node["action"]!["type"]!.GetValue<string>());
            }
        }

        var pipelineDirectory = Path.Combine(root, "assets", "resource", "base", "pipeline");
        var remaining = Directory.GetFiles(pipelineDirectory, "*.json")
            .Select(path => JsonNode.Parse(File.ReadAllText(path))!.AsObject())
            .SelectMany(pipeline => pipeline)
            .Where(pair => pair.Value is JsonObject node
                && node["recognition"] is JsonObject recognition
                && recognition["type"] is JsonValue typeValue
                && typeValue.TryGetValue<string>(out var type)
                && type == "OCR"
                && recognition["param"]?["expected"] is JsonValue expectedValue
                && expectedValue.TryGetValue<string>(out var expected)
                && expected == "即刻")
            .Select(pair => pair.Key)
            .ToArray();
        Assert.Empty(remaining);
        var template = Path.Combine(
            root, "assets", "resource", "base", "image", "templates", "Common", "battle", "即刻出阵按钮_1.png");
        Assert.True(File.Exists(template));
    }

    private static int[] Numbers(JsonNode node) => node.AsArray().Select(value => value!.GetValue<int>()).ToArray();

    private static JsonNode ReadPipeline(string root, string file) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(root, "assets", "resource", "base", "pipeline", file + ".json")))!;

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "assets", "interface.json"))) return directory.FullName;
        throw new DirectoryNotFoundException("找不到项目资源目录。");
    }
}
