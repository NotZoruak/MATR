using System;
using System.Linq;
using MFAAvalonia.Services;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class WorkRecordInstanceIsolationTests
{
    [Fact]
    public void 同配置并发时来源不明的掉落不得猜给最近实例()
    {
        var start = new DateTime(2026, 12, 4, 10, 0, 0);
        var records = WorkRecordBuilder.Build([
            new LogEntry(start, "INF", "开始任务：合战场", "Default", "A"),
            new LogEntry(start.AddSeconds(1), "INF", "开始任务：合战场", "Default", "B"),
            new LogEntry(start.AddSeconds(2), "INF", "[合战场] 出阵", "Default", "A"),
            new LogEntry(start.AddSeconds(3), "INF", "[合战场] 出阵", "Default", "B"),
            new LogEntry(start.AddSeconds(4), "INF", "[合战场] 刀剑掉落 短刀 今剑", "Default"),
            new LogEntry(start.AddSeconds(5), "INF", "任务完成：合战场", "Default", "A"),
            new LogEntry(start.AddSeconds(6), "INF", "任务完成：合战场", "Default", "B"),
        ]);
        Assert.Equal(2, records.Count);
        Assert.All(records, record => Assert.Empty(record.SwordDrops));
    }

    [Fact]
    public void 同配置同名任务交错打点分别归属并独立收尾()
    {
        var lines = new[] {
            "[2026-12-04 10:00:00.000][INF] [cfg=Default][inst=一号机/A] 开始任务：合战场",
            "[2026-12-04 10:00:01.000][INF] [cfg=Default][inst=二号机/B] 开始任务：合战场",
            "[2026-12-04 10:00:02.000][INF] [cfg=Default][inst=二号机/B] [合战场] 出阵",
            "[2026-12-04 10:00:03.000][INF] [cfg=Default][inst=一号机/A] [合战场] 出阵",
            "[2026-12-04 10:00:04.000][INF] [cfg=Default][inst=二号机/B] [合战场] 刀剑掉落 短刀 今剑",
            "[2026-12-04 10:00:05.000][INF] [cfg=Default][inst=一号机/A] [合战场] 刀剑掉落 短刀 平野藤四郎",
            "[2026-12-04 10:00:06.000][INF] [cfg=Default][inst=二号机/B] 任务失败：合战场",
            "[2026-12-04 10:00:07.000][INF] [cfg=Default][inst=一号机/A] 任务完成：合战场",
        };
        var records = WorkRecordBuilder.Build(LogParser.ParseLines(lines));
        var first = Assert.Single(records, r => r.ConfigName == "A");
        var second = Assert.Single(records, r => r.ConfigName == "B");
        Assert.Equal("平野藤四郎", Assert.Single(first.SwordDrops).SwordName);
        Assert.Equal("今剑", Assert.Single(second.SwordDrops).SwordName);
        Assert.Equal("成功", first.Status);
        Assert.Equal("失败", second.Status);
    }

    [Fact]
    public void 单实例旧日志仍可补全归属()
    {
        var start = new DateTime(2026, 12, 4);
        var records = WorkRecordBuilder.Build([
            new LogEntry(start, "INF", "开始任务：合战场", "Default", "A"),
            new LogEntry(start.AddSeconds(1), "INF", "[合战场] 出阵", "Default"),
            new LogEntry(start.AddSeconds(2), "INF", "任务完成：合战场", "Default", "A"),
        ]);
        Assert.Equal("A", Assert.Single(records).ConfigName);
        Assert.Equal(1, records[0].SortieCount);
    }
}
