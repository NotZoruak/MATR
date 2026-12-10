using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class ResourcePointRewardTests
{
    private static readonly Lazy<Type> Parser = new(() =>
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "assets", "interface.json")))
            directory = directory.Parent;
        var source = File.ReadAllText(Path.Combine(directory!.FullName, "assets", "resource", "base", "custom", "ResourcePointLogAction.cs"));
        // 只编译同文件中的纯逻辑辅助类，直接测试实际资源源码。
        source = "using System; using System.Collections.Generic; using System.Text.RegularExpressions;\n" + source[source.IndexOf("internal static class ResourcePointRewardParser", StringComparison.Ordinal)..];
        var paths = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        var compilation = CSharpCompilation.Create("ResourceRewardTests", [CSharpSyntaxTree.ParseText(source)],
            paths.Select(path => MetadataReference.CreateFromFile(path)), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var output = new MemoryStream();
        var result = compilation.Emit(output);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        return Assembly.Load(output.ToArray()).GetType("ResourcePointRewardParser")!;
    });

    private static object Invoke(string method, params object[] args) => Parser.Value.GetMethod(method)!.Invoke(null, args)!;

    [Theory]
    [InlineData("获得木炭× 80")]
    [InlineData("获得木炭　×　80")]
    [InlineData("获得木炭×80")]
    public void 空格不影响奖励解析(string text) =>
        Assert.Equal(new[] { "木炭x80" }, (System.Collections.Generic.IReadOnlyList<string>)Invoke("Parse", text));

    [Fact]
    public void 多行奖励全部解析()
    {
        var parts = (System.Collections.Generic.IReadOnlyList<string>)Invoke(
            "Parse",
            "获得 木炭 × 15\n获得 天竺牡丹 × 1");

        Assert.Equal(new[] { "木炭x15", "天竺牡丹x1" }, parts);
    }

    [Theory]
    [InlineData("获得木炭×80", "获得木炭×8", false)]
    [InlineData("获得木炭×8", "获得木炭×80", true)]
    [InlineData("获得木炭×80", "获得木炭×90", false)]
    [InlineData("获得木炭×80", "获得木炭×", false)]
    [InlineData("获得木炭×", "获得木炭× 80", true)]
    public void 优先保留更完整的数量(string previous, string current, bool expected) =>
        Assert.Equal(expected, (bool)Invoke("IsMoreComplete", previous, current));

    [Theory]
    [InlineData(false, true, 0, 0)]
    [InlineData(false, false, 0, 1)]
    [InlineData(false, false, 1, 2)]
    [InlineData(true, false, 1, 0)]
    [InlineData(false, null, 1, 0)]
    public void 只有连续确认文字与模板均消失才结束(bool hasText, bool? hasTemplate, int previous, int expected) =>
        Assert.Equal(expected, (int)Invoke("CountAbsentFrames", hasText, hasTemplate!, previous));
}
