using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class TroopRecordTitleTemplateTests
{
    [Fact]
    public void 部队记录顶部页面标题统一使用公共模板()
    {
        var root = FindRepositoryRoot();
        var nodes = new Dictionary<string, string[]>
        {
            ["EquipSupply"] = ["LeaveTroopRecordSupply"],
            ["Expedition"] = ["E_IsInTeamRecordPage", "E_IsInTeamRecordPageForUse"],
            ["FormationConfig"] = ["FC_IsTroopRecordPage"],
            ["TacticalTraining"] = ["TT_IsRecordPage", "TT_LeaveRecordPage"],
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
                    "templates/Common/troops/部队记录页面.png",
                    param["template"]!.GetValue<string>());
                Assert.Equal(new[] { 577, 8, 130, 35 }, Numbers(param["roi"]!));
                Assert.True(param["green_mask"]!.GetValue<bool>());
                Assert.Equal(
                    new[] { 0.95 },
                    param["threshold"]!.AsArray().Select(item => item!.GetValue<double>()).ToArray());
            }
        }

        var template = Path.Combine(
            root, "assets", "resource", "base", "image", "templates", "Common", "troops", "部队记录页面.png");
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
