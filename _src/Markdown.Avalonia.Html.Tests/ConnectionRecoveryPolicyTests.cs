using System;
using MFAAvalonia.Helper;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public sealed class ConnectionRecoveryPolicyTests
{
    [Fact]
    public void 严格多开匹配只在有限时间内等待目标设备()
    {
        var gate = new StrictLaunchTargetGate(TimeSpan.FromSeconds(8));
        var start = new DateTimeOffset(2026, 12, 9, 21, 8, 26, TimeSpan.Zero);

        Assert.True(gate.ShouldWaitForPreferredTarget(false, start));
        Assert.True(gate.ShouldWaitForPreferredTarget(false, start.AddSeconds(5)));
        Assert.False(gate.ShouldWaitForPreferredTarget(false, start.AddSeconds(8)));
        Assert.False(gate.ShouldWaitForPreferredTarget(false, start.AddMinutes(1)));
    }

    [Fact]
    public void 匹配到严格目标后重新开始等待窗口()
    {
        var gate = new StrictLaunchTargetGate(TimeSpan.FromSeconds(8));
        var start = new DateTimeOffset(2026, 12, 9, 21, 8, 26, TimeSpan.Zero);

        Assert.True(gate.ShouldWaitForPreferredTarget(false, start));
        Assert.False(gate.ShouldWaitForPreferredTarget(true, start.AddSeconds(2)));
        Assert.True(gate.ShouldWaitForPreferredTarget(false, start.AddSeconds(10)));
    }

    [Theory]
    [InlineData("", "127.0.0.1:16384")]
    [InlineData("adb", "")]
    [InlineData(" ", "127.0.0.1:16384")]
    public void ADB控制器目标为空时不满足创建条件(string adbPath, string adbSerial)
    {
        Assert.False(AdbControllerTargetValidator.IsReady(adbPath, adbSerial, out var reason));
        Assert.False(string.IsNullOrWhiteSpace(reason));
    }

    [Fact]
    public void ADB控制器目标完整时满足创建条件()
    {
        Assert.True(AdbControllerTargetValidator.IsReady(
            "D:/Apps/MuMu/MuMuPlayer/nx_main/adb.exe",
            "127.0.0.1:16384",
            out var reason));
        Assert.Empty(reason);
    }

    [Fact]
    public void 连续截图失败在等待窗口内仍判定模拟器无响应()
    {
        var monitor = new TaskRecoveryMonitor();
        var start = new DateTimeOffset(2026, 12, 9, 20, 40, 48, TimeSpan.Zero);
        monitor.Start(TimeSpan.Zero);

        monitor.RecordScreencapResult(false, TimeSpan.FromSeconds(5));
        monitor.RecordScreencapResult(false, TimeSpan.FromSeconds(10));
        monitor.RecordScreencapResult(false, TimeSpan.FromSeconds(15));

        var reason = monitor.GetReason(
            TimeSpan.FromSeconds(15),
            TimeSpan.FromSeconds(180),
            enabled: true,
            waiting: true);

        Assert.NotNull(reason);
        Assert.StartsWith(TaskRecoveryMonitor.EmulatorUnresponsiveReasonPrefix, reason);
    }

    [Fact]
    public void 截图恢复成功后清除连续失败状态()
    {
        var monitor = new TaskRecoveryMonitor();
        monitor.Start(TimeSpan.Zero);
        monitor.RecordScreencapResult(false, TimeSpan.FromSeconds(5));
        monitor.RecordScreencapResult(false, TimeSpan.FromSeconds(10));
        monitor.RecordScreencapResult(true, TimeSpan.FromSeconds(15));
        monitor.RecordScreencapResult(false, TimeSpan.FromSeconds(20));

        var reason = monitor.GetReason(
            TimeSpan.FromSeconds(20),
            TimeSpan.FromSeconds(180),
            enabled: true,
            waiting: false);

        Assert.Null(reason);
    }
}
