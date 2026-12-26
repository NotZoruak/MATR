using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class TroopRecordButtonTemplateTests
{
    [Fact]
    public void 部队记录右侧入口按钮使用重命名后的模板()
    {
        var root = FindRepositoryRoot();
        var nodes = new Dictionary<string, string[]>
        {
            ["Expedition"] = ["E_OpenTeamRecord", "E_OpenTeamRecordForUse"],
            ["FormationConfig"] = ["FC_ClickTroopRecord"],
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
                    "templates/Common/troops/部队记录按钮.png",
                    param["template"]!.GetValue<string>());
                Assert.Equal(new[] { 1131, 124, 141, 50 }, Numbers(param["roi"]!));
                Assert.True(param["green_mask"]!.GetValue<bool>());
                Assert.Equal(
                    new[] { 0.95 },
                    param["threshold"]!.AsArray().Select(item => item!.GetValue<double>()).ToArray());
                Assert.Equal("Click", node["action"]!["type"]!.GetValue<string>());
            }
        }

        var pipelineDirectory = Path.Combine(root, "assets", "resource", "base", "pipeline");
        Assert.DoesNotContain(
            Directory.GetFiles(pipelineDirectory, "*.json"),
            path => File.ReadAllText(path).Contains("templates/Common/troops/部队记录.png", StringComparison.Ordinal));
        var buttonTemplate = Path.Combine(
            root, "assets", "resource", "base", "image", "templates", "Common", "troops", "部队记录按钮.png");
        Assert.True(File.Exists(buttonTemplate));
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(buttonTemplate)!, "部队记录.png")));
    }

    [Fact]
    public void 使用记录确认弹窗匹配绿色是按钮并直接点击()
    {
        var root = FindRepositoryRoot();
        var nodes = new Dictionary<string, string[]>
        {
            ["EquipSupply"] = ["ConfirmEquipmentSupply"],
            ["FormationConfig"] = ["FC_UseRecord_Step4", "FC_IsRecordSaveConfirm"],
            ["TacticalTraining"] = ["TT_ConfirmRecordUse"],
            ["TaskFlowerBrush"] = ["TF_UseRecord_Step4"],
            ["TaskHakusanRepair"] = ["THR_UseRecord_Step4"],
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
                    "templates/Common/troops/绿色是按钮_1.png",
                    param["template"]!.GetValue<string>());
                Assert.Equal(new[] { 751, 492, 66, 40 }, Numbers(param["roi"]!));
                Assert.False(param["green_mask"]!.GetValue<bool>());
                Assert.Equal(
                    new[] { 0.95 },
                    param["threshold"]!.AsArray().Select(item => item!.GetValue<double>()).ToArray());
                Assert.Equal("Click", node["action"]!["type"]!.GetValue<string>());
                Assert.Null(node["action"]!["param"]);
            }
        }

        var confirmTemplate = Path.Combine(
            root, "assets", "resource", "base", "image", "templates", "Common", "troops", "绿色是按钮_1.png");
        Assert.True(File.Exists(confirmTemplate));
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
                && expected == "部队记录")
            .Select(pair => pair.Key)
            .ToArray();
        Assert.Empty(remaining);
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
