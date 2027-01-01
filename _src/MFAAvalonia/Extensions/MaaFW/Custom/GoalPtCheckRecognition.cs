using MaaFramework.Binding;
using MaaFramework.Binding.Custom;
using MFAAvalonia.Helper;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace MFAAvalonia.Extensions.MaaFW.Custom;

/// <summary>
/// 仅在有效累计 PT 达到当前目标时识别命中，由同一个 node 提前结束当前队列项。
/// 未达标、无效配置、无法读取 PT 或识别异常时均不命中，继续活动原流程。
/// </summary>
public sealed class GoalPtCheckRecognition : IMaaCustomRecognition
{
    public string Name { get; set; } = nameof(GoalPtCheckRecognition);

    public bool Analyze<T>(T context, in AnalyzeArgs args, in AnalyzeResults results) where T : IMaaContext
    {
        try
        {
            ActionParamHelper.ThrowIfStopping(context);
            var settings = ReadSettings(context);
            if (!settings.Enabled)
                return false;

            var param = ActionParamHelper.Parse(args.RecognitionParam);
            var roi = param["roi"] is JArray { Count: 4 } array ? array.ToObject<int[]>() : null;
            if (roi == null || roi[0] < 0 || roi[1] < 0 || roi[2] <= 0 || roi[3] <= 0)
                return false;

            using var image = context.GetImage();
            if (image == null)
                return false;

            var currentPt = ParseCurrentPt(context.GetText(roi[0], roi[1], roi[2], roi[3], image));
            if (settings.DurationDays.HasValue)
            {
                // 未知活动布局使用整张基准截图，只筛选完整时间戳，不猜测各活动的坐标。
                var endRoi = param["end_time_roi"] is JArray { Count: 4 } endArray
                    ? endArray.ToObject<int[]>()! : new[] { 0, 0, 1280, 720 };
                using var detail = context.RunRecognition(new MaaNode
                {
                    Name = "GoalPtEndTimeOCR", Recognition = "OCR",
                    Roi = endRoi.ToList(), Expected = [ActivityGoalPtSettings.EndTimePattern],
                }, image);
                var query = detail == null ? null
                    : JsonConvert.DeserializeObject<MaaExtensions.RecognitionQuery>(detail.Detail);
                var texts = query?.Filtered?.Select(item => item.Text).ToArray();
                var endText = texts == null ? null : string.Join("\n", texts);
                settings = settings.ResolveEndTime(endText);
                if (!settings.EndDay.HasValue)
                {
                    LoggerHelper.Warning("[目标PT] 未能识别唯一有效的活动结束时间，本次不判断日期目标；可切换手动日期模式。");
                    return false;
                }
                var today = ActivityGoalPtPlanner.GetPlanDay(DateTime.Now);
                var goal = ActivityGoalPtPlanner.GetAbsoluteGoal(settings.TotalGoal,
                    settings.StartDay!.Value, settings.EndDay.Value, today);
                LoggerHelper.Info($"[目标PT] 活动结束时间 {endText}，计划 {settings.StartDay:yyyy-MM-dd} 至 {settings.EndDay:yyyy-MM-dd}，共 {settings.DurationDays} 天，今日累计目标 {goal}，当前 {currentPt}");
            }
            if (!ShouldSkip(currentPt, settings, DateTime.Now))
                return false;

            LoggerHelper.Info($"[目标PT] 当前 {currentPt} 已达到目标，跳过剩余轮数");
            return true;
        }
        catch (MaaStopException)
        {
            return false;
        }
        catch (Exception exception)
        {
            LoggerHelper.Warning($"[目标PT] 识别异常，继续任务：{exception.Message}");
            return false;
        }
    }

