using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MFAAvalonia.Services;

/// <summary>按本丸和账号合并收获历史。后台同步与手动清除共用同一把锁。</summary>
public sealed class HarvestHistoryStore(string directory, string account)
{
    private static readonly object FileLock = new();
    private readonly string _suffix = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(account))).ToLowerInvariant() + ".json";
    private string HarvestPath => Path.Combine(directory, "harvest-" + _suffix);
    private string DutyPath => Path.Combine(directory, "duty-records-" + _suffix);
    public DateTime LastHarvestWrite => File.GetLastWriteTimeUtc(HarvestPath);
    public DateTime LastDutyWrite => File.GetLastWriteTimeUtc(DutyPath);

    private static List<T> Load<T>(string path)
    {
        if (!File.Exists(path)) return [];
        var records = JsonConvert.DeserializeObject<List<T>>(File.ReadAllText(path));
        if (records == null || records.Any(record => record switch
            {
                GameOverviewHarvestEntry entry => string.IsNullOrWhiteSpace(entry.Id) || entry.Name == null,
                GameOverviewDutyRecord duty => string.IsNullOrWhiteSpace(duty.Id),
                _ => true
            }))
            throw new InvalidDataException("收获历史格式无效，已保留原文件。");
        return records;
    }

    public List<GameOverviewHarvestEntry> LoadHarvest()
    {
        lock (FileLock)
            return Load<GameOverviewHarvestEntry>(HarvestPath)
                .Where(record => !record.Id.Contains(":forge-history:", StringComparison.Ordinal))
                .Select(NormalizeSwordReward).ToList();
    }

    public List<GameOverviewDutyRecord> LoadDuties()
    {
        lock (FileLock) return Load<GameOverviewDutyRecord>(DutyPath);
    }

    private void Write<T>(string path, List<T> history)
    {
        if (history.Count == 0)
        {
            if (File.Exists(path)) File.Delete(path);
            return;
        }
        Directory.CreateDirectory(directory);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonConvert.SerializeObject(history));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    public void Clear(string kind)
    {
        lock (FileLock)
        {
            if (kind == "duty")
            {
                Write<GameOverviewDutyRecord>(DutyPath, []);
                return;
            }
            var history = LoadHarvest();
            history.RemoveAll(record => record.Kind == kind);
            Write(HarvestPath, history);
        }
    }

    public void Merge(GameOverviewSnapshot snapshot)
    {
        if (account != snapshot.Account) throw new InvalidOperationException("收获记录账号不匹配。");
        lock (FileLock)
        {
            if (snapshot.HarvestRecords.Count > 0)
            {
                var history = LoadHarvest();
                if (MergeHarvest(history, snapshot.HarvestRecords)) Write(HarvestPath, history);
            }
            if (snapshot.DutyRecords.Count > 0)
            {
                var duties = LoadDuties();
                if (MergeDuties(duties, snapshot.DutyRecords)) Write(DutyPath, duties);
            }
        }
    }

    internal static bool MergeDuties(List<GameOverviewDutyRecord> history, IEnumerable<GameOverviewDutyRecord> records)
    {
        var known = history.Select((record, index) => (record.Id, index)).ToDictionary(x => x.Id, x => x.index, StringComparer.Ordinal);
        var changed = false;
        foreach (var record in records)
        {
            if (known.TryGetValue(record.Id, out var index))
            {
                var previous = history[index];
                if (previous with { SwordData = record.SwordData } != record || !JToken.DeepEquals(previous.SwordData, record.SwordData))
                {
                    history[index] = record;
                    changed = true;
                }
                continue;
            }
            known[record.Id] = history.Count;
            history.Add(record);
            changed = true;
        }
        return changed;
    }

    private static bool MergeHarvest(List<GameOverviewHarvestEntry> history, IEnumerable<GameOverviewHarvestEntry> records)
    {
        var changed = false;
        var known = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < history.Count; index++)
            known.TryAdd(EventIdentity(history[index]), index);
        foreach (var incoming in records)
        {
            var record = NormalizeSwordReward(incoming);
            var identity = EventIdentity(record);
            // 来源修正会改变记录标识，将同一响应的旧未知记录替换为已确认的任务奖励。
            if (record.Source == "任务奖励")
            {
                var unknown = record with { Id = record.Id.Replace(":任务奖励:", ":未知:", StringComparison.Ordinal), Source = "未知" };
                var unknownIdentity = EventIdentity(unknown);
                if (!known.ContainsKey(identity) && known.TryGetValue(unknownIdentity, out var unknownIndex)
                    && history[unknownIndex].Source == "未知" && history[unknownIndex].Time == record.Time)
                {
                    known.Remove(unknownIdentity);
                    known[identity] = unknownIndex;
                }
            }
            if (known.TryGetValue(identity, out var index))
            {
                if (history[index] != record)
                {
                    history[index] = record;
                    changed = true;
                }
                continue;
            }
            known[identity] = history.Count;
            history.Add(record);
            changed = true;
        }
        return changed;
    }

    private static GameOverviewHarvestEntry NormalizeSwordReward(GameOverviewHarvestEntry record)
    {
        if (record.Kind != "resource") return record;
        var parts = record.Id.Split(':');
        if (parts.Length < 7 || parts[5] != "2" || string.IsNullOrWhiteSpace(parts[4])) return record;
        return record with { Kind = "sword", SwordId = parts[4] };
    }

    private static string EventIdentity(GameOverviewHarvestEntry record)
    {
        if (record.Kind == "resource")
        {
            var parts = record.Id.Split(':');
            if (parts.Length >= 7)
                return string.Join(':', parts.Take(parts[5] == "1" && UsesStableResourceIdentity(parts[4]) ? 3 : 4)) + ":resource:" + parts[5] + ":" + parts[4];
            if (parts.Length >= 4)
                return string.Join(':', parts.Take(4)) + ":resource:" + (LegacyRewardItemId(record.Name) ?? record.Name);
        }
        return record.Id;
    }

    private static bool UsesStableResourceIdentity(string itemId) => itemId is "4206" or "6101" or "6103" or "6105" or "6107" or "6109" or "6111" or "6113";

    private static string? LegacyRewardItemId(string name)
    {
        var knownId = name switch
        {
            "委托符" => "1",
            "木炭" => "2",
            "玉钢" => "3",
            "冷却材" => "4",
            "砥石" => "5",
            _ => null
        };
        if (knownId != null) return knownId;
        var markerIndex = name.LastIndexOf("ID ", StringComparison.Ordinal);
        if (markerIndex < 0) return null;
        var endIndex = name.IndexOf('）', markerIndex);
        return name[(markerIndex + 3)..(endIndex < 0 ? name.Length : endIndex)];
    }
}
