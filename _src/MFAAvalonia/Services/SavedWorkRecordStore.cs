using MFAAvalonia.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace MFAAvalonia.Services;

/// <summary>已保存工作记录的本地 JSON 存储。</summary>
public static class SavedWorkRecordStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public static List<SavedWorkRecord> Load(string path)
    {
        try
        {
            if (!File.Exists(path))
                return [];
            return JsonSerializer.Deserialize<List<SavedWorkRecord>>(File.ReadAllText(path), JsonOptions) ?? [];
        }
        catch
        {
            return [];
        }
    }

    /// <summary>只替换当前本丸的归档。读取失败时禁止用局部列表覆盖全部历史。</summary>
    public static void SaveScope(string path, WorkRecordScope scope, IReadOnlyCollection<SavedWorkRecord> records)
    {
        var existing = File.Exists(path)
            ? JsonSerializer.Deserialize<List<SavedWorkRecord>>(File.ReadAllText(path), JsonOptions)
                ?? throw new InvalidDataException("保存记录为空。")
            : new List<SavedWorkRecord>();
        var others = scope.Partition(existing).Where(record => record.HonmaruId != scope.Id);
        foreach (var record in records)
            record.HonmaruId = scope.Id;
        Save(path, others.Concat(records));
    }

    public static void Save(string path, IEnumerable<SavedWorkRecord> records)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);
        var json = JsonSerializer.Serialize(records.ToList(), JsonOptions);
        File.WriteAllText(path + ".tmp", json);
        File.Move(path + ".tmp", path, true);
    }
}
