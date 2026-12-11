using MaaFramework.Binding;
using MaaFramework.Binding.Buffers;
using MFAAvalonia.Helper;
using System;
using System.Collections.Generic;
using System.Linq;

namespace MFAAvalonia.Extensions.MaaFW.Custom;

/// <summary>
/// 远征编队成员名条的公共读取逻辑。OCR 偶尔会把完整刀名截成单字，
/// 因此连续抓取多帧，只有整队成员都能解析出唯一刀帐名称时才返回结果。
/// </summary>
public static class ExpeditionRosterReader
{
    public const int MaxReadAttempts = 4;

    internal const int SuppressedOcrFailureAttempts = 3;

    internal const int RetryDelayMilliseconds = 250;

    private static readonly int[][] MemberRois =
    [
        [575, 180, 217, 31], [575, 276, 217, 31], [575, 369, 218, 32],
        [576, 464, 217, 32], [576, 558, 217, 32], [576, 654, 217, 32]
    ];

    /// <summary>
    /// 连续读取成员名条，直到某一帧能完整解析全部非空成员；多帧都无法确认时返回 null。
    /// </summary>
    public static List<string>? ReadResolvedRoster<T>(T context, int team) where T : IMaaContext
    {
        return RetryUntilAvailable(
            MaxReadAttempts,
            attempt =>
            {
                ActionParamHelper.ThrowIfStopping(context);

                using var image = context.GetImage();
                if (image == null)
                {
                    LoggerHelper.Warning(
                        $"[远征编队] 部队{team}成员第{attempt + 1}/{MaxReadAttempts}次截图失败，将继续重试");
                    return null;
                }

                if (!IsExpeditionTeamPage(context, image))
                {
                    LoggerHelper.Warning(
                        $"[远征编队] 部队{team}成员第{attempt + 1}/{MaxReadAttempts}次读取时不在远征部队选择页面，将继续重试");
                    return null;
                }

                var recognizedMembers = ReadMembers(context, image);
                if (TryResolveMembers(
                        recognizedMembers,
                        FormationContext.ResolveSwordName,
                        out var resolvedMembers,
                        out var unreadableMembers))
                    return resolvedMembers;

                if (ShouldReportOcrFailure(attempt))
                {
                    LoggerHelper.Warning(
                        $"[远征编队] 部队{team}成员第{attempt + 1}/{MaxReadAttempts}次 OCR 不完整：{string.Join("、", unreadableMembers)}");
                }
                return null;
            },
            _ => ActionParamHelper.SleepWithStopCheck(context, RetryDelayMilliseconds));
    }

    /// <summary>
    /// 将一帧 OCR 名条解析为刀帐标准名。任一非空文本无法唯一解析时返回 false。
    /// </summary>
    internal static bool TryResolveMembers(
        IReadOnlyList<string> recognizedMembers,
        Func<string, string?> resolveSwordName,
        out List<string> resolvedMembers,
        out List<string> unreadableMembers)
    {
        resolvedMembers = [];
        unreadableMembers = [];

        foreach (var recognizedMember in recognizedMembers)
        {
            var text = (recognizedMember ?? string.Empty).Trim();
            if (text.Length == 0)
            {
                resolvedMembers.Add(string.Empty);
                continue;
            }

            var resolvedName = resolveSwordName(text);
            if (resolvedName == null)
            {
                unreadableMembers.Add(text);
                continue;
            }

            resolvedMembers.Add(resolvedName);
        }

        if (unreadableMembers.Count == 0)
            return true;

        resolvedMembers = [];
        return false;
    }

    /// <summary>
    /// 最多执行指定次数的读取，首次得到非空结果时立即返回；失败结果之间执行重试等待。
    /// </summary>
    internal static T? RetryUntilAvailable<T>(
        int maxAttempts,
        Func<int, T?> readAttempt,
        Action<int>? waitBeforeRetry = null) where T : class
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxAttempts, 1);

        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            var result = readAttempt(attempt);
            if (result != null)
                return result;

            if (attempt + 1 < maxAttempts)
                waitBeforeRetry?.Invoke(attempt);
        }

        return null;
    }

    /// <summary>判断当前 OCR 失败是否已经达到需要写入 Warning 的重试次数。</summary>
    internal static bool ShouldReportOcrFailure(int attempt)
        => attempt + 1 > SuppressedOcrFailureAttempts;

    private static bool IsExpeditionTeamPage<T>(T context, IMaaImageBuffer image) where T : IMaaContext
    {
        var title = context.GetText(564, 5, 152, 49, image) ?? string.Empty;
        return title.Contains("部队选择", StringComparison.Ordinal);
    }

    private static List<string> ReadMembers<T>(T context, IMaaImageBuffer image) where T : IMaaContext
        => MemberRois
            .Select(roi => (context.GetText(roi[0], roi[1], roi[2], roi[3], image) ?? string.Empty).Trim())
            .ToList();
}
