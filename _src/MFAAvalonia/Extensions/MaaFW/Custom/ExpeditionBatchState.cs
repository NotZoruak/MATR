using MFAAvalonia.Extensions.MaaFW;
using System;
using System.Collections.Generic;
using System.Linq;

namespace MFAAvalonia.Extensions.MaaFW.Custom;

/// <summary>保存一次后勤任务内的远征批次队列和当前队伍。</summary>
public sealed class ExpeditionBatchState
{
    private readonly object _sync = new();
    private readonly List<int> _pendingTeams = [];

    /// <summary>当前正在处理的队伍；没有待派队伍时为 0。</summary>
    public int CurrentTeam
    {
        get
        {
            lock (_sync)
                return _pendingTeams.Count > 0 ? _pendingTeams[0] : 0;
        }
    }

    /// <summary>是否还有尚未派遣完成的队伍。</summary>
    public bool HasPending
    {
        get
        {
            lock (_sync)
                return _pendingTeams.Count > 0;
        }
    }

    /// <summary>用新扫描结果替换队列，并保持部队一至部队五的固定顺序。</summary>
    public void LoadCandidates(IEnumerable<int> teams)
    {
        var candidates = teams
            .Where(team => team is >= 1 and <= 5)
            .Distinct()
            .Order()
            .ToList();

        lock (_sync)
        {
            _pendingTeams.Clear();
            _pendingTeams.AddRange(candidates);
        }
    }

    /// <summary>派遣日志成功后推进到下一支队伍。</summary>
    public void CompleteCurrent()
    {
        lock (_sync)
        {
            if (_pendingTeams.Count > 0)
                _pendingTeams.RemoveAt(0);
        }
    }

    /// <summary>清空队列；任务重跑时由实例状态整体替换。</summary>
    public void Reset()
    {
        lock (_sync)
            _pendingTeams.Clear();
    }

    /// <summary>保持现有“包含机或队员”的空闲判定，并排除休息队伍。</summary>
    public static bool IsDispatchable(string? statusText, int mapIndex)
    {
        if (mapIndex <= 0 || string.IsNullOrWhiteSpace(statusText))
            return false;

        return statusText.Contains("机", StringComparison.Ordinal)
            || statusText.Contains("队员", StringComparison.Ordinal);
    }

    /// <summary>将 1 至 20 的远征地图序号转换为时代和地域。</summary>
    public static ExpeditionMapTarget DescribeMap(int mapIndex)
    {
        if (mapIndex is < 1 or > 20)
            throw new ArgumentOutOfRangeException(nameof(mapIndex), mapIndex, "远征地图序号必须在 1 至 20 之间");

        int era = (mapIndex - 1) / 4 + 1;
        int region = (mapIndex - 1) % 4 + 1;
        return new ExpeditionMapTarget(era, region, ToChineseNumeral(era), ToChineseNumeral(region));
    }

    /// <summary>创建时代单字 OCR 请求，固定使用 only_rec。</summary>
    public static MaaNode CreateEraOcrNode(ExpeditionMapTarget target) => new()
    {
        Name = $"ExpeditionBatchEra{target.Era}",
        Recognition = "OCR",
        OnlyRec = true,
        Roi = new List<int> { 808, 87, 30, 31 },
        Expected = new List<string> { target.EraText }
    };

    /// <summary>创建地域单字 OCR 请求，固定使用 only_rec。</summary>
    public static MaaNode CreateRegionOcrNode(ExpeditionMapTarget target) => new()
    {
        Name = $"ExpeditionBatchRegion{target.Region}",
        Recognition = "OCR",
        OnlyRec = true,
        Roi = new List<int> { 1022, 87, 30, 31 },
        Expected = new List<string> { target.RegionText }
    };

    /// <summary>创建当前部队按钮的选中颜色检查请求。</summary>
    public static MaaNode CreateSelectedTeamNode(int team)
    {
        if (team is < 1 or > 5)
            throw new ArgumentOutOfRangeException(nameof(team), team, "部队编号必须在 1 至 5 之间");

        int[] checkXs = [89, 210, 332, 453, 576];
        return new MaaNode
        {
            Name = $"ExpeditionBatchSelectedTeam{team}",
            Recognition = "ColorMatch",
            Lower = new List<int> { 179, 179, 179 },
            Upper = new List<int> { 199, 199, 199 },
            Threshold = 1.0,
            OrderBy = "Score",
            Roi = new List<int> { checkXs[team - 1], 109, 1, 1 },
            Count = 1
        };
    }

    private static string ToChineseNumeral(int value) => value switch
    {
        1 => "一",
        2 => "二",
        3 => "三",
        4 => "四",
        5 => "五",
        _ => throw new ArgumentOutOfRangeException(nameof(value), value, "时代和地域只能是一至五")
    };
}

/// <summary>远征目标地图的时代、地域和对应中文序号。</summary>
public readonly record struct ExpeditionMapTarget(int Era, int Region, string EraText, string RegionText);
