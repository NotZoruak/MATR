using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class DrillChallengeTemplateTests
{
    [Fact]
    public void 演练挑战按钮五个位置统一使用公共模板()
    {
        var root = FindRepositoryRoot();
        var pipeline = ReadPipeline(root, "DailyTask");
        var rows = new Dictionary<int, int[]>
        {
            [1] = [1116, 165, 143, 53],
            [2] = [1116, 276, 143, 53],
            [3] = [1116, 388, 143, 53],
            [4] = [1116, 499, 143, 53],
            [5] = [1116, 611, 143, 53],
        };
        foreach (var (row, roi) in rows)
        {
            foreach (var name in new[] { $"DT_DrillOpponent{row}", $"DT_DrillOpponentRetry{row}" })
            {
                var node = pipeline[name]!;
                var recognition = node["recognition"]!;
                Assert.Equal("TemplateMatch", recognition["type"]!.GetValue<string>());
                var param = recognition["param"]!;
                Assert.Equal(
                    "templates/DailyTask/drill/演练挑战.png",
                    param["template"]!.GetValue<string>());
                Assert.Equal(roi, Numbers(param["roi"]!));
                Assert.False(param["green_mask"]!.GetValue<bool>());
                Assert.Equal(
                    new[] { 0.95 },
                    param["threshold"]!.AsArray().Select(item => item!.GetValue<double>()).ToArray());
                Assert.Equal("Click", node["action"]!["type"]!.GetValue<string>());
                Assert.Null(node["action"]!["param"]);
            }
        }

        var remaining = pipeline.AsObject()
            .Where(pair => pair.Value is JsonObject node
                && node["recognition"] is JsonObject recognition
                && recognition["type"] is JsonValue typeValue
                && typeValue.TryGetValue<string>(out var type)
                && type == "OCR"
                && recognition["param"]?["expected"] is JsonValue expected
                && expected.TryGetValue<string>(out var text)
                && text == "挑战")
            .Select(pair => pair.Key)
            .ToArray();
        Assert.Empty(remaining);
        var template = Path.Combine(
            root, "assets", "resource", "base", "image", "templates", "DailyTask", "drill", "演练挑战.png");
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
