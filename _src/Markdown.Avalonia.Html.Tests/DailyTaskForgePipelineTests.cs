using System;
using System.IO;
using System.Text.Json.Nodes;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class DailyTaskForgePipelineTests
{
    [Theory]
    [InlineData("DT_ForgeAll50Check1")]
    [InlineData("DT_ForgeAll50Check2")]
    [InlineData("DT_ForgeAll50Check3")]
    [InlineData("DT_ForgeAll50Check4")]
    public void ALL50公式检查应使用高阈值模板匹配(string nodeName)
    {
        var pipeline = JsonNode.Parse(File.ReadAllText(FindRepositoryFile("assets", "resource", "base", "pipeline", "DailyTask.json")))!.AsObject();
        var param = pipeline[nodeName]!["recognition"]!["param"]!;

        // 资源转轮底色与分隔线相同，任意三位数在默认阈值 0.7 下都会命中（实测非 050 约 0.908）。
        var threshold = param["threshold"]!.AsArray();
        Assert.Single(threshold);
        Assert.True(threshold[0]!.GetValue<double>() >= 0.97);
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
