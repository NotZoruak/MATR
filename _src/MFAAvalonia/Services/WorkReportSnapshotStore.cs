using MFAAvalonia.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace MFAAvalonia.Services;

/// <summary>日报快照的本地存储。快照与原始日志及用户手动保存记录相互独立。</summary>
public static class WorkReportSnapshotStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public static List<WorkReportSnapshot> Load(string path)
    {
        try
        {
            if (!File.Exists(path))
                return [];
            return JsonSerializer.Deserialize<List<WorkReportSnapshot>>(
                File.ReadAllText(path), JsonOptions) ?? [];
        }
        catch
        {
            return [];
        }
    }

    /// <summary>按游戏日合并新片段，重复片段使用最新解析结果。</summary>
    public static void Upsert(string path, IEnumerable<WorkReportSnapshot> updates)
    {
        var snapshots = Load(path);
        foreach (var update in updates)
        {
            var snapshot = snapshots.FirstOrDefault(item => item.GameDay == update.GameDay);
            if (snapshot is null)
            {
                snapshots.Add(new WorkReportSnapshot
                {
                    GameDay = update.GameDay,
                    SavedAt = update.SavedAt,
                    Segments = update.Segments.ToList(),
                });
                continue;
            }

            var indexes = snapshot.Segments
                .Select((segment, index) => (segment, index))
                .ToDictionary(item => GetKey(item.segment), item => item.index);
            foreach (var segment in update.Segments)
            {
                var key = GetKey(segment);
                if (indexes.TryGetValue(key, out var index))
                    snapshot.Segments[index] = segment;
                else
                {
                    indexes[key] = snapshot.Segments.Count;
                    snapshot.Segments.Add(segment);
                }
            }
            snapshot.SavedAt = update.SavedAt;
        }

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(snapshots, JsonOptions));
        File.Move(temporary, path, true);
    }

    public static List<WorkRecord> ToRecords(IEnumerable<WorkReportSnapshot> snapshots)
    {
        var records = new List<WorkRecord>();
        foreach (var group in snapshots.SelectMany(snapshot => snapshot.Segments)
                     .GroupBy(s => (s.ConfigName, s.TaskName, s.Entry)))
        {
            WorkRecord? previous = null;
            var segments = group.OrderBy(s => s.StartTime).ThenByDescending(s => s.EndTime)
                .ThenByDescending(s => s.RunStartTime.HasValue).ToArray();
            for (var i = 0; i < segments.Length; i++)
            {
                var segment = segments[i];
                // 日志重新解析后，完整片段可能与旧版凌晨逐圈切出的片段并存。
                if (segment.RunStartTime is null && segment.RoundCount > 0 && previous?.RunStartTime is not null
                    && previous.EndTime >= segment.EndTime && previous.StartTime <= segment.StartTime)
                    continue;

                var record = segment.ToWorkRecord();
                // 旧快照没有启动时间，只关联凌晨首尾精确相接的完成回合。
                if (record.RunStartTime is null && previous?.EndTime == record.StartTime
                    && previous.RoundCount > 0 && previous.Status == "成功"
                    && record.StartTime.ToUniversalTime().AddHours(8).Hour < 5)
                    record.RunStartTime = previous.RunStartTime ?? previous.StartTime;
                records.Add(record);
                previous = record;
                if (segment.RunStartTime is null)
                    i += CountDuplicateLegacyParts(segments, i);
            }
        }
        return records;
    }

    // 旧版整段和逐圈片段都没有启动时间。仅在同起点、连续且圈数吻合时保留整段。
    private static int CountDuplicateLegacyParts(SavedWorkRecordSegment[] segments, int index)
    {
        var whole = segments[index];
        var nextStart = whole.StartTime;
        var remaining = whole.RoundCount;
        for (var i = index + 1; i < segments.Length; i++)
        {
            var part = segments[i];
            if (part.StartTime != nextStart || part.EndTime <= nextStart || part.EndTime > whole.EndTime
                || part.RunStartTime is not null || part.Status != "成功" || part.RoundCount <= 0
                || part.RoundCount > remaining)
                return 0;

            remaining -= part.RoundCount;
            nextStart = part.EndTime;
            // 手动停止可能晚于最后一圈，保留整段中的收尾时间和停止状态。
            if (remaining == 0)
                return nextStart == whole.EndTime || whole.Status == "手动停止" ? i - index : 0;
        }
        return 0;
    }

    private static (string TaskName, string Entry, string ConfigName, DateTime StartTime, DateTime EndTime) GetKey(
        SavedWorkRecordSegment segment) =>
        (segment.TaskName, segment.Entry, segment.ConfigName, segment.StartTime, segment.EndTime);
}
