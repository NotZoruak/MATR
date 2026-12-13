using MaaFramework.Binding;
using MaaFramework.Binding.Custom;
using MFAAvalonia.Extensions.MaaFW;
using MFAAvalonia.Extensions.MaaFW.Custom;
using MFAAvalonia.Helper;
using System;

namespace MFAAvalonia.Extensions.MaaFW.Custom;

/// <summary>远征批量派遣中的地图点击和部队按钮点击。</summary>
public sealed class ExpeditionBatchAction : IMaaCustomAction
{
    private static readonly int[][] EraTargets =
    [
        [276, 188, 37, 39],
        [469, 178, 50, 40],
        [661, 183, 50, 35],
        [891, 190, 50, 36],
        [1078, 191, 45, 34]
    ];

    private static readonly int[][] RegionTargets =
    [
        [173, 365, 97, 96],
        [487, 373, 84, 113],
        [767, 370, 81, 115],
        [1098, 368, 67, 79]
    ];

    private static readonly int[][] TeamTargets =
    [
        [157, 93, 1, 1],
        [276, 94, 1, 1],
        [405, 91, 1, 1],
        [522, 89, 1, 1],
        [638, 91, 1, 1]
    ];

    public string Name { get; set; } = nameof(ExpeditionBatchAction);

    public bool Run<T>(T context, in RunArgs args, in RunResults results) where T : IMaaContext
    {
        try
        {
            ActionParamHelper.ThrowIfStopping(context);
            var stage = (string?)ActionParamHelper.Parse(args.ActionParam)["stage"] ?? "map";
            var processor = MaaProcessor.ResolveByTasker(context.Tasker);
            var state = processor?.LogisticsState.Batch;
            var team = state?.CurrentTeam ?? 0;
            if (processor == null || state == null || team is < 1 or > 5)
            {
                LoggerHelper.Warning("[远征批次] 无法取得当前待派队伍");
                return false;
            }

            if (stage == "team")
            {
                ClickCenter(context, TeamTargets[team - 1]);
                ActionParamHelper.SleepWithStopCheck(context, 500);
                ClickCenter(context, TeamTargets[team - 1]);
                FlowerStateTracker.BeginTeam(team);
                LoggerHelper.Info($"[远征批次] 已选择部队{team}");
                return true;
            }

            var mapIndex = processor.GetLogisticsTeamMapIndex(TeamToConfigName(team)) ?? 0;
            if (mapIndex <= 0)
                return false;

            var target = ExpeditionBatchState.DescribeMap(mapIndex);
            ClickCenter(context, EraTargets[target.Era - 1]);
            ClickCenter(context, RegionTargets[target.Region - 1]);
            LoggerHelper.Info(
                $"[远征批次] 部队{team}点击目标地图{target.Era}-{target.Region}，" +
                $"等待选中校验");
            return true;
        }
        catch (MaaStopException)
        {
            LoggerHelper.Info("[远征批次] 手动停止");
            return false;
        }
        catch (Exception exception)
        {
            LoggerHelper.Error($"[远征批次] 动作异常：{exception.Message}");
            return false;
        }
    }

    private static void ClickCenter<T>(T context, int[] target) where T : IMaaContext
        => context.ClickWithProgress(
            target[0] + target[2] / 2,
            target[1] + target[3] / 2);

    private static string TeamToConfigName(int team) => team switch
    {
        1 => "部队一",
        2 => "部队二",
        3 => "部队三",
        4 => "部队四",
        5 => "部队五",
        _ => $"部队{team}"
    };
}
