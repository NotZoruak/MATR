using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class ExpeditionEntryPipelineTests
{
    [Fact]
    public void 后勤入口在未知子页面应点击目录回本丸而不是一直等待()
    {
        var pipeline = JsonNode.Parse(File.ReadAllText(FindRepositoryFile("assets", "resource", "base", "pipeline", "Expedition.json")))!.AsObject();
        var next = pipeline["Expedition"]!["next"]!.AsArray().Select(item => item!.GetValue<string>()).ToList();

        Assert.Contains("E_ClickDirectoryTop", next);
        Assert.Equal("[JumpBack]FallbackWait", next[^1]);
        Assert.True(next.IndexOf("E_ClickDirectoryTop") < next.IndexOf("[JumpBack]FallbackWait"));
        // 本丸与已打开的目录菜单须先于通用的目录按钮判断
        Assert.True(next.IndexOf("E_CheckHomeBrightness") < next.IndexOf("E_ClickDirectoryTop"));
        Assert.True(next.IndexOf("E_IsMenuDirectory") < next.IndexOf("E_ClickDirectoryTop"));
    }

    private static string FindRepositoryFile(params string[] pathParts)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var path = Path.Combine([directory.FullName, .. pathParts]);
            if (Directory.Exists(Path.Combine(directory.FullName, ".git")))
                return path;
        }

        throw new DirectoryNotFoundException($"找不到仓库文件：{Path.Combine(pathParts)}");
    }
}
