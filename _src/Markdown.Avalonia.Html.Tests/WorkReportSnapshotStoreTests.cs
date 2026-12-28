using MFAAvalonia.Models;
using MFAAvalonia.Services;
using System;
using System.IO;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class WorkReportSnapshotStoreTests
{
    [Theory]
    [InlineData("手动停止", 2, 1)]
    [InlineData("成功", 2, 3)]
    [InlineData("手动停止", 3, 3)]
    public void 旧快照仅在完整匹配时忽略手动停止前的逐圈片段(string status, int rounds, int expected)
    {
        var start = new DateTime(2026, 12, 26, 17, 0, 0, DateTimeKind.Utc);
        var snapshot = new WorkReportSnapshot
        {
            Segments =
            [
                new() { StartTime = start, EndTime = start.AddMinutes(6).AddSeconds(7), RoundCount = rounds, Status = status },
                new() { StartTime = start, EndTime = start.AddMinutes(3), RoundCount = 1 },
                new() { StartTime = start.AddMinutes(3), EndTime = start.AddMinutes(6), RoundCount = 1 },
            ],
        };

        var records = WorkReportSnapshotStore.ToRecords([snapshot]);

        Assert.Equal(expected, records.Count);
        Assert.Equal(status, records[0].Status);
        Assert.Equal(start.AddMinutes(6).AddSeconds(7), records[0].EndTime);
    }

    [Fact]
    public void 日报快照可独立保存并按任务时间去重()
    {
        var path = Path.Combine(Path.GetTempPath(), $"matr-report-{Guid.NewGuid():N}.json");
        var record = new WorkRecord
        {
            TaskName = "常驻作战",
            Entry = "Sortie",
            ConfigName = "Default",
            StartTime = new DateTime(2026, 12, 25, 8, 0, 0),
            EndTime = new DateTime(2026, 12, 25, 9, 0, 0),
            Status = "成功",
            HasStarted = true,
            RoundCount = 1,
            FailureReason = "测试失败原因",
        };
        record.ResourceGains["木炭"] = 20;

        try
        {
            WorkReportSnapshotStore.Upsert(path, [new WorkReportSnapshot
            {
                GameDay = new DateOnly(2026, 12, 25),
                SavedAt = DateTime.UtcNow,
                Segments = [SavedWorkRecordSegment.FromWorkRecord(record)],
            }]);

            record.RoundCount = 2;
            WorkReportSnapshotStore.Upsert(path, [new WorkReportSnapshot
            {
                GameDay = new DateOnly(2026, 12, 25),
                SavedAt = DateTime.UtcNow,
                Segments = [SavedWorkRecordSegment.FromWorkRecord(record)],
            }]);

            var snapshots = WorkReportSnapshotStore.Load(path);
            var loaded = Assert.Single(snapshots);
            var segment = Assert.Single(loaded.Segments);
            Assert.Equal(2, segment.RoundCount);
            Assert.Equal(20, segment.ResourceGains["木炭"]);
            var restored = Assert.Single(WorkReportSnapshotStore.ToRecords(snapshots));
            Assert.True(restored.HasStarted);
            Assert.Equal("测试失败原因", restored.FailureReason);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
