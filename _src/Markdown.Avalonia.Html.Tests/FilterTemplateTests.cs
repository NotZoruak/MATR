using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class FilterTemplateTests
{
    [Fact]
    public void 筛选排序按钮与筛选页面统一使用公共模板()
    {
        var root = FindRepositoryRoot();
        var groups = new Dictionary<string, (string File, string[] Templates, int[] Roi, string[] Nodes)[]>
        {
            ["筛选排序按钮1"] =
            [
                ("FormationConfig", [
                    "templates/Common/filter/筛选排序按钮_1.png",
                    "templates/Common/filter/筛选排序按钮_筛选中.png"
                ], [808, 82, 106, 27],
                    Enumerable.Range(1, 6).Select(index => $"FC_IsFilter{index}").ToArray())
            ],
            ["筛选页面"] =
            [
                ("FormationConfig", ["templates/Common/filter/筛选页面.png"], [496, 66, 77, 37],
                    Enumerable.Range(1, 6).Select(index => $"FC_ConfirmFilter{index}").ToArray()),
                ("Expedition", ["templates/Common/filter/筛选页面.png"], [496, 66, 77, 37],
                    ["E_NaibanVerifyFilter1", "E_NaibanVerifyFilter2",
                     "E_NaibanClickAcquisitionOrder1", "E_NaibanClickAcquisitionOrder2"]),
                ("Disassemble", ["templates/Common/filter/筛选页面.png"], [487, 65, 91, 37],
                    ["D_CloseFilterPopup"]),
            ],
        };
        foreach (var group in groups.Values)
        {
            foreach (var (file, templates, roi, names) in group)
            {
                var pipeline = ReadPipeline(root, file);
                foreach (var name in names)
                {
                    var recognition = pipeline[name]!["recognition"]!;
                    Assert.Equal("TemplateMatch", recognition["type"]!.GetValue<string>());
                    var param = recognition["param"]!;
                    Assert.Equal(templates, Strings(param["template"]!));
                    Assert.Equal(roi, Numbers(param["roi"]!));
                    Assert.False(param["green_mask"]!.GetValue<bool>());
                    Assert.Equal(
                        Enumerable.Repeat(0.95, templates.Length).ToArray(),
                        param["threshold"]!.AsArray().Select(item => item!.GetValue<double>()).ToArray());
                }
            }
        }

        var expedition = ReadPipeline(root, "Expedition");
        Assert.Null(expedition["E_NaibanOpenFilter1"]!["action"]!["param"]);
        Assert.Null(expedition["E_NaibanVerifyFilter1"]!["action"]);
        Assert.Equal(
            new[] { 960, 291, 102, 27 },
            Numbers(expedition["E_NaibanClickAcquisitionOrder1"]!["action"]!["param"]!["target"]!));
        var formation = ReadPipeline(root, "FormationConfig");
        Assert.Null(formation["FC_IsFilter1"]!["action"]!["param"]);
        Assert.Null(formation["FC_ConfirmFilter1"]!["action"]);
        var disassemble = ReadPipeline(root, "Disassemble");
        Assert.Equal(
            new[] { 1158, 50, 12, 12 },
            Numbers(disassemble["D_CloseFilterPopup"]!["action"]!["param"]!["target"]!));

        foreach (var name in new[]
                 {
                     "筛选排序按钮_1.png", "筛选排序按钮_筛选中.png", "筛选页面.png"
                 })
        {
            var template = Path.Combine(root, "assets", "resource", "base", "image", "templates", "Common", "filter", name);
            Assert.True(File.Exists(template));
        }
    }

    private static int[] Numbers(JsonNode node) => node.AsArray().Select(value => value!.GetValue<int>()).ToArray();
    private static string[] Strings(JsonNode node) => node is JsonArray array
        ? array.Select(value => value!.GetValue<string>()).ToArray()
        : [node.GetValue<string>()];

    private static JsonNode ReadPipeline(string root, string file) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(root, "assets", "resource", "base", "pipeline", file + ".json")))!;

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "assets", "interface.json"))) return directory.FullName;
        throw new DirectoryNotFoundException("找不到项目资源目录。");
    }
}
