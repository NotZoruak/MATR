using System;
using MFAAvalonia.Services;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class DailyTaskCompletionServiceTests
{
    [Theory]
    // 北京时间 12-15 04:59:59，仍属于 12-14 游戏日
    [InlineData(2026, 12, 14, 20, 59, 59, "2026-12-14")]
    // 北京时间 12-15 05:00:00，进入 12-15 游戏日
    [InlineData(2026, 12, 14, 21, 0, 0, "2026-12-15")]
    // 北京时间 12-15 06:50，加州冬令时为 12-14 14:50
    [InlineData(2026, 12, 14, 22, 50, 0, "2026-12-15")]
    // 北京时间 12-15 20:00，加州冬令时为 12-15 04:00，本地时间 5:00 前也不应退回前一天
    [InlineData(2026, 12, 15, 12, 0, 0, "2026-12-15")]
    public void 游戏日应按北京时间5点划分(int year, int month, int day, int hour, int minute, int second, string expected)
    {
        var utc = new DateTime(year, month, day, hour, minute, second, DateTimeKind.Utc);

        Assert.Equal(expected, DailyTaskCompletionService.GetGameDay(utc));
    }

    [Fact]
    public void 本机时间与对应的UTC时间应得到同一游戏日()
    {
        var utc = new DateTime(2026, 12, 14, 20, 11, 0, DateTimeKind.Utc);

        Assert.Equal(
            DailyTaskCompletionService.GetGameDay(utc),
            DailyTaskCompletionService.GetGameDay(utc.ToLocalTime()));
    }
}
