using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace MFAAvalonia.Extensions.MaaFW;

/// <summary>解析活动综合任务的有效入口与当前活动配置。</summary>
public static class ActivityTaskResolver
{
    public const string CurrentActivityName = "当前活动";
    private static readonly string[] Entries = ["Underground", "RegimentBattle", "Hanapai", "HyakkiEnhance", "Hyakki", "EdoCastle", "TacticalTraining"];
    private static readonly string[] ActivityNames = ["沉眠于地下的千两箱", "联队战", "秘宝之里", "对大规模作战强化计划", "对百鬼夜行迎击作战", "江户城潜入调查", "战术强化训练"];
    private static readonly string[] Prefixes = ["U_", "RB_", "HP_", "HE_", "HK_", "EC_", "TT_"];

    /// <summary>返回执行入口对应的活动选项名称。</summary>
    public static string GetActivityName(string entry) => ActivityNames[Array.IndexOf(Entries, entry)];

    private static string? GetSelectedActivity(MaaInterface.MaaInterfaceTask task, MaaInterface? definition = null)
    {
        var option = task.Option?.FirstOrDefault(o => o.Name == "选择活动");
        if (option?.Index is int index)
        {
            var cases = (definition ?? MaaProcessor.Interface)?.Option?.GetValueOrDefault("选择活动")?.Cases;
            return cases != null
                ? (index >= 0 && index < cases.Count ? cases[index].Name : null)
                : (index >= 0 && index < ActivityNames.Length ? ActivityNames[index] : index == ActivityNames.Length ? CurrentActivityName : null);
        }
        if (option?.SelectedCases is { Count: > 0 })
        {
            if (option.SelectedCases.Count != 1) throw new InvalidOperationException("活动只能选择一项，请重新选择活动。");
            return option.SelectedCases[0];
        }
        return CurrentActivityName;
    }

    public static bool IsAutomatic(MaaInterface.MaaInterfaceTask? task, MaaInterface? definition = null)
        => task?.Entry == "Activity" && GetSelectedActivity(task, definition) == CurrentActivityName;

    public static string? ResolveEntry(MaaInterface.MaaInterfaceTask? task)
    {
        if (task?.Entry != "Activity") return task?.Entry;
        var selected = GetSelectedActivity(task);
        if (selected == CurrentActivityName) return null;
        var activityIndex = Array.IndexOf(ActivityNames, selected);
        if (activityIndex < 0) throw new InvalidOperationException("选择的活动无效，请重新选择活动后运行。");
        return Entries[activityIndex];
    }

    /// <summary>识别流程只接受已有可靠活动页模板的七类活动。</summary>
    public static string? GetDetectedEntry(string nodeName) => nodeName switch
    {
        "AD_IsUndergroundEventPage" => "Underground",
        "AD_IsRegimentBattleEventPage" => "RegimentBattle",
        "AD_IsHanapaiEventPage" => "Hanapai",
        "AD_IsHyakkiEnhanceEventPage" => "HyakkiEnhance",
        "AD_IsHyakkiEventPage" => "Hyakki",
        "AD_IsEdoCastleEventPage" => "EdoCastle",
        "AD_IsTacticalTrainingEventPage" => "TacticalTraining",
        _ => null
    };

    /// <summary>成功回调的顶层名称属于来源枢纽，实际命中结果位于 node_details。</summary>
    public static string? GetDetectedEntryFromCallback(string details)
        => GetDetectedEntry(JObject.Parse(details)["node_details"]?["name"]?.ToString() ?? string.Empty);

    /// <summary>只修改运行快照的活动选择，保留用户为各活动保存的全部专属设置。</summary>
    public static MaaInterface.MaaInterfaceTask CreateResolvedTask(
        MaaInterface.MaaInterfaceTask source, string entry, MaaInterface definition)
    {
        if (GetDetectedEntry("AD_Is" + entry + "EventPage") == null)
            throw new InvalidOperationException("当前活动暂不支持自动识别，请手动选择活动。");
        var result = source.Clone();
        result.Option ??= [];
        var selector = result.Option.FirstOrDefault(option => option.Name == "选择活动");
        if (selector == null)
        {
            selector = new() { Name = "选择活动" };
            result.Option.Add(selector);
        }
        var activityName = GetActivityName(entry);
        var index = definition.Option?.GetValueOrDefault("选择活动")?.Cases?.FindIndex(item => item.Name == activityName) ?? -1;
        if (index < 0) throw new InvalidOperationException("资源中缺少所识别活动的配置。");
        selector.Index = index;
        selector.SelectedCases = null;
        foreach (var option in result.Option) TaskLoader.SetDefaultOptionValue(definition, option);
        return result;
    }

    /// <summary>只返回当前活动的专属选项，普通任务保留原有顶层读取行为。</summary>
    public static IReadOnlyList<MaaInterface.MaaInterfaceSelectOption> GetActiveOptions(MaaInterface.MaaInterfaceTask? task)
    {
        if (task?.Entry != "Activity") return task?.Option ?? [];
        var entry = ResolveEntry(task);
        var common = task.Option?.Where(o => o.Name == "选择活动" || o.Name?.StartsWith("A_", StringComparison.Ordinal) == true) ?? [];
        if (entry == null) return common.ToList();
        var prefix = Prefixes[Array.IndexOf(Entries, entry)];
        var specific = task.Option?.FirstOrDefault(o => o.Name == "选择活动")?.SubOptions?
            .Where(o => o.Name?.StartsWith(prefix, StringComparison.Ordinal) == true) ?? [];
        return common.Concat(specific).ToList();
    }
}
