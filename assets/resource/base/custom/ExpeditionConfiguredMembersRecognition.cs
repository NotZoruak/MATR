using MaaFramework.Binding;
using MaaFramework.Binding.Custom;
using MFAAvalonia.Extensions.MaaFW;
using MFAAvalonia.Extensions.MaaFW.Custom;
using MFAAvalonia.Helper;
using System;
using System.Collections.Generic;
using System.Linq;

namespace MFAAvalonia.Extensions.MaaFW.Custom;

/// <summary>识别当前远征队是否与配置名单完全一致。</summary>
public sealed class ExpeditionConfiguredMembersRecognition : IMaaCustomRecognition
{
    public string Name { get; set; } = nameof(ExpeditionConfiguredMembersRecognition);

    public bool Analyze<T>(T context, in AnalyzeArgs args, in AnalyzeResults results) where T : IMaaContext
    {
        try
        {
            ActionParamHelper.ThrowIfStopping(context);
            var param = ActionParamHelper.Parse(args.RecognitionParam);
            var team = param["team"]?.ToObject<int>() ?? 0;
            var processor = MaaProcessor.ResolveByTasker(context.Tasker);
            if (team == 0)
                team = processor?.LogisticsState.Batch.CurrentTeam ?? 0;
            var configured = SplitNames(
                (string?)param["members"]
                ?? processor?.GetLogisticsTeamMembers(TeamToConfigName(team)));
            if (team is < 1 or > 5 || configured.Count == 0)
                return true;

            var current = ExpeditionRosterReader.ReadResolvedRoster(context, team);
            if (current == null)
                return false;

            var currentMembers = current
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .ToList();
            bool matches = currentMembers.Count == configured.Count
                && configured.All(name => currentMembers.Contains(name, StringComparer.Ordinal));
            if (matches)
            {
                LoggerHelper.Info($"[远征编队] 部队{team}成员符合配置");
            }
            else
            {
                var currentText = currentMembers.Count == 0 ? "（空）" : string.Join("、", currentMembers);
                var configuredText = string.Join("、", configured);
                var message = $"部队{team}成员与配置名单不符，开始编队。名单：{configuredText}；当前：{currentText}";
                LoggerHelper.Info($"[远征编队] {message}");
            }
            return matches;
        }
        catch (Exception exception)
        {
            LoggerHelper.Warning($"[远征编队] 成员识别不确定，交由安全复核处理：{exception.Message}");
            return false;
        }
    }

    internal static List<string> SplitNames(string? value)
        => (value ?? string.Empty).Split(new[] { '，', ',' }, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.Ordinal)
            .ToList();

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
