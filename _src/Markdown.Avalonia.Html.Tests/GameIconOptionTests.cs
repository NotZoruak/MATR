using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class GameIconOptionTests
{
    [Fact]
    public void 识别游戏图标是默认开启且关闭时禁用对应node()
    {
        var config = JsonNode.Parse(File.ReadAllText(FindInterfacePath()))!.AsObject();
        var globalOptions = config["global_option"]!.AsArray()
            .Select(option => option!.GetValue<string>())
            .ToArray();

        Assert.Contains("识别游戏图标", globalOptions);

        var definition = config["option"]!["识别游戏图标"]!.AsObject();
        Assert.Equal("switch", definition["type"]!.GetValue<string>());
        Assert.Equal("Yes", definition["default_case"]!.GetValue<string>());

        var disabledCase = definition["cases"]!.AsArray()
            .Single(@case => @case!["name"]!.GetValue<string>() == "No")!;
        Assert.False(disabledCase["pipeline_override"]!["IsGameIcon"]!["enabled"]!.GetValue<bool>());
    }

    private static string FindInterfacePath()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var interfacePath = Path.Combine(directory.FullName, "assets", "interface.json");
            if (Directory.Exists(Path.Combine(directory.FullName, ".git")))
                return interfacePath;
        }

        throw new DirectoryNotFoundException("找不到 interface.json 所在的仓库根目录。");
    }
}
