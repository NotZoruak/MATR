using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MFAAvalonia.Extensions.MaaFW;

/// <summary>解析活动综合任务的有效入口与当前活动配置。</summary>
public static class ActivityTaskResolver
{
    private const string InitialFormationOption = "A_首次出阵前执行自定编队";

    public const string AutomaticOption = "自动选择活动";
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
    {
        if (task?.Entry != "Activity") return false;
        var toggle = task.Option?.FirstOrDefault(o => o.Name == AutomaticOption);
        return toggle == null ? GetSelectedActivity(task, definition) == CurrentActivityName : toggle.Index is null or 0;
    }

    /// <summary>在通用选项修正越界索引前转换旧选择，旧版末项是当前活动。</summary>
    public static void MigrateSelection(MaaInterface.MaaInterfaceTask task)
    {
        if (task.Entry != "Activity") return;
        task.Option ??= [];
        if (task.Option.Any(o => o.Name == AutomaticOption)) return;
        var selector = task.Option.FirstOrDefault(o => o.Name == "选择活动");
        var index = selector?.Index ?? (selector?.SelectedCases?.FirstOrDefault() is { } name
            ? Array.IndexOf(ActivityNames, name) : Entries.Length);
        var automatic = index == Entries.Length || selector?.SelectedCases?.Contains(CurrentActivityName) == true;
        task.Option.Insert(0, new() { Name = AutomaticOption, Index = automatic ? 0 : 1 });
        if (selector == null) return;
        selector.Index = automatic ? 0 : index;
        selector.SelectedCases = null;
    }

    public static bool IsActivitySetting(MaaInterface.MaaInterfaceSelectOption option)
        => option.Name?.StartsWith("A_", StringComparison.Ordinal) == true;

    /// <summary>首次拆分时深复制旧设置及齿轮内容，避免编辑一项污染其余活动。</summary>
    public static void InitializeProfiles(MaaInterface.MaaInterfaceTask task)
    {
        if (task.Entry != "Activity" || task.Option == null) return;
        var current = ResolveEntry(task) ?? Entries[0];
        if (task.InactiveActivityOptions == null)
        {
            var settings = JsonConvert.SerializeObject(task.Option.Where(IsActivitySetting));
            task.InactiveActivityOptions = Entries.Where(entry => entry != current).ToDictionary(
                entry => entry, _ => JsonConvert.DeserializeObject<List<MaaInterface.MaaInterfaceSelectOption>>(settings)!);

            // 旧配置没有活动快照，新增加的首次编队选项不能继承当前活动的开启状态。
            foreach (var profile in task.InactiveActivityOptions.Values)
            {
                profile.RemoveAll(option => option.Name == InitialFormationOption);
                var defaultOption = new MaaInterface.MaaInterfaceSelectOption { Name = InitialFormationOption, Index = 1 };
                TaskLoader.SetDefaultOptionValue(MaaProcessor.Interface, defaultOption);
                profile.Add(defaultOption);
            }
        }

        // 旧配置的活动快照可能没有后来新增的通用选项。为缺失项补入关闭状态，
        // 不能把当前活动的已选值复制到其它活动，避免活动之间互相污染。
        var definition = MaaProcessor.Interface;
        var currentSettings = task.Option.Where(IsActivitySetting).ToList();
        foreach (var entry in Entries.Where(entry => entry != current))
        {
            if (!task.InactiveActivityOptions!.TryGetValue(entry, out var profile))
            {
                profile = [];
                task.InactiveActivityOptions[entry] = profile;
            }

            foreach (var setting in currentSettings)
            {
                if (profile.Any(option => option.Name == setting.Name)) continue;

                var missing = new MaaInterface.MaaInterfaceSelectOption
                {
                    Name = setting.Name,
                    Index = setting.Name == InitialFormationOption ? 1 : null
                };
                TaskLoader.SetDefaultOptionValue(definition, missing);
                profile.Add(missing);
            }
        }

        // 先拆分旧配置，再单独修正秘宝之里，避免把强制开启传给其他活动。
        var hanapai = current == "Hanapai" ? task.Option : task.InactiveActivityOptions.GetValueOrDefault("Hanapai");
        if (hanapai?.FirstOrDefault(o => o.Name == "A_自动行军") is { } march
            && march.SelectedCases?.Contains("") != true)
            march.SelectedCases = [""];
    }

    /// <summary>界面切换和自动运行快照使用同一路径。顶层始终保留当前活动的设置供原有流程读取。</summary>
    public static void SelectActivity(MaaInterface.MaaInterfaceTask task, int index, MaaInterface definition)
    {
        if (index < 0 || index >= Entries.Length) throw new InvalidOperationException("选择的活动无效。");
        var selector = task.Option!.First(o => o.Name == "选择活动");
        selector.Index ??= 0;
        var current = ResolveEntry(task) ?? Entries[0];
        var target = Entries[index];
        InitializeProfiles(task);
        if (current != target)
        {
            var profiles = task.InactiveActivityOptions!;
            var options = task.Option!;
            var previous = options.Where(IsActivitySetting).ToList();
            profiles.Remove(target, out var saved);
            profiles[current] = previous;
            for (var i = 0; i < options.Count; i++)
            {
                if (!IsActivitySetting(options[i])) continue;
                var name = options[i].Name;
                var value = saved?.FirstOrDefault(o => o.Name == name) ?? new() { Name = name };
                TaskLoader.SetDefaultOptionValue(definition, value);
                options[i] = value;
            }
        }
        selector.Index = index;
        selector.SelectedCases = null;
        TaskLoader.SetDefaultOptionValue(definition, selector);
    }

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
        MigrateSelection(result);
        result.Option.First(o => o.Name == AutomaticOption).Index = 1;
        if (!result.Option.Any(o => o.Name == "选择活动"))
            result.Option.Add(new() { Name = "选择活动", Index = 0 });
        SelectActivity(result, Array.IndexOf(Entries, entry), definition);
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
