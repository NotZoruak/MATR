using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public sealed class NaibanReportPipelineTests
{
    [Fact]
    public void 内番报告应使用自定义动作且颜色区域与数字标记分离()
    {
        var pipeline = JsonNode.Parse(File.ReadAllText(FindPipelinePath()))!.AsObject();
        var node = pipeline["IsInternalReport"]!.AsObject();
        var action = node["action"]!.AsObject();
        var parameters = action["custom_action_param"]!.AsObject();

        Assert.Equal("Custom", action["type"]!.GetValue<string>());
        Assert.Equal("NaibanReportLogAction", action["custom_action"]!.GetValue<string>());
        Assert.Equal(3, parameters["sections"]!.AsArray().Count);

        var freezes = node["pre_wait_freezes"]!.AsObject();
        Assert.Equal(500, freezes["time"]!.GetValue<int>());
        Assert.Equal([50, 445, 1171, 157], freezes["target"]!.AsArray()
            .Select(value => value!.GetValue<int>()).ToArray());

        var rows = parameters["sections"]!.AsArray()
            .SelectMany(section => section!["rows"]!.AsArray())
            .ToArray();
        Assert.Equal(6, rows.Length);

        foreach (var stat in rows.SelectMany(row => row!["stats"]!.AsArray()).OfType<JsonObject>())
        {
            var colorRoi = stat["color_roi"]!.AsArray().Select(value => value!.GetValue<int>()).ToArray();
            var markerRoi = stat["marker_roi"]!.AsArray().Select(value => value!.GetValue<int>()).ToArray();
            Assert.Equal(8, colorRoi[3]);
            Assert.True(colorRoi[1] + colorRoi[3] <= markerRoi[1]);
        }
    }

    private static string FindPipelinePath()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, ".git")))
                return Path.Combine(directory.FullName, "assets", "resource", "base", "pipeline", "Interruption.json");
        }

        throw new DirectoryNotFoundException("找不到 Interruption.json 所在的仓库根目录。");
    }
}
