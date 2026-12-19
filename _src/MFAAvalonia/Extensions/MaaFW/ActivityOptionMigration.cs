using System;
using System.Collections.Generic;
using System.Linq;

namespace MFAAvalonia.Extensions.MaaFW;

/// <summary>将旧活动队列项逐项转换为综合任务，不修改原配置对象。</summary>
public static class ActivityOptionMigration
{
    private static readonly string[] Entries = ["Underground", "RegimentBattle", "Hanapai", "HyakkiEnhance", "Hyakki", "EdoCastle", "TacticalTraining"];
    private static readonly string[] Prefixes = ["U_", "RB_", "HP_", "HE_", "HK_", "EC_", "TT_"];
    public static bool IsLegacyEntry(string? entry) => Array.IndexOf(Entries, entry) >= 0;

    /// <summary>根据迁移前备份恢复独立活动，通用设置使用当前保存值。</summary>
    public static MaaInterface.MaaInterfaceTask RestoreOriginal(MaaInterface.MaaInterfaceTask source, string entry, MaaInterface definition)
    {
        var index = Array.IndexOf(Entries, entry);
        var template = definition.Task!.First(task => task.Entry == entry);
        var result = source.Clone();
        var common = result.Option ?? [];
        var specific = common.FirstOrDefault(option => option.Name == "选择活动")?.SubOptions ?? [];
        var prefix = Prefixes[index];
        var restored = new List<MaaInterface.MaaInterfaceSelectOption>();
        foreach (var item in template.Option ?? [])
        {
            var suffix = item.Name?.StartsWith(prefix, StringComparison.Ordinal) == true ? item.Name[prefix.Length..] : "";
            var commonName = suffix switch { "更换队长" => "A_换队长", "同步远征" => "A_同步后勤", _ => "A_" + suffix };
            var value = specific.FirstOrDefault(option => option.Name == item.Name)
                ?? common.FirstOrDefault(option => option.Name == commonName)
                ?? new MaaInterface.MaaInterfaceSelectOption { Name = item.Name };
            if (entry == "Underground" && item.Name == "U_疲劳处理" && value.Name == "A_疲劳处理")
                value.Index = value.Index switch { 1 => 2, 2 => 1, _ => value.Index };
            if (entry == "EdoCastle" && item.Name == "EC_行动策略")
            {
                var auto = common.FirstOrDefault(option => option.Name == "A_自动行军")?.SelectedCases?.Contains("") == true;
                value.Index = auto ? 0 : (specific.FirstOrDefault(option => option.Name == "EC_手动行动策略")?.Index ?? 1) + 1;
            }
            value.Name = item.Name;
            void RestoreNames(MaaInterface.MaaInterfaceSelectOption option)
            {
                foreach (var child in option.SubOptions ?? [])
                {
                    if (child.Name?.StartsWith("A_", StringComparison.Ordinal) == true)
                        RenameOption(child, prefix + child.Name[2..], definition);
                    RestoreNames(child);
                }
            }
            RestoreNames(value);
            TaskLoader.SetDefaultOptionValue(definition, value);
            restored.Add(value);
        }
        result.Name = template.Name;
        result.Entry = entry;
        result.Label = template.Label;
        result.Option = restored;
        result.PipelineOverride = template.PipelineOverride;
        return result;
    }

