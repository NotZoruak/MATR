using MaaFramework.Binding;
using MaaFramework.Binding.Custom;
using MFAAvalonia.Extensions.MaaFW;
using MFAAvalonia.Extensions.MaaFW.Custom;
using MFAAvalonia.Helper;
using System;
using System.Collections.Generic;
using System.Linq;

namespace MFAAvalonia.Extensions.MaaFW.Custom;

/// <summary>远征批量派遣的状态扫描、队列检查和目标地图校验。</summary>
public sealed class ExpeditionBatchRecognition : IMaaCustomRecognition
{
    private static readonly int[][] TeamStatusRois =
    [
        [166, 38, 159, 31],
        [166, 152, 159, 31],
        [166, 268, 159, 31],
        [166, 383, 159, 31],
        [166, 498, 159, 31]
    ];

    public string Name { get; set; } = nameof(ExpeditionBatchRecognition);

    public bool Analyze<T>(T context, in AnalyzeArgs args, in AnalyzeResults results) where T : IMaaContext
    {
        try
        {
            ActionParamHelper.ThrowIfStopping(context);
            var mode = (string?)ActionParamHelper.Parse(args.RecognitionParam)["mode"] ?? "scan";
            var processor = MaaProcessor.ResolveByTasker(context.Tasker);
            if (processor == null)
            {
                LoggerHelper.Warning("[远征批次] 无法定位执行实例，识别未命中");
                return false;
            }

            var state = processor.LogisticsState.Batch;
            return mode switch
            {
                "scan" => Scan(context, processor, state),
                "pending" => CheckPending(state),
                "map" => VerifySelectedMap(context, processor, state),
                "team" => VerifySelectedTeam(context, state),
                _ => false
            };
        }
        catch (MaaStopException)
        {
            return false;
        }
        catch (Exception exception)
        {
            LoggerHelper.Error($"[远征批次] 识别异常：{exception.Message}");
            return false;
        }
    }

    private static bool Scan<T>(
        T context,
        MaaProcessor processor,
        ExpeditionBatchState state) where T : IMaaContext
    {
        using var image = context.GetImage();
        if (image == null)
        {
            state.Reset();
            LoggerHelper.Warning("[远征批次] 队伍状况截图失败，本批不派遣");
            return false;
        }

        var candidates = new List<int>();
        for (var team = 1; team <= 5; team++)
        {
            var roi = TeamStatusRois[team - 1];
            var statusText = context.GetText(roi[0], roi[1], roi[2], roi[3], image, onlyRec: true);
            var mapIndex = processor.GetLogisticsTeamMapIndex(TeamToConfigName(team)) ?? 0;
            if (!ExpeditionBatchState.IsDispatchable(statusText, mapIndex))
                continue;

            candidates.Add(team);
            LoggerHelper.Info($"[远征批次] 部队{team}可派遣，目标地图{FormatMap(mapIndex)}");
        }

        state.LoadCandidates(candidates);
        if (candidates.Count == 0)
        {
            LoggerHelper.Info("[远征批次] 未发现可派遣队伍");
            return false;
        }

        LoggerHelper.Info($"[远征批次] 本批待派队伍：{string.Join("、", candidates)}");
        return true;
    }

    private static bool CheckPending(ExpeditionBatchState state)
    {
        var pending = state.HasPending;
        LoggerHelper.Info(pending
            ? $"[远征批次] 继续派遣，当前部队{state.CurrentTeam}"
            : "[远征批次] 本批全部派遣完成");
        return pending;
    }

    private static bool VerifySelectedMap<T>(
        T context,
        MaaProcessor processor,
        ExpeditionBatchState state) where T : IMaaContext
    {
        var team = state.CurrentTeam;
        if (team is < 1 or > 5)
            return false;

        var mapIndex = processor.GetLogisticsTeamMapIndex(TeamToConfigName(team)) ?? 0;
        if (mapIndex <= 0)
            return false;

        var target = ExpeditionBatchState.DescribeMap(mapIndex);
        using var image = context.GetImage();
        if (image == null)
            return false;

        using var eraHitDetail = context.RunRecognition(
            ExpeditionBatchState.CreateEraOcrNode(target),
            image);
        var eraHit = eraHitDetail?.IsHit() == true;
        using var regionHitDetail = context.RunRecognition(
            ExpeditionBatchState.CreateRegionOcrNode(target),
            image);
        var regionHit = regionHitDetail?.IsHit() == true;

        LoggerHelper.Info(
            $"[远征批次] 部队{team}目标地图{FormatMap(mapIndex)}，" +
            $"时代{target.EraText}={(eraHit ? "已选中" : "未选中")}，" +
            $"地域{target.RegionText}={(regionHit ? "已选中" : "未选中")}");
        return eraHit && regionHit;
    }

    private static bool VerifySelectedTeam<T>(
        T context,
        ExpeditionBatchState state) where T : IMaaContext
    {
        var team = state.CurrentTeam;
        if (team is < 1 or > 5)
            return false;

        using var image = context.GetImage();
        if (image == null)
            return false;

        using var selectedDetail = context.RunRecognition(
            ExpeditionBatchState.CreateSelectedTeamNode(team),
            image);
        var selected = selectedDetail?.IsHit() == true;
        LoggerHelper.Info($"[远征批次] 部队{team}按钮{(selected ? "已确认" : "尚未确认")}");
        return selected;
    }

    private static string TeamToConfigName(int team) => team switch
    {
        1 => "部队一",
        2 => "部队二",
        3 => "部队三",
        4 => "部队四",
        5 => "部队五",
        _ => $"部队{team}"
    };

    private static string FormatMap(int mapIndex)
    {
        var target = ExpeditionBatchState.DescribeMap(mapIndex);
        return $"{target.Era}-{target.Region}";
    }
}
