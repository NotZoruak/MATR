using MaaFramework.Binding;
using MaaFramework.Binding.Custom;
using MFAAvalonia.Extensions.MaaFW;
using MFAAvalonia.Helper;
using Newtonsoft.Json.Linq;
using System;

namespace MFAAvalonia.Extensions.MaaFW.Custom;

/// <summary>
/// 远征派遣打点：写入 GUI 日志与工作记录词表。
///
/// 日志与地图名称都取执行任务那个实例的配置，与同步后勤的管线合并保持同一数据源；
/// 多实例下按「当前激活实例」记录会把派遣记录写到别的实例。
/// </summary>
public class DispatchLogAction : IMaaCustomAction
{
    public string Name { get; set; } = nameof(DispatchLogAction);

    private int? _markedTeam;

    public bool Run<T>(T context, in RunArgs args, in RunResults results) where T : IMaaContext
    {
        var json = ActionParamHelper.Parse(args.ActionParam);
        var mode = (string?)json["mode"];

        if (mode == "mark")
        {
            int team = (int?)json["team"] ?? 0;
            if (team == 0)
                team = MaaProcessor.ResolveByTasker(context.Tasker)?.LogisticsState.Batch.CurrentTeam ?? 0;
            _markedTeam = team;
            if (team > 0)
                FlowerStateTracker.BeginTeam(team);
            return true;
        }

        if (mode == "log")
        {
            var processor = MaaProcessor.ResolveByTasker(context.Tasker);
            int team = _markedTeam
                ?? processor?.LogisticsState.Batch.CurrentTeam
                ?? 0;
            _markedTeam = null;
            string message;

            if (team == 0)
            {
                message = "[远征派遣] 派出远征队伍";
                Log(context, message, "[后勤] 派遣远征 派出远征队伍");
            }
            else
            {
                string teamLabel = TeamToLabel(team);
                string mapLabel = ReadMapLabel(context, team);
                message = $"[远征派遣] {teamLabel} → {mapLabel}";
                // 文件日志保留词表格式，供工作记录解析器识别。
                Log(context, message, $"[后勤] 派遣远征 {teamLabel}已派遣至 {mapLabel}");
                processor?.RecordExternalNotificationEvent("远征", mapLabel);
                processor?.LogisticsState.Batch.CompleteCurrent();
            }

            return true;
        }

        return true;
    }

    /// <summary>把记录写到执行任务那个实例的日志里；定位不到时不写入其他实例。</summary>
    private static void Log<T>(T context, string message, string fileMessage) where T : IMaaContext
    {
        LoggerHelper.Info(fileMessage);
        try
        {
            var processor = MaaProcessor.ResolveByTasker(context.Tasker);
            processor?.AddLog(message);
        }
        catch
        {
            // 静默忽略，确保不影响流水线执行
        }
    }

    private static string TeamToLabel(int team) => $"部队{team}";

    private static string TeamToConfigName(int team) => team switch
    {
        1 => "部队一",
        2 => "部队二",
        3 => "部队三",
        4 => "部队四",
        5 => "部队五",
        _ => $"部队{team}"
    };

    /// <summary>读取该部队的目的地文本；休息显示为「休息」，读不到时显示为「??」。</summary>
    private static string ReadMapLabel<T>(T context, int team) where T : IMaaContext
    {
        var processor = MaaProcessor.ResolveByTasker(context.Tasker);
        int? mapIndex = processor?.GetLogisticsTeamMapIndex(TeamToConfigName(team));

        if (mapIndex == null)
            return "??";
        if (mapIndex <= 0)
            return "休息";

        int index = mapIndex.Value;
        int era = (index - 1) / 4 + 1;
        int region = (index - 1) % 4 + 1;
        return $"{era}-{region}";
    }

}
