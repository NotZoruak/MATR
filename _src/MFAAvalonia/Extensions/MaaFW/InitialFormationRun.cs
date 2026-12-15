using MFAAvalonia.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using System.Linq;

namespace MFAAvalonia.Extensions.MaaFW;

/// <summary>同一队列项共享一次编队结果。只在选队页确认完成后推进预设。</summary>
internal sealed class InitialFormationRun
{
    private readonly List<FormationPreset> _presets;
    private int _index;

    internal string? Error { get; }
    internal bool IsLastPreset => Current != null && _index == _presets.Count - 1;
    internal bool Completed => Error == null && _index == _presets.Count;
    internal FormationPreset? Current => Error == null && !Completed ? _presets[_index] : null;

    internal InitialFormationRun(IReadOnlyCollection<int> ids, IEnumerable<FormationPreset> presets)
    {
        var selected = presets.Where(preset => ids.Contains(preset.Id)).ToList();
        _presets = JArray.FromObject(selected).ToObject<List<FormationPreset>>()!;
        if (ids.Count == 0 || !_presets.Select(p => p.Id).ToHashSet().SetEquals(ids) || _presets.Count != ids.Count)
        {
            Error = "未选择编队预设或所选预设已失效";
            return;
        }

        foreach (var preset in _presets)
        {
            preset.EnsureSlots();
            if (preset.Team is < 1 or > 5 || preset.RecordSlot is < 1 or > 5
                || (preset.UseGameFormationRecordOnly && preset.SaveGameFormationRecordOnly)
                || (!preset.UseGameFormationRecordOnly && !preset.SaveGameFormationRecordOnly
                    && string.IsNullOrWhiteSpace(preset.Slots[0].Sword)))
            {
                Error = $"编队预设「{preset.GetDisplayName()}」配置无效，请检查部队、记录槽和一号位";
                return;
            }
        }
    }

    internal string PrepareSubmission(string? parameters)
    {
        RestartIncomplete();
        if (Completed) return parameters ?? "{}";
        var overrides = JArray.Parse(parameters ?? "[]");
        overrides.Add(new JObject { ["SP_InitialFormation"] = new JObject { ["enabled"] = true } });
        return overrides.ToString(Formatting.None);
    }

    internal void RestartIncomplete()
    {
        if (!Completed) _index = 0;
    }

    internal bool ConfirmPreset()
    {
        if (Current == null) return false;
        _index++;
        return true;
    }
}
