using System.Collections.Generic;

namespace MFAAvalonia.Extensions.MaaFW;

/// <summary>将旧开关索引转换为资源声明的复选框选择，保留开关实际状态。</summary>
public static class CheckboxOptionMigration
{
    private static readonly Dictionary<string, string> LegacyNames = new()
    {
        ["王点前撤退"] = "S_王点前撤退",
        ["不进王点"] = "S_王点前撤退",
        ["S_不进王点"] = "S_王点前撤退",
    };

    public static string? NormalizeName(string? name)
        => name != null && LegacyNames.TryGetValue(name, out var normalized) ? normalized : name;

    public static bool IsEnabled(MaaInterface.MaaInterfaceSelectOption? option, int legacyYesIndex)
        => option?.SelectedCases != null ? option.SelectedCases.Contains("Yes") : option?.Index == legacyYesIndex;

    private static readonly Dictionary<string, int> LegacyYesIndices = new()
    {
        ["S_王点前撤退"] = 1,
        ["远征"] = 0,
        ["派遣前校验编队"] = 0,
        ["S_记录不足时自动装备刀装"] = 0,
        ["RB_目标PT"] = 1,
        ["RB_日期计划"] = 1,
        ["HP_目标PT"] = 1,
        ["HP_日期计划"] = 1,
        ["TT_目标PT"] = 1,
        ["TT_日期计划"] = 1,
        ["TT_筛选目标刀剑"] = 1,
        ["U_记录不足时自动装备刀装"] = 0,
        ["D_OnlyAllowedSwords"] = 0,
        ["卡死重启"] = 0,
        ["检测到顶号后结束任务"] = 0,
        ["长期远征计划"] = 1,
        ["修刀"] = 1,
        ["内番"] = 1,
        ["自动使用堆肥"] = 1,
        ["耕作加成满值时跳过内番"] = 1,
        ["联动本丸刀帐"] = 1,
        ["自动刷取内番服"] = 1,
        ["DT_锻刀"] = 1,
        ["DT_刀解"] = 1,
        ["DT_演练避战强敌"] = 1,
        ["DT_领取主线奖励"] = 1,
        ["DT_领取日常奖励"] = 1,
        ["DT_领取月常奖励"] = 1,
        ["DT_领取活动奖励"] = 1,
        ["HV_记录不足时自动装备刀装"] = 0,
        ["WH_游戏已运行时不重启"] = 1,
        ["HK_目标PT"] = 1,
        ["HK_日期计划"] = 1,
        ["HE_目标PT"] = 1,
        ["HE_日期计划"] = 1,
        ["RB_记录不足时自动装备刀装"] = 0,
        ["HP_记录不足时自动装备刀装"] = 0,
        ["HE_记录不足时自动装备刀装"] = 0,
        ["HK_记录不足时自动装备刀装"] = 0,
        ["EC_记录不足时自动装备刀装"] = 0,
        ["TT_记录不足时自动装备刀装"] = 0,
        ["A_记录不足时自动装备刀装"] = 0,
    };

    public static void Apply(MaaInterface.MaaInterfaceSelectOption option, MaaInterface.MaaInterfaceOption definition)
    {
        option.Name = NormalizeName(option.Name);

        if (definition.IsSwitch && option.Name != null && LegacyYesIndices.ContainsKey(option.Name) && option.SelectedCases != null)
        {
            var name = option.SelectedCases.Contains("Yes") || option.SelectedCases.Contains("") ? "Yes" : "No";
            option.Index = definition.Cases?.FindIndex(item => item.Name == name);
            option.SelectedCases = null;
            return;
        }
        if (!definition.IsCheckbox || option.Name == null || !LegacyYesIndices.TryGetValue(option.Name, out var yesIndex)) return;
        if (option.SelectedCases != null)
        {
            var enabled = option.SelectedCases.Contains("Yes") || option.SelectedCases.Contains("");
            option.SelectedCases = enabled ? ["Yes"] : [];
        }
        else if (option.Index.HasValue)
        {
            option.SelectedCases = option.Index.Value == yesIndex ? ["Yes"] : [];
        }
        option.Index = null;
    }
}
