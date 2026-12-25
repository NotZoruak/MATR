using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class NaibanOcrStrategyTests
{
    [Fact]
    public void 内番标题使用模板匹配且其余内番识别仅识别ROI()
    {
        var root = FindRepositoryRoot();
        var pipeline = ReadPipeline(root, "Expedition");
        foreach (var name in new[]
        {
            "E_NaibanVerifyTodayTable", "E_NaibanCheckFullHub",
            "E_NaibanRemoveAssignedHub", "E_NaibanVerifyTable"
        })
        {
            var recognition = pipeline[name]!["recognition"]!;
            Assert.Equal("TemplateMatch", recognition["type"]!.GetValue<string>());
            var param = recognition["param"]!;
            Assert.Equal(
                "templates/Expedition/internal_work/今日内番表页面.png",
                param["template"]!.GetValue<string>());
            Assert.Equal(new[] { 554, 7, 177, 42 }, Numbers(param["roi"]!));
            Assert.False(param["green_mask"]!.GetValue<bool>());
            Assert.Equal(
                new[] { 0.95 },
                param["threshold"]!.AsArray().Select(item => item!.GetValue<double>()).ToArray());
        }
        Assert.False(pipeline["E_NaibanVerifyTodayTable"]!["enabled"]!.GetValue<bool>());
        foreach (var name in new[] { "E_NaibanOpenFilter1", "E_NaibanOpenFilter2" })
        {
            var openFilter = pipeline[name]!["recognition"]!;
            Assert.Equal("OCR", openFilter["type"]!.GetValue<string>());
            Assert.Equal("筛选", openFilter["param"]!["expected"]!.GetValue<string>());
            Assert.Equal(new[] { 881, 81, 107, 28 }, Numbers(openFilter["param"]!["roi"]!));
            Assert.True(openFilter["param"]!["only_rec"]!.GetValue<bool>());
        }

        var remaining = pipeline.AsObject()
            .Where(pair => pair.Key.StartsWith("E_Naiban", StringComparison.Ordinal)
                && pair.Value is JsonObject node
                && node["recognition"] is JsonObject recognition
                && recognition["type"] is JsonValue typeValue
                && typeValue.TryGetValue<string>(out var type)
                && type == "OCR")
            .ToArray();
        Assert.Equal(16, remaining.Length);
        foreach (var pair in remaining)
        {
            var param = pair.Value!["recognition"]!["param"]!;
            Assert.True(param["only_rec"]!.GetValue<bool>(), pair.Key + " 应启用 only_rec");
        }

        var template = Path.Combine(
            root, "assets", "resource", "base", "image", "templates", "Expedition", "internal_work", "今日内番表页面.png");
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
