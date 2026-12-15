using MFAAvalonia.Extensions.MaaFW.Custom;
using System;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class ExpeditionTimeTrackerTests
{
    [Fact]
    public void 无目标时返回负数以便按配置间隔等待()
    {
        var tracker = new ExpeditionReturnTracker();

        Assert.Equal(-1, tracker.GetRemainingSeconds());
    }

    [Fact]
    public void 已到期目标返回零秒()
    {
        var tracker = new ExpeditionReturnTracker();
        tracker.SetEarliestReturn(DateTime.Now.AddSeconds(-5));

        Assert.Equal(0, tracker.GetRemainingSeconds());

        tracker.Reset();
    }

    [Theory]
    [InlineData("(14:04:00", 50640)]
    [InlineData("14:04:00)", 50640)]
    [InlineData("(14:04:00)", 50640)]
    [InlineData("14:04:00", 50640)]
    [InlineData("（14：04：00", 50640)]
    [InlineData("14：04：00）", 50640)]
    [InlineData("00:00:00", null)]
    [InlineData("00：00：00", null)]
    public void 应从括号不完整或没有括号的内番时间中提取秒数(string text, int? expectedSeconds)
    {
        Assert.Equal(expectedSeconds, ExpeditionTimeTracker.ParseRemainingSeconds(text));
    }

    [Fact]
    public void 开启内番时应使用远征和内番中较早的完成时间()
    {
        var result = ExpeditionTimeTracker.GetEarliestRemainingSeconds([3600, 900, null], 1200, true, true);

        Assert.Equal(900, result);
    }

    [Fact]
    public void 未开启内番时应忽略内番剩余时间()
    {
        var result = ExpeditionTimeTracker.GetEarliestRemainingSeconds([3600, null], 1200, true, false);

        Assert.Equal(3600, result);
    }

    [Fact]
    public void 没有进行中远征时仍应使用已开启内番的剩余时间()
    {
        var result = ExpeditionTimeTracker.GetEarliestRemainingSeconds([null, null], 1200, false, true);

        Assert.Equal(1200, result);
    }

    [Fact]
    public void 关闭远征时不应把部队剩余时间纳入比较()
    {
        var result = ExpeditionTimeTracker.GetEarliestRemainingSeconds([900, 1200], 3600, false, true);

        Assert.Equal(3600, result);
    }

    [Fact]
    public void 远征和内番都关闭时不应返回剩余时间()
    {
        var result = ExpeditionTimeTracker.GetEarliestRemainingSeconds([900, 1200], 3600, false, false);

        Assert.Null(result);
    }

    [Theory]
    [InlineData("待机中", true)]
    [InlineData("空闲", true)]
    [InlineData("有队员需要修复", true)]
    [InlineData("远征中（01:29:43）", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void 应区分已识别的无活动状态与未识别文本(string? text, bool expected)
    {
        Assert.Equal(expected, ExpeditionTimeTracker.IsRecognizedInactiveStatus(text));
    }

    [Theory]
    [InlineData(0, 600, 600)]
    [InlineData(300, 600, 300)]
    [InlineData(900, 600, 600)]
    [InlineData(null, 600, 600)]
    public void 零秒或无目标时应回退刷新间隔(int? earliestSeconds, int configuredInterval, int expectedInterval)
    {
        Assert.Equal(expectedInterval, ExpeditionTimerAction.GetEffectiveIntervalSeconds(earliestSeconds, configuredInterval));
    }
}
