using MFAAvalonia.Extensions.MaaFW.Custom;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class HumanizationPipelineTests : IDisposable
{
    private readonly string _resourceDir;

    public HumanizationPipelineTests()
    {
        _resourceDir = Path.Combine(Path.GetTempPath(), $"humanization-tests-{Guid.NewGuid():N}");
        var pipelineDir = Path.Combine(_resourceDir, "pipeline");
        Directory.CreateDirectory(pipelineDir);
        File.WriteAllText(Path.Combine(pipelineDir, "Test.json"), """
            {
              "ClickWithTarget": {
                "action": { "type": "Click", "param": { "target": [100, 200, 30, 40] } }
              },
              "ClickNoTarget": {
                "action": { "type": "Click" }
              },
              "SwipeNode": {
                "action": { "type": "Swipe", "param": { "begin": [0, 0], "end": [10, 10] } }
              }
            }
            """);
    }

    public void Dispose()
    {
        if (Directory.Exists(_resourceDir))
            Directory.Delete(_resourceDir, recursive: true);
    }

    private (string Param, int Converted, string? Error) Apply(string param)
        => HumanizationPipeline.Apply(param, [_resourceDir]);

    [Fact]
    public void Apply_Click节点转换为Custom动作且custom_action直接位于action下()
    {
        var (param, converted, error) = Apply("{}");

        Assert.Null(error);
        Assert.Equal(2, converted);
        using var doc = JsonDocument.Parse(param);
        var action = doc.RootElement.GetProperty("ClickWithTarget").GetProperty("action");
        Assert.Equal("Custom", action.GetProperty("type").GetString());
        Assert.Equal("HumanClickAction", action.GetProperty("custom_action").GetString());
        Assert.False(action.TryGetProperty("param", out _));
        var target = action.GetProperty("custom_action_param").GetProperty("target");
        Assert.Equal([100, 200, 30, 40], target.EnumerateArray().Select(e => e.GetInt32()).ToArray());
        // 非 Click 节点不转换
        Assert.False(doc.RootElement.TryGetProperty("SwipeNode", out _));
    }

    [Fact]
    public void Apply_无target的Click转换后custom_action_param为空对象()
    {
        var (param, _, error) = Apply("{}");

        Assert.Null(error);
        using var doc = JsonDocument.Parse(param);
        var customParam = doc.RootElement.GetProperty("ClickNoTarget")
            .GetProperty("action").GetProperty("custom_action_param");
        Assert.Equal(JsonValueKind.Object, customParam.ValueKind);
        Assert.False(customParam.TryGetProperty("target", out _));
    }

    [Fact]
    public void Apply_选项target覆盖优先于pipeline中的target()
    {
        var (param, _, error) = Apply("""{"ClickWithTarget":{"target":[1,2,3,4]}}""");

        Assert.Null(error);
        using var doc = JsonDocument.Parse(param);
        var target = doc.RootElement.GetProperty("ClickWithTarget")
            .GetProperty("action").GetProperty("custom_action_param").GetProperty("target");
        Assert.Equal([1, 2, 3, 4], target.EnumerateArray().Select(e => e.GetInt32()).ToArray());
    }

    [Fact]
    public void Apply_选项action中的target覆盖优先()
    {
        var (param, _, error) = Apply(
            """{"ClickWithTarget":{"action":{"type":"Click","param":{"target":[5,6,7,8]}}}}""");

        Assert.Null(error);
        using var doc = JsonDocument.Parse(param);
        var target = doc.RootElement.GetProperty("ClickWithTarget")
            .GetProperty("action").GetProperty("custom_action_param").GetProperty("target");
        Assert.Equal([5, 6, 7, 8], target.EnumerateArray().Select(e => e.GetInt32()).ToArray());
    }

    [Fact]
    public void Apply_选项改掉动作的节点不转换()
    {
        var (param, converted, error) = Apply(
            """{"ClickWithTarget":{"action":{"type":"DoNothing"}}}""");

        Assert.Null(error);
        Assert.Equal(1, converted);
        using var doc = JsonDocument.Parse(param);
        var action = doc.RootElement.GetProperty("ClickWithTarget").GetProperty("action");
        Assert.Equal("DoNothing", action.GetProperty("type").GetString());
    }

    [Fact]
    public void Apply_数组形态参数以最后一层target为准且转换追加为最后一层()
    {
        var (param, converted, error) = Apply(
            """[{"ClickWithTarget":{"target":[1,1,1,1]}},{"ClickWithTarget":{"target":[9,9,9,9]}}]""");

        Assert.Null(error);
        Assert.Equal(2, converted);
        using var doc = JsonDocument.Parse(param);
        Assert.Equal(3, doc.RootElement.GetArrayLength());
        var target = doc.RootElement[2].GetProperty("ClickWithTarget")
            .GetProperty("action").GetProperty("custom_action_param").GetProperty("target");
        Assert.Equal([9, 9, 9, 9], target.EnumerateArray().Select(e => e.GetInt32()).ToArray());
    }

    [Fact]
    public void ApplyIfEnabled_关闭拟人化时原样返回参数()
    {
        const string original = """{"ClickWithTarget":{"target":[1,2,3,4]}}""";

        var (param, converted, error) = HumanizationPipeline.ApplyIfEnabled(
            original, [_resourceDir], enabled: false);

        Assert.Equal(original, param);
        Assert.Equal(0, converted);
        Assert.Null(error);
    }

    [Fact]
    public void ApplyIfEnabled_开启拟人化时执行转换()
    {
        var (param, converted, error) = HumanizationPipeline.ApplyIfEnabled(
            "{}", [_resourceDir], enabled: true);

        Assert.Null(error);
        Assert.Equal(2, converted);
        Assert.Contains("HumanClickAction", param);
    }
}
