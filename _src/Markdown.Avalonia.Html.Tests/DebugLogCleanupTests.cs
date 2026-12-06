using MFAAvalonia.Helper;
using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public sealed class DebugLogCleanupTests : IDisposable
{
    private readonly string _testRoot = Path.Combine(Path.GetTempPath(), "MATR-DebugLogCleanupTests");
    private readonly string _debugDirectory;

    public DebugLogCleanupTests()
    {
        _debugDirectory = Path.Combine(_testRoot, Guid.NewGuid().ToString("N"), "debug");
        Directory.CreateDirectory(_debugDirectory);
    }

    [Fact]
    public void 导出清理应保留正在写入的主日志并清除过期备份和截图()
    {
        var mainLog = WriteFile("maafw.log", "正在写入的主日志");
        var oldLog = WriteFile("maafw.bak.old.log");
        var oldImage = WriteFile(Path.Combine("on_error", "old.png"));
        var recentLog = WriteFile("maafw.bak.recent.log");
        var recentImage = WriteFile(Path.Combine("on_error", "recent.png"));
        var guiLog = WriteFile(Path.Combine("logs", "log-old.log"));
        foreach (var file in new[] {mainLog, oldLog, oldImage, guiLog})
            File.SetLastWriteTime(file, DateTime.Now.AddDays(-4));
        var mainWriteTime = File.GetLastWriteTimeUtc(mainLog);

        using var writer = new FileStream(mainLog, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
        AppPaths.CleanupOldDebugLogs(_debugDirectory, rotateMainLog: false);

        Assert.True(File.Exists(mainLog));
        using var reader = new StreamReader(new FileStream(mainLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
        Assert.Equal("正在写入的主日志", reader.ReadToEnd());
        Assert.Equal(mainWriteTime, File.GetLastWriteTimeUtc(mainLog));
        Assert.False(File.Exists(oldLog));
        Assert.False(File.Exists(oldImage));
        Assert.True(File.Exists(recentLog));
        Assert.True(File.Exists(recentImage));
        Assert.True(File.Exists(guiLog));
        Assert.Single(Directory.GetFiles(_debugDirectory, "maafw.bak.*.log"));
    }

    [Fact]
    public void 启动清理默认仍应轮转主日志()
    {
        var mainLog = WriteFile("maafw.log", "上一轮运行日志");

        AppPaths.CleanupOldDebugLogs(_debugDirectory);

        Assert.False(File.Exists(mainLog));
        var rotatedLog = Assert.Single(Directory.GetFiles(_debugDirectory, "maafw.bak.*.log"));
        Assert.Equal("上一轮运行日志", File.ReadAllText(rotatedLog));
    }

    [Theory]
    [InlineData(100, 0, 100)]
    [InlineData(101, 1, 60)]
    public void 容量超过高水位才按时间清理到低水位(int total, int deleted, int remaining)
    {
        var old = WriteFile("maafw.bak.old.log");
        using (var file = File.OpenWrite(old)) file.SetLength(total - 60);
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddHours(-2));
        var recent = WriteFile(Path.Combine("on_error", "recent.png"));
        using (var file = File.OpenWrite(recent)) file.SetLength(60);
        var result = DebugLogMaintenance.Cleanup(_debugDirectory, highWatermark: 100, lowWatermark: 60);
        Assert.Equal(deleted, result.DeletedFiles);
        Assert.Equal(remaining, result.RemainingBytes);
        Assert.True(File.Exists(recent));
    }

    [Fact]
    public void 无法回落时保留活动日志过渡日志和业务文件并报告剩余容量()
    {
        foreach (var name in new[] { "maafw.log", "rotate_123/maafw.log", "config/personal.png", "logs/log-old.log" })
        {
            var file = WriteFile(name);
            using (var stream = File.OpenWrite(file)) stream.SetLength(100);
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-5));
        }
        var result = DebugLogMaintenance.Cleanup(_debugDirectory, highWatermark: 100, lowWatermark: 60);
        Assert.Equal(0, result.DeletedFiles);
        Assert.Equal(400, result.RemainingBytes);
        Assert.Equal(4, Directory.GetFiles(_debugDirectory, "*", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public void 取消维护不会删除文件()
    {
        var old = WriteFile("maafw.bak.old.log");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-5));
        using var cancellation = new System.Threading.CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => DebugLogMaintenance.Cleanup(_debugDirectory, cancellationToken: cancellation.Token));
        Assert.True(File.Exists(old));
    }

    [Fact]
    public void 文件占用失败后继续清理其他文件()
    {
        if (!OperatingSystem.IsWindows()) return;
        var locked = WriteFile("maafw.bak.locked.log");
        var other = WriteFile("maafw.bak.other.log");
        File.SetLastWriteTimeUtc(locked, DateTime.UtcNow.AddDays(-5));
        File.SetLastWriteTimeUtc(other, DateTime.UtcNow.AddDays(-5));
        using var stream = new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var result = DebugLogMaintenance.Cleanup(_debugDirectory);
        Assert.Equal(1, result.FailedFiles);
        Assert.Equal(1, result.DeletedFiles);
        Assert.True(File.Exists(locked));
        Assert.False(File.Exists(other));
    }

    private string WriteFile(string relativePath, string content = "测试日志")
    {
        var path = Path.Combine(_debugDirectory, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    public void Dispose()
    {
        var target = Path.GetFullPath(Path.GetDirectoryName(_debugDirectory)!);
        var prefix = Path.GetFullPath(_testRoot) + Path.DirectorySeparatorChar;
        if (!target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("测试清理目录超出预期范围");
        Directory.Delete(target, true);
    }
}
