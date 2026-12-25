using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class SwordSelectionTemplateTests
{
    [Fact]
    public void 确认返回本丸弹窗使用公共模板()
    {
        var root = FindRepositoryRoot();
        var node = ReadPipeline(root, "EdoCastle")["EC_ConfirmReturnHome"]!;
        AssertTemplate(node, "templates/Common/interruption/确认返回本丸.png", [548, 295, 182, 56]);
        Assert.Equal("Click", node["action"]!["type"]!.GetValue<string>());
        Assert.Equal(new[] { 471, 449, 58, 39 }, Numbers(node["action"]!["param"]!["target"]!));
        Assert.Equal(new[] { "EC_RetreatTerminate" }, Strings(node["next"]!));
    }

    [Fact]
    public void 刀剑男士选择标题统一使用公共模板()
    {
        var root = FindRepositoryRoot();
        var nodes = new Dictionary<string, string[]>
        {
            ["FormationConfig"] =
            [
                "FC_LeaveSwordSelect", "FC_IsSwordSelect1", "FC_IsSwordSelect2", "FC_IsSwordSelect3",
                "FC_IsSwordSelect4", "FC_IsSwordSelect5", "FC_IsSwordSelect6"
            ],
            ["TaskHakusanRepair"] = ["THR_IsSwordSelect"],
        };
        foreach (var (file, names) in nodes)
        {
            var pipeline = ReadPipeline(root, file);
            foreach (var name in names)
                AssertTemplate(
                    pipeline[name]!,
                    "templates/Common/interruption/刀剑男士选择.png",
                    [530, 6, 224, 45]);
        }

        var formation = ReadPipeline(root, "FormationConfig");
        foreach (var name in Enumerable.Range(1, 6).Select(index => $"FC_FindSword{index}"))
            Assert.Equal("OCR", formation[name]!["recognition"]!["type"]!.GetValue<string>());
        var flower = ReadPipeline(root, "FlowerBrush");
        Assert.Equal("OCR", flower["FB_IsSwordSelect"]!["recognition"]!["type"]!.GetValue<string>());
        foreach (var name in new[] { "确认返回本丸.png", "刀剑男士选择.png" })
        {
            var template = Path.Combine(
                root, "assets", "resource", "base", "image", "templates", "Common", "interruption", name);
            Assert.True(File.Exists(template));
        }
    }

    private static void AssertTemplate(JsonNode node, string template, int[] roi)
    {
        var recognition = node["recognition"]!;
        Assert.Equal("TemplateMatch", recognition["type"]!.GetValue<string>());
        var param = recognition["param"]!;
        Assert.Equal(template, param["template"]!.GetValue<string>());
        Assert.Equal(roi, Numbers(param["roi"]!));
        Assert.False(param["green_mask"]!.GetValue<bool>());
        Assert.Equal(new[] { 0.95 }, param["threshold"]!.AsArray().Select(item => item!.GetValue<double>()).ToArray());
    }

    private static int[] Numbers(JsonNode node) => node.AsArray().Select(value => value!.GetValue<int>()).ToArray();
    private static string[] Strings(JsonNode node) => node.AsArray().Select(value => value!.GetValue<string>()).ToArray();

    private static JsonNode ReadPipeline(string root, string file) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(root, "assets", "resource", "base", "pipeline", file + ".json")))!;

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "assets", "interface.json"))) return directory.FullName;
        throw new DirectoryNotFoundException("找不到项目资源目录。");
    }
}
