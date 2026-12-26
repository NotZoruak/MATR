using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class RecordConfirmTemplateTests
{
    [Fact]
    public void 记录确认页面统一使用公共模板并保留原点击目标()
    {
        var root = FindRepositoryRoot();
        var nodes = new Dictionary<string, (string Name, int[] Target)[]>
        {
            ["EquipSupply"] =
            [
                ("ConfirmRecordEquipmentShortage", [1106, 542, 38, 19]),
                ("ConfirmRecordShortageWithoutFallback", [776, 526, 56, 41])
            ],
            ["FormationConfig"] = [("FC_UseRecord_Step5", [1045, 524, 64, 43])],
            ["TacticalTraining"] = [("TT_RecordUnavailable", [776, 526, 56, 41])],
            ["TaskFlowerBrush"] = [("TF_UseRecord_Step5", [1049, 524, 52, 42])],
            ["TaskHakusanRepair"] = [("THR_UseRecord_Step5", [1049, 524, 52, 42])],
        };
        foreach (var (file, entries) in nodes)
        {
            var pipeline = ReadPipeline(root, file);
            foreach (var (name, target) in entries)
            {
                var node = pipeline[name]!;
                var recognition = node["recognition"]!;
                Assert.Equal("TemplateMatch", recognition["type"]!.GetValue<string>());
                var param = recognition["param"]!;
                Assert.Equal(
                    "templates/Common/troops/记录确认页面.png",
                    param["template"]!.GetValue<string>());
                Assert.Equal(new[] { 577, 35, 127, 39 }, Numbers(param["roi"]!));
                Assert.False(param["green_mask"]!.GetValue<bool>());
                Assert.Equal(
                    new[] { 0.95 },
                    param["threshold"]!.AsArray().Select(item => item!.GetValue<double>()).ToArray());
                Assert.Equal("Click", node["action"]!["type"]!.GetValue<string>());
                Assert.Equal(target, Numbers(node["action"]!["param"]!["target"]!));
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
                && expected == "记录确认")
            .Select(pair => pair.Key)
            .ToArray();
        Assert.Empty(remaining);
        var template = Path.Combine(
            root, "assets", "resource", "base", "image", "templates", "Common", "troops", "记录确认页面.png");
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
