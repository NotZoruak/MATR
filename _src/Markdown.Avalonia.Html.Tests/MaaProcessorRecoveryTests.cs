using System;
using System.IO;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class MaaProcessorRecoveryTests
{
    [Fact]
    public void 自动恢复时旧执行器停止非成功不应阻断重连()
    {
        var source = File.ReadAllText(FindSourcePath());
        var recoveryStart = source.IndexOf("var stopping = Task.Run", StringComparison.Ordinal);
        var reconnect = source.IndexOf("await ReconnectAsync(token)", recoveryStart, StringComparison.Ordinal);

        Assert.True(recoveryStart >= 0);
        Assert.True(reconnect > recoveryStart);

        var block = source[recoveryStart..reconnect];
        Assert.Contains("旧任务执行器停止返回", block, StringComparison.Ordinal);
        Assert.DoesNotContain("卡死恢复时底层执行器未能停止", block, StringComparison.Ordinal);
        Assert.Contains("SetTasker();", block, StringComparison.Ordinal);
    }

    [Fact]
    public void 停止提前返回时必须恢复开始按钮()
    {
        var source = File.ReadAllText(FindSourcePath());
        var stopCheck = source.IndexOf("if (!ShouldProcessStop(finished))", StringComparison.Ordinal);
        var cancelOperations = source.IndexOf("CancelOperations();", stopCheck, StringComparison.Ordinal);

        Assert.True(stopCheck >= 0);
        Assert.True(cancelOperations > stopCheck);

        var block = source[stopCheck..cancelOperations];
        Assert.Contains("ToggleEnable = true", block, StringComparison.Ordinal);
    }

    private static string FindSourcePath()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var sourcePath = Path.Combine(directory.FullName, "_src", "MFAAvalonia", "Extensions", "MaaFW", "MaaProcessor.cs");
            if (Directory.Exists(Path.Combine(directory.FullName, ".git")))
                return sourcePath;
        }

        throw new DirectoryNotFoundException("找不到 MaaProcessor.cs 所在的仓库根目录。");
    }
}
