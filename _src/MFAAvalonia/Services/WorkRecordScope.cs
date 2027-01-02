using MFAAvalonia.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace MFAAvalonia.Services;

/// <summary>按运行时本丸筛选。没有本丸标记的历史数据沿用实例绑定。</summary>
public sealed class WorkRecordScope(string id, Func<string, string> resolve)
{
    public string Id { get; } = id;

    private string Owner(string? recorded, string instance) =>
        !string.IsNullOrWhiteSpace(recorded) ? recorded :
        string.IsNullOrWhiteSpace(instance) ? "default" : resolve(instance);

    public bool Includes(WorkRecord record) => Owner(record.HonmaruId, record.ConfigName) == Id;

    public List<WorkReportSnapshot> FilterSnapshots(IEnumerable<WorkReportSnapshot> source) =>
        source.Select(day => new WorkReportSnapshot
        {
            GameDay = day.GameDay,
            SavedAt = day.SavedAt,
            Segments = day.Segments.Where(s => Owner(s.HonmaruId, s.ConfigName) == Id).ToList()
        }).Where(day => day.Segments.Count > 0).ToList();

    /// <summary>旧版允许跨实例合并归档。按原始片段拆分，单一本丸的归档保留手工编辑结果。</summary>
    public IEnumerable<SavedWorkRecord> Partition(IEnumerable<SavedWorkRecord> source)
    {
        foreach (var record in source)
        {
            if (!string.IsNullOrWhiteSpace(record.HonmaruId))
            {
                yield return record;
                continue;
            }

            var groups = record.Segments.GroupBy(s => Owner(s.HonmaruId, s.ConfigName)).ToList();
            if (groups.Count <= 1)
            {
                record.HonmaruId = groups.FirstOrDefault()?.Key ?? Owner(null, record.ConfigName);
                yield return record;
                continue;
            }

            foreach (var group in groups)
            {
                var part = SavedWorkRecordService.Merge(group.Select(s => s.ToWorkRecord()), record.DisplayName);
                part.HonmaruId = group.Key;
                yield return part;
            }
        }
    }
}
