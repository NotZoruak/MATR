using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class FormationFallbackPipelineTests
{
    [Fact]
    public void 阵形选项只保留六种阵形且默认使用鱼鳞阵()
    {
        var options = ReadInterface()["option"]!.AsObject();
        foreach (var name in new[] { "S_选择阵形", "HV_选择阵形", "U_选择阵形", "DT_演练阵形" })
        {
            var option = options[name]!.AsObject();
            Assert.Equal("鱼鳞阵", option["default_case"]!.GetValue<string>());

            var cases = option["cases"]!.AsArray();
            Assert.Equal(6, cases.Count);
            Assert.Equal("鱼鳞阵", cases[0]!["name"]!.GetValue<string>());
            Assert.DoesNotContain(cases, item => item!["name"]!.GetValue<string>() == "不启用");
        }
    }

    [Fact]
    public void 公共阵形兜底点击第一项并重复确认()
    {
        var node = ReadPipeline("Interruption")["IsFormationSelect"]!;
        Assert.Equal("TemplateMatch", node["recognition"]!["type"]!.GetValue<string>());
        Assert.Equal("templates/Common/battle/formation_select.png", node["recognition"]!["param"]!["template"]!.GetValue<string>());
        Assert.Equal(new[] { 212, 234, 1, 1 }, node["action"]!["param"]!["target"]!.AsArray().Select(item => item!.GetValue<int>()));
        Assert.Equal(2, node["repeat"]!.GetValue<int>());
        Assert.Equal(500, node["repeat_delay"]!.GetValue<int>());
    }

    [Fact]
    public void 所有远征结果路由都挂载公共阵形兜底()
    {
        var found = 0;
        foreach (var path in Directory.GetFiles(PipelineDirectory(), "*.json"))
        {
            var pipeline = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            foreach (var node in pipeline.Select(item => item.Value))
            {
                if (node?["next"] is not JsonArray next) continue;
                var values = next.Select(item => item!.GetValue<string>()).ToArray();
                if (!values.Contains("[JumpBack]IsExpeditionReturn_Exp") &&
                    !values.Contains("[JumpBack]IsExpeditionReturn_Title")) continue;

                found++;
                Assert.Contains("[JumpBack]IsFormationSelect", values);
            }
        }

        Assert.True(found > 0);
    }

    private static JsonObject ReadInterface()
        => JsonNode.Parse(File.ReadAllText(FindRootFile("assets", "interface.json")))!.AsObject();

    private static JsonObject ReadPipeline(string name)
        => JsonNode.Parse(File.ReadAllText(Path.Combine(PipelineDirectory(), name + ".json")))!.AsObject();

    private static string PipelineDirectory()
        => Path.Combine(FindRootFile("assets"), "resource", "base", "pipeline");

    private static string FindRootFile(params string[] parts)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var path = Path.Combine(new[] { directory.FullName }.Concat(parts).ToArray());
            if (Directory.Exists(Path.Combine(directory.FullName, ".git")) || File.Exists(path))
                return path;
        }

        throw new DirectoryNotFoundException("找不到项目文件所在的仓库根目录。");
    }
}