    public static MaaInterface.MaaInterfaceTask Migrate(MaaInterface.MaaInterfaceTask source, MaaInterface definition)
    {
        var activityIndex = Array.IndexOf(Entries, source.Entry);
        if (activityIndex < 0) return source;
        var result = source.Clone();
        var prefix = Prefixes[activityIndex];
        var originalEntry = source.Entry!;
        var suite = definition.Task?.FirstOrDefault(t => t.Entry == "Activity");
        result.Entry = "Activity";
        result.Name = "活动综合";
        result.DisplayNameOverride ??= source.Name;
        result.PipelineOverride = suite?.PipelineOverride;
        var activity = new MaaInterface.MaaInterfaceSelectOption
        {
            Name = "选择活动", Index = activityIndex, SelectedCases = [ActivityTaskResolver.GetActivityName(originalEntry)], SubOptions = []
        };
        var common = new List<MaaInterface.MaaInterfaceSelectOption> { activity };
        foreach (var option in result.Option ?? [])
        {
            var suffix = option.Name?.StartsWith(prefix, StringComparison.Ordinal) == true ? option.Name[prefix.Length..] : "";
            var mapped = suffix switch
            {
                "选择部队" or "部队记录" or "疲劳处理" or "重伤处理" or "补充刀装" or "自动行军" => "A_" + suffix,
                "换队长" or "更换队长" => "A_换队长",
                "同步远征" or "同步后勤" => "A_同步后勤",
                _ => null
            };
            if (mapped == null)
            {
                activity.SubOptions.Add(option);
                continue;
            }
            var oldName = option.Name!;
            if (suffix == "疲劳处理")
            {
                var selected = ResolveCase(definition, option, activityIndex == 0 ? ["无", "停止", "刷花"] : ["无", "刷花", "停止"]);
                option.Index = selected switch { "刷花" => 1, "停止" => 2, "无" => 0, _ => throw new InvalidOperationException("无法识别旧疲劳策略") };
            }
            option.Name = mapped;
            RenameChildren(option, prefix, definition);
            if (mapped is "A_换队长" or "A_补充刀装" or "A_自动行军" or "A_同步后勤")
                SetCheckbox(definition, option, IsChecked(definition, oldName, option));
            common.Add(option);
        }
        if (originalEntry == "EdoCastle")
        {
            var strategy = activity.SubOptions.FirstOrDefault(o => o.Name == "EC_行动策略");
            var selected = strategy == null ? "自动行军" : ResolveCase(definition, strategy, ["自动行军", "直奔王点", "保守", "均衡", "激进"]);
            SetSwitch(common, definition, "A_自动行军", selected == "自动行军");
            if (strategy != null)
            {
                strategy.Index = selected switch { "自动行军" or "保守" => 1, "直奔王点" => 0, "均衡" => 2, "激进" => 3, _ => throw new InvalidOperationException("无法识别旧江户策略") };
                strategy.Name = "EC_手动行动策略";
                strategy.SelectedCases = null;
            }
        }
        if (!common.Any(o => o.Name == "A_自动行军"))
            SetSwitch(common, definition, "A_自动行军", activityIndex is 2 or 3 or 4);
        if (!common.Any(o => o.Name == "A_补充刀装"))
            SetSwitch(common, definition, "A_补充刀装", activityIndex != 0);
        if (!common.Any(o => o.Name == "A_重伤处理"))
            common.Add(new() { Name = "A_重伤处理", Index = 0 });
        result.Option = common;
        foreach (var optionName in suite?.Option ?? [])
            if (!common.Any(o => o.Name == optionName.Name)) common.Add(new() { Name = optionName.Name });
        foreach (var option in common) TaskLoader.SetDefaultOptionValue(definition, option);
        return result;
    }

    private static string? ResolveCase(MaaInterface definition, MaaInterface.MaaInterfaceSelectOption option, string[] fallback)
    {
        if (option.SelectedCases?.Count > 0) return option.SelectedCases[0];
        var index = option.Index ?? 0;
        if (definition.Option?.TryGetValue(option.Name ?? "", out var descriptor) == true && descriptor.Cases is { Count: > 0 })
            return index >= 0 && index < descriptor.Cases.Count ? descriptor.Cases[index].Name : null;
        return index >= 0 && index < fallback.Length ? fallback[index] : null;
    }

    private static bool IsChecked(MaaInterface definition, string oldName, MaaInterface.MaaInterfaceSelectOption option)
    {
        if (option.SelectedCases != null) return option.SelectedCases.Count > 0;
        if (definition.Option?.TryGetValue(oldName, out var descriptor) == true && descriptor.IsCheckbox)
            return descriptor.DefaultCases?.Count > 0;
        return option.Index > 0;
    }

    private static void SetSwitch(List<MaaInterface.MaaInterfaceSelectOption> options, MaaInterface definition, string name, bool enabled)
    {
        var option = options.FirstOrDefault(o => o.Name == name);
        if (option == null) { option = new() { Name = name }; options.Add(option); }
        SetCheckbox(definition, option, enabled);
    }

    private static void SetCheckbox(MaaInterface definition, MaaInterface.MaaInterfaceSelectOption option, bool enabled)
    {
        var caseName = definition.Option?.TryGetValue(option.Name!, out var descriptor) == true
            ? descriptor.Cases?.FirstOrDefault()?.Name ?? "" : "";
        option.SelectedCases = enabled ? [caseName] : [];
        option.Index = null;
    }

    private static void RenameChildren(MaaInterface.MaaInterfaceSelectOption option, string prefix, MaaInterface definition)
    {
        foreach (var child in option.SubOptions ?? [])
        {
            if (child.Name?.StartsWith(prefix, StringComparison.Ordinal) == true
                && child.Name[prefix.Length..] is "跳过位置" or "刀装补充方式" or "记录不足时自动装备刀装" or "使用远程刀装"
                    or "刀装不足时自动制作" or "十连制作刀装" or "刀装位不足时改单次" or "刀装配方" or "资源下限" or "最多制作次数")
                RenameOption(child, "A_" + child.Name[prefix.Length..], definition);
            RenameChildren(child, prefix, definition);
        }
    }

    private static void RenameOption(MaaInterface.MaaInterfaceSelectOption option, string newName, MaaInterface definition)
    {
        // 地下城与活动综合的开关顺序相反，跨任务转换时按选项名匹配。
        if (newName.EndsWith("_记录不足时自动装备刀装", StringComparison.Ordinal)
            && option.SelectedCases == null && option.Index is int index
            && definition.Option?.GetValueOrDefault(option.Name!)?.Cases is { } source
            && index >= 0 && index < source.Count
            && definition.Option.GetValueOrDefault(newName)?.Cases is { } target)
        {
            var mapped = target.FindIndex(item => item.Name == source[index].Name);
            if (mapped >= 0) option.Index = mapped;
        }
        option.Name = newName;
    }
}
