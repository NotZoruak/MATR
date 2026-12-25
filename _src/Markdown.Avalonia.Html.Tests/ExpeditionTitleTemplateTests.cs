using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class ExpeditionTitleTemplateTests
{
    [Fact]
    public void 远征目的地选择标题使用公共模板()
    {
        var root = FindRepositoryRoot();
        var nodes = new Dictionary<string, string[]>
        {
            ["Expedition"] = ["E_BatchVerifyScreen", "E_BatchConfirmDispatch", "E_LogDispatch"],
            ["FormationConfig"] =
            [
                "FC_ForceRecallIsExpeditionPage", "FC_ForceRecallClickEra1", "FC_ForceRecallClickEra2",
                "FC_ForceRecallClickEra3", "FC_ForceRecallClickEra4", "FC_ForceRecallClickEra5",
                "FC_ForceRecallNotFound", "FC_ForceRecallReturnToFormation"
            ],
        };
        foreach (var (file, names) in nodes)
        {
            var pipeline = ReadPipeline(root, file);
            foreach (var name in names)
            {
                var recognition = pipeline[name]!["recognition"]!;
                Assert.Equal("TemplateMatch", recognition["type"]!.GetValue<string>());
                var param = recognition["param"]!;
                Assert.Equal(
                    "templates/Expedition/expedition/远征目的地选择.png",
                    param["template"]!.GetValue<string>());
                Assert.Equal(new[] { 521, 62, 240, 37 }, Numbers(param["roi"]!));
                Assert.True(param["green_mask"]!.GetValue<bool>());
                Assert.Equal(
                    new[] { 0.95 },
                    param["threshold"]!.AsArray().Select(item => item!.GetValue<double>()).ToArray());
            }
        }

        var expedition = ReadPipeline(root, "Expedition");
        Assert.Equal(
            "DispatchLogAction",
            expedition["E_LogDispatch"]!["action"]!["custom_action"]!.GetValue<string>());
        Assert.Equal(
            "log",
            expedition["E_LogDispatch"]!["action"]!["custom_action_param"]!["mode"]!.GetValue<string>());
        var template = Path.Combine(
            root, "assets", "resource", "base", "image", "templates", "Expedition", "expedition", "远征目的地选择.png");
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