    /// <summary>只接受单个非负整数及其千位逗号形式，避免把多个数字拼接为虚假的累计值。</summary>
    public static long? ParseCurrentPt(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var value = text.Trim();
        if (!Regex.IsMatch(value, @"\A(?:[0-9]+|[0-9]{1,3}(?:[,，][0-9]{3})+)\z"))
            return null;

        value = value.Replace(",", string.Empty).Replace("，", string.Empty);
        return long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var result)
            ? result : null;
    }

    /// <summary>按开关和日期计划判断是否达标，未知 PT 或尚未开始的计划始终不命中。</summary>
    public static bool ShouldSkip(long? currentPt, ActivityGoalPtSettings settings, DateTime localTime)
    {
        if (!settings.Enabled || settings.TotalGoal <= 0 || currentPt is null or < 0)
            return false;
        if (settings.UseDatePlan && (!settings.StartDay.HasValue || !settings.EndDay.HasValue))
            return false;

        var absoluteGoal = settings.UseDatePlan
            ? ActivityGoalPtPlanner.GetAbsoluteGoal(settings.TotalGoal,
                settings.StartDay!.Value, settings.EndDay!.Value,
                ActivityGoalPtPlanner.GetPlanDay(localTime))
            : settings.TotalGoal;
        return ActivityGoalPtPlanner.IsGoalReached(currentPt, absoluteGoal);
    }

    /// <summary>
    /// 从当前任务定义解析目标 PT 配置。选项名按后缀匹配，兼容各任务自己的前缀。
    /// </summary>
    private static ActivityGoalPtSettings ReadSettings<T>(T context) where T : IMaaContext
    {
        // 多实例并行时必须按当前 MaaTasker 定位，不能读取任意实例的活动任务。
        var task = MaaProcessor.ResolveByTasker(context.Tasker)?.GetActiveTaskDefinition();
        if (task == null)
            return ActivityGoalPtSettings.Parse(null, null, null, null, null);

        var goalOption = FindBySuffix(ActivityTaskResolver.GetActiveOptions(task), "目标PT");
        var subOptions = goalOption?.SubOptions;
        var totalGoalOption = FindBySuffix(subOptions, "目标总PT");
        var datePlanOption = FindBySuffix(subOptions, "日期计划");
        var dateSubOptions = datePlanOption?.SubOptions;

        var timeMode = FindBySuffix(dateSubOptions, "时间设置");
        // 百鬼迎击在难度选择页读取累计 PT，该页不显示活动结束时间，因此固定使用手动日期。
        var isHyakki = goalOption?.Name?.StartsWith("HK_", StringComparison.Ordinal) == true;
        if (!isHyakki && IsSwitchEnabled(datePlanOption) && timeMode?.Index != 1
            && (timeMode != null || FindBySuffix(dateSubOptions, "计划开始日期") == null))
        {
            return ActivityGoalPtSettings.ParseAuto(IsSwitchEnabled(goalOption),
                ReadData(totalGoalOption, "total_goal"),
                ReadData(FindBySuffix(timeMode?.SubOptions, "活动持续天数"), "duration_days") ?? "14");
        }
        if (timeMode != null)
            dateSubOptions = timeMode.SubOptions;

        return ActivityGoalPtSettings.Parse(
            IsSwitchEnabled(goalOption) ? ["Yes"] : null,
            ReadData(totalGoalOption, "total_goal"),
            IsSwitchEnabled(datePlanOption) ? ["Yes"] : null,
            ReadData(FindBySuffix(dateSubOptions, "计划开始日期"), "start_date"),
            ReadData(FindBySuffix(dateSubOptions, "计划截至日期"), "end_date"));
    }

    /// <summary>
    /// 按名称后缀查找选项，兼容各任务自己的选项前缀。
    /// </summary>
    private static MaaInterface.MaaInterfaceSelectOption? FindBySuffix(
        IEnumerable<MaaInterface.MaaInterfaceSelectOption>? options, string suffix)
        => options?.FirstOrDefault(option =>
            (option.Name ?? string.Empty).EndsWith(suffix, StringComparison.Ordinal));

    private static string? ReadData(MaaInterface.MaaInterfaceSelectOption? option, string key) =>
        option?.Data?.TryGetValue(key, out var value) == true ? value : null;

    /// <summary>
    /// 判断 switch 选项是否处于开启状态。switch 以 cases 的索引保存选择，索引 0 为关闭。
    /// </summary>
    private static bool IsSwitchEnabled(MaaInterface.MaaInterfaceSelectOption? option) =>
        option?.Index > 0 || option?.SelectedCases?.Contains("Yes") == true;
}
