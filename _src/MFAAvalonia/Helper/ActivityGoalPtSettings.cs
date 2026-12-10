using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using MFAAvalonia.Extensions.MaaFW;

namespace MFAAvalonia.Helper;

/// <summary>
/// 活动目标 PT 的用户配置，来源于任务面板的选项链。
/// </summary>
public readonly record struct ActivityGoalPtSettings(
    bool Enabled,
    long TotalGoal,
    bool UseDatePlan,
    DateOnly? StartDay,
    DateOnly? EndDay)
{
    /// <summary>自动模式的持续天数；空值表示手动日期计划。</summary>
    public int? DurationDays { get; init; }

    /// <summary>只接受完整日期时间，避免从缺少年份或多个日期中猜测。</summary>
    public const string EndTimePattern = @"(?<![0-9])([0-9]{4}-[0-9]{2}-[0-9]{2})\s*([0-9]{2}[:：][0-9]{2}[:：][0-9]{2})(?![0-9])";

    public static ActivityGoalPtSettings ParseAuto(bool enabled, string? totalGoalText, string? durationText)
    {
        if (!enabled || !int.TryParse(durationText, NumberStyles.None, CultureInfo.InvariantCulture, out var days)
            || days <= 0 || days > 3660)
            return Disabled();
        var settings = Parse(["Yes"], totalGoalText, null, null, null);
        return settings with { UseDatePlan = true, DurationDays = days };
    }

    /// <summary>以结束前一瞬所属计划日为截至日，不把05:00结束的当天多算一天。</summary>
    public ActivityGoalPtSettings ResolveEndTime(string? text)
    {
        if (!DurationDays.HasValue)
            return this;
        var unresolved = this with { StartDay = null, EndDay = null };
        if (string.IsNullOrWhiteSpace(text))
            return unresolved;
        var matches = Regex.Matches(text, EndTimePattern);
        if (matches.Count != 1 || !DateTime.TryParseExact(
                matches[0].Groups[1].Value + " " + matches[0].Groups[2].Value.Replace('：', ':'),
                "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end))
            return unresolved;
        if (end.Ticks <= TimeSpan.FromDays(DurationDays.Value).Ticks)
            return unresolved;
        return this with
        {
            StartDay = ActivityGoalPtPlanner.GetPlanDay(end.AddDays(-DurationDays.Value)),
            EndDay = ActivityGoalPtPlanner.GetPlanDay(end.AddTicks(-1)),
        };
    }

    /// <summary>
    /// 在默认选项展开前整理日期计划配置：百鬼迎击固定为手动起止日期，
    /// 其它活动把旧的手填日期移到手动分支，保留输入对象和值。
    /// </summary>
    public static void MigrateDateOptions(MaaInterface.MaaInterfaceSelectOption option)
    {
        if (option.SubOptions != null)
            foreach (var item in option.SubOptions.ToArray())
                MigrateDateOptions(item);
        if (option.Name?.EndsWith("_日期计划", StringComparison.Ordinal) != true || option.SubOptions == null)
            return;
        var prefix = option.Name[..^"日期计划".Length];
        if (prefix == "HK_")
        {
            NormalizeHyakkiManualDates(option, prefix);
            return;
        }
        if (option.SubOptions.Any(item => item.Name == prefix + "时间设置"))
            return;
        var dates = option.SubOptions.Where(item => item.Name == prefix + "计划开始日期"
            || item.Name == prefix + "计划截至日期").ToList();
        if (dates.Count == 0)
            return;
        option.SubOptions.RemoveAll(item => dates.Contains(item));
        option.SubOptions.Add(new MaaInterface.MaaInterfaceSelectOption
        {
            Name = prefix + "时间设置", Index = 1, SubOptions = dates,
        });
    }

    /// <summary>
    /// 百鬼迎击的累计 PT 与活动结束时间不在同一画面，不提供自动时间模式。
    /// 把历史上可能保存的时间设置和持续天数移除，仅保留手动起止日期。
    /// </summary>
    private static void NormalizeHyakkiManualDates(
        MaaInterface.MaaInterfaceSelectOption option,
        string prefix)
    {
        var timeModeName = prefix + "时间设置";
        var durationName = prefix + "活动持续天数";
        var startName = prefix + "计划开始日期";
        var endName = prefix + "计划截至日期";
        var timeMode = option.SubOptions!.FirstOrDefault(item => item.Name == timeModeName);

        var dates = option.SubOptions
            .Concat(timeMode?.SubOptions ?? [])
            .Where(item => item.Name == startName || item.Name == endName)
            .GroupBy(item => item.Name, StringComparer.Ordinal)
            .Select(group => group.First())
            .OrderBy(item => item.Name == startName ? 0 : 1)
            .ToList();

        option.SubOptions.RemoveAll(item =>
            item.Name == timeModeName || item.Name == durationName
            || item.Name == startName || item.Name == endName);
        option.SubOptions.AddRange(dates);
    }

    /// <summary>目标总 PT 下界，避免用户填入非正数导致目标恒为达标。</summary>
    public const long MinimumTotalGoal = 1;

    /// <summary>目标总 PT 的默认值，与选项定义保持一致。</summary>
    public const long DefaultTotalGoal = 30000;

    /// <summary>
    /// 从选项链解析配置。任一必需项缺失或非法时返回禁用状态，不参与提前结束判断。
    /// </summary>
    /// <param name="enabledCases">「达到目标Pt后跳过任务」的已选 case。</param>
    /// <param name="totalGoalText">目标总 PT 的输入文本。</param>
    /// <param name="datePlanCases">「使用日期计划」的已选 case。</param>
    /// <param name="startDateText">开始日期的输入文本。</param>
    /// <param name="endDateText">截至日期的输入文本。</param>
    public static ActivityGoalPtSettings Parse(
        IEnumerable<string>? enabledCases,
        string? totalGoalText,
        IEnumerable<string>? datePlanCases,
        string? startDateText,
        string? endDateText)
    {
        if (enabledCases?.Contains("Yes") != true)
            return Disabled();

        var totalGoal = ParseTotalGoal(totalGoalText);
        if (totalGoal < MinimumTotalGoal)
            return Disabled();

        if (datePlanCases?.Contains("Yes") != true)
            return new ActivityGoalPtSettings(true, totalGoal, false, null, null);

        if (!TryParseDate(startDateText, out var startDay) || !TryParseDate(endDateText, out var endDay))
            return Disabled();

        // 开始日期不得晚于截至日期
        if (startDay > endDay)
            return Disabled();

        return new ActivityGoalPtSettings(true, totalGoal, true, startDay, endDay);
    }

    private static ActivityGoalPtSettings Disabled() => new(false, 0, false, null, null);

    private static long ParseTotalGoal(string? text) =>
        long.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : DefaultTotalGoal;

    private static bool TryParseDate(string? text, out DateOnly day) =>
        DateOnly.TryParseExact(text?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out day);
}
