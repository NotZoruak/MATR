using System;
using System.Linq;
using MFAAvalonia.Services;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class WorkRecordDailySplitTests
{
    [Fact]
    public void 跨日任务在五点后首个完成回合处分成两条记录()
    {
        var start = new DateTime(2026, 12, 25, 8, 0, 0);
        var records = WorkRecordBuilder.Build([
            new LogEntry(start, "INF", "名称=[常驻作战] 入口=[Sortie]"),
            new LogEntry(start, "INF", "开始任务：常驻作战"),
            new LogEntry(start.AddHours(2), "INF", "[常驻作战] 出阵"),
            new LogEntry(start.AddHours(3), "INF", "[常驻作战] 完成一圈"),
            new LogEntry(new DateTime(2026, 12, 26, 5, 10, 0), "INF", "[常驻作战] 资源点获取 木炭x20"),
            new LogEntry(new DateTime(2026, 12, 26, 5, 20, 0), "INF", "[常驻作战] 完成一圈"),
            new LogEntry(new DateTime(2026, 12, 26, 6, 0, 0), "INF", "[常驻作战] 出阵"),
            new LogEntry(new DateTime(2026, 12, 26, 7, 0, 0), "INF", "[常驻作战] 完成一圈"),
            new LogEntry(new DateTime(2026, 12, 26, 8, 0, 0), "INF", "任务完成：常驻作战"),
        ]);

        Assert.Equal(2, records.Count);
        var first = records[0];
        var second = records[1];
        Assert.Equal(new DateTime(2026, 12, 25, 8, 0, 0), first.StartTime);
        Assert.Equal(new DateTime(2026, 12, 26, 5, 20, 0), first.EndTime);
        Assert.Equal(2, first.RoundCount);
        Assert.Equal(20, first.ResourceGains["木炭"]);
        Assert.Equal(new DateTime(2026, 12, 26, 5, 20, 0), second.StartTime);
        Assert.Equal(new DateTime(2026, 12, 26, 8, 0, 0), second.EndTime);
        Assert.Equal(1, second.RoundCount);
        Assert.Equal(1, second.SortieCount);
    }

    [Fact]
    public void 跨过五点但没有完成回合时不提前分段()
    {
        var start = new DateTime(2026, 12, 25, 8, 0, 0);
        var records = WorkRecordBuilder.Build([
            new LogEntry(start, "INF", "开始任务：常驻作战"),
            new LogEntry(new DateTime(2026, 12, 26, 6, 0, 0), "INF", "[常驻作战] 出阵"),
            new LogEntry(new DateTime(2026, 12, 26, 8, 0, 0), "INF", "任务完成：常驻作战"),
        ]);

        Assert.Single(records);
        Assert.Equal(start, records[0].StartTime);
        Assert.Equal(new DateTime(2026, 12, 26, 8, 0, 0), records[0].EndTime);
    }
}
