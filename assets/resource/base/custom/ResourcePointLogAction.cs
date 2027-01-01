using MaaFramework.Binding;
using MaaFramework.Binding.Custom;
using MFAAvalonia.Extensions;
using MFAAvalonia.Extensions.MaaFW;
using MFAAvalonia.Helper;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace MFAAvalonia.Extensions.MaaFW.Custom;

public class ResourcePointLogAction : IMaaCustomAction
{
    // 缺省等待上限与各枢纽 pipeline 的 timeout(120 秒)取齐:奖励弹窗在此期间未消失即判定卡死,
    // 动作返回 false 交给 node 的 on_error 走卡死重启,不再让主循环重复命中同一弹窗
    private const int DefaultWaitTimeout = 120000;
    private const double ResourcePointThreshold = 0.8;

    public string Name { get; set; } = nameof(ResourcePointLogAction);

    public bool Run<T>(T context, in RunArgs args, in RunResults results) where T : IMaaContext
    {
        var json = ActionParamHelper.Parse(args.ActionParam);
        var rois = ParseRois(json);
        var expected = (string?)json["expected"] ?? "获得";
        var detectTimeout = Math.Max(0, (int?)json["detect_timeout"] ?? 2500);
        var timeout = Math.Max(1000, (int?)json["timeout"] ?? DefaultWaitTimeout);
        var pollInterval = Math.Max(50, (int?)json["poll_interval"] ?? 200);
        // task 参数决定打点前缀（合战场/地下城）；缺省回退旧前缀 [资源点]
        var task = (string?)json["task"] ?? string.Empty;
        var prefix = string.IsNullOrWhiteSpace(task) ? "[资源点]" : $"[{task}]";

        // OCR node 命中时优先保留其原始结果，避免弹窗转场导致二次截图错过文字。
        // 多行奖励必须分别识别，不能复用跨行入口 OCR 的合并结果。
        var text = rois.Count == 1 ? ReadRecognitionText(args) : string.Empty;
        if (ContainsExpected(text, expected))
            LoggerHelper.Info($"[资源点] 复用入口 OCR 结果: {text}");
        if (!ContainsExpected(text, expected))
            text = ReadText(context, rois);

        // 共有模板命中后，奖励文字可能稍晚出现；在限定窗口内持续 OCR。
        var detectStart = System.DateTime.UtcNow;
        while (!ContainsExpected(text, expected) &&
               (System.DateTime.UtcNow - detectStart).TotalMilliseconds < detectTimeout)
        {
            ActionParamHelper.ThrowIfStopping(context);
            ActionParamHelper.SleepWithStopCheck(context, pollInterval);
            text = ReadText(context, rois);
        }

        if (!ContainsExpected(text, expected))
        {
            LoggerHelper.Info($"[资源点] {detectTimeout}ms 内未识别到“{expected}”，交由后续识别处理");
            return true;
        }

        var bestText = ContainsExpected(text, expected) ? text : string.Empty;
        var bestParts = ResourcePointRewardParser.Parse(bestText).Count;

        // 弹窗存活期内持续读，保留更完整的资源数量，避免消失动画的残缺读数覆盖完整结果。
        var closed = false;
        var absentFrames = 0;
        var startTime = System.DateTime.UtcNow;
        // 等待期间登记智能等待窗口，避免卡死重启监控把这段正常等待判成模拟器无响应
        var waitTracker = MaaProcessor.ResolveByTasker(context.Tasker)?.LogisticsState.Wait;
        if (waitTracker == null)
            LoggerHelper.Warning("[等待窗口] 无法定位执行实例，跳过等待窗口登记");
        var ownWaitWindow = waitTracker != null && !waitTracker.IsInWaitWindow();
        if (ownWaitWindow)
            waitTracker!.BeginWait(System.DateTime.Now.AddMilliseconds(timeout));
        try
        {
            while ((System.DateTime.UtcNow - startTime).TotalMilliseconds < timeout)
            {
                ActionParamHelper.ThrowIfStopping(context);
                ActionParamHelper.SleepWithStopCheck(context, pollInterval);

                var current = ReadText(context, rois, expected, out var hasTemplate);
                absentFrames = ResourcePointRewardParser.CountAbsentFrames(ContainsExpected(current, expected), hasTemplate, absentFrames);
                if (absentFrames >= 2)
                {
                    closed = true;
                    break;
                }

                if (ContainsExpected(current, expected) && ResourcePointRewardParser.IsMoreComplete(bestText, current))
                {
                    bestText = current;
                    bestParts = ResourcePointRewardParser.Parse(current).Count;
                    LoggerHelper.Info($"[资源点] 更新更完整的奖励读数: {bestText}");
                }
            }
        }
        finally
        {
            if (ownWaitWindow)
                waitTracker!.Clear();
        }

        if (bestParts == 0)
        {
            // 只读到资源名、没读到数量时不能编造数值。这里用 Info 而不是 Warning：
            // Warning 档词条会被工作记录收进「特殊情况」，而这是打点侧的内部兜底。
            LoggerHelper.Info($"[资源点] 未读到奖励数量，跳过本次打点: {bestText}");
        }
        else
        {
            LoggerHelper.Info($"[资源点] OCR 稳定识别结果: {bestText}");
            LogGained(context, prefix, bestText);
        }

        // 弹窗未消失前回枢纽会被再次命中并重复打点，因此一直等它收起再返回；
        // 超时未收起说明画面卡死，交给 node 的 on_error 处理
        if (!closed)
        {
            LoggerHelper.Warning($"[资源点] 奖励弹窗未消失（等待 {timeout}ms 超时），交由 on_error 处理卡死");
            return false;
        }

        LoggerHelper.Info("[资源点] 连续两帧确认奖励文字与资源点模板均消失，结束等待");
        return true;
    }

    // 奖励文字是否已经读到；expected 为识别判据，与识别 node 的 expected 必须一致
    private static bool ContainsExpected(string text, string expected) =>
        text.Replace(" ", string.Empty).Contains(expected, System.StringComparison.Ordinal);

    // OCR node 的识别详情能保留触发动作的那一帧；模板入口则没有 OCR 结果。
    private static string ReadRecognitionText(in RunArgs args)
    {
        var detail = args.RecognitionDetail;
        if (detail?.Detail is not { Length: > 0 } raw)
            return string.Empty;

        try
        {
            var token = JToken.Parse(raw);
            if (token is JArray results)
            {
                var texts = new List<string>();
                foreach (var result in results)
                {
                    if (!string.Equals((string?)result["algorithm"], "OCR", StringComparison.Ordinal))
                        continue;

                    var text = ReadOcrText(result.SelectToken("detail"));
                    if (!string.IsNullOrWhiteSpace(text))
                        texts.Add(text);
                }

                return string.Join("\n", texts);
            }

            return ReadOcrText(token);
        }
        catch (JsonException)
        {
            return string.Empty;
        }
    }

    // 把 OCR 文本（如「获得木炭×20」）转成打点格式「木炭x20」，多个资源以空格分隔
    private static void LogGained<T>(T context, string prefix, string text) where T : IMaaContext
    {
        var parts = ResourcePointRewardParser.Parse(text);
        if (parts.Count == 0)
            return;

        LoggerHelper.Info($"{prefix} 资源点获取 {string.Join(" ", parts)}");
        var processor = ActionParamHelper.ResolveOwnerProcessor(context);
        foreach (var part in parts)
        {
            var separator = part.LastIndexOf('x');
            if (separator <= 0 || !int.TryParse(part[(separator + 1)..], out var count))
                continue;

            processor?.RecordExternalNotificationResource(part[..separator], count);
        }
    }

    private static string ReadText<T>(T context, IReadOnlyList<int[]> rois) where T : IMaaContext
        => ReadText(context, rois, null, out _);

    private static string ReadText<T>(T context, IReadOnlyList<int[]> rois, string? expected, out bool? hasTemplate) where T : IMaaContext
    {
        hasTemplate = null;
        using var image = context.GetImage();
        if (image == null)
            return string.Empty;

        var texts = new List<string>();
        for (var index = 0; index < rois.Count; index++)
        {
            var taskModel = new MaaNode
            {
                Name = rois.Count == 1 ? "ResourcePointOCR" : $"ResourcePointOCR{index + 1}",
                Recognition = "OCR",
                // 每一行使用独立裁剪区域，避免文字检测框跨行合并奖励。
                OnlyRec = true,
                Roi = rois[index]
            };
            using var detail = context.RunRecognition(taskModel, image);
            var query = string.IsNullOrWhiteSpace(detail?.Detail) ? null
                : JsonConvert.DeserializeObject<MaaExtensions.RecognitionQuery>(detail.Detail);
            var text = ReadOcrText(query);
            if (!string.IsNullOrWhiteSpace(text))
                texts.Add(text);
        }

        var combinedText = string.Join("\n", texts);
        if (expected != null && !ContainsExpected(combinedText, expected))
        {
            // 在同一张截图上核对既有资源点标志，避免 OCR 短暂空读被当成弹窗消失。
            using var marker = context.RunRecognition(new MaaNode
            {
                Name = "ResourcePointVisible",
                Recognition = "TemplateMatch",
                Roi = new int[] { 1125, 577, 33, 26 },
                Template = new List<string> { "templates/Common/drop/资源点.png" },
                Threshold = new List<double> { ResourcePointThreshold },
                GreenMask = true
            }, image);
            if (!string.IsNullOrWhiteSpace(marker?.Detail))
            {
                var markerQuery = JsonConvert.DeserializeObject<MaaExtensions.RecognitionQuery>(marker.Detail);
                hasTemplate = markerQuery?.Best != null;
            }
        }
        return combinedText;
    }

    // 合并 OCR 的全部文本行；仅在没有逐行结果时回退到 best。
    private static string ReadOcrText(MaaExtensions.RecognitionQuery? query)
    {
        if (query?.All is { Count: > 0 } results)
        {
            var texts = new List<string>();
            foreach (var result in results)
            {
                if (!string.IsNullOrWhiteSpace(result.Text))
                    texts.Add(result.Text);
            }

            if (texts.Count > 0)
                return string.Join("\n", texts);
        }

        return query?.Best?.Text ?? string.Empty;
    }

    // 兼容单识别和 Or 识别详情中的 OCR 明细结构。
    private static string ReadOcrText(JToken? token)
    {
        if (token == null)
            return string.Empty;

        var texts = new List<string>();
        if (token.SelectToken("all") is JArray results)
        {
            foreach (var result in results)
            {
                var text = (string?)result["text"];
                if (!string.IsNullOrWhiteSpace(text))
                    texts.Add(text);
            }
        }

        if (texts.Count > 0)
            return string.Join("\n", texts);

        return (string?)token.SelectToken("best.text") ?? string.Empty;
    }

    private static int[] ParseRoi(JArray roi)
    {
        if (roi.Count != 4)
            throw new System.Exception("资源点 OCR ROI 必须是 [x, y, w, h]");
        return roi.ToObject<int[]>()!;
    }

    private static IReadOnlyList<int[]> ParseRois(JObject json)
    {
        if (json["rois"] is JArray roiArray)
        {
            if (roiArray.Count == 0)
                throw new System.Exception("资源点 OCR ROI 列表不能为空");

            var rois = new List<int[]>(roiArray.Count);
            foreach (var token in roiArray)
            {
                if (token is not JArray roi)
                    throw new System.Exception("资源点 OCR ROI 列表中的每一项都必须是 [x, y, w, h]");
                rois.Add(ParseRoi(roi));
            }
            return rois;
        }

        return
        [
            ParseRoi(json["roi"] as JArray ?? throw new System.Exception("资源点 OCR ROI 缺失"))
        ];
    }
}

// 注意：CustomClassLoader 对 custom 目录中的每个 .cs 文件单独编译成独立程序集，
// 跨文件引用会导致编译失败、action 无法注册，因此本辅助类必须与 action 同文件定义。
// 资源点奖励解析：把 OCR 文本（如「获得木炭×20」）转成打点格式「木炭x20」，多个资源以空格分隔
internal static class ResourcePointRewardParser
{
    private static readonly IReadOnlyDictionary<string, string> ResourceNameMappings =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["末炭"] = "木炭",
            ["冷材"] = "冷却材"
        };

    // 先比较资源条数，再比较数量的总位数；完整度相同时保留已有读数，不取数值最大值。
    public static bool IsMoreComplete(string previous, string current)
    {
        var oldParts = Parse(previous);
        var newParts = Parse(current);
        if (oldParts.Count != newParts.Count)
            return newParts.Count > oldParts.Count;
        var oldDigits = 0;
        var newDigits = 0;
        foreach (var part in oldParts)
            oldDigits += part.Length - part.LastIndexOf('x') - 1;
        foreach (var part in newParts)
            newDigits += part.Length - part.LastIndexOf('x') - 1;
        return newDigits > oldDigits;
    }

    // 截图或识别详情缺失属于未知状态，不能作为弹窗消失的证据。
    public static int CountAbsentFrames(bool hasText, bool? hasTemplate, int previous) =>
        !hasText && hasTemplate == false ? previous + 1 : 0;

    public static IReadOnlyList<string> Parse(string text)
    {
        var parts = new List<string>();
        // OCR 可能把乘号识别为全角乘号或半角字母 x/X，甚至混出「x×65」这类变体（如「获得玉钢x×65」），
        // 因此乘号段允许连续出现多个 [×xX]。
        var matches = Regex.Matches(text, @"获得\s*(?<name>[^×xX\s]+)\s*(?:[×xX]\s*)+(?<count>\d+)");
        foreach (Match match in matches)
        {
            var rawName = match.Groups["name"].Value;
            var name = ResourceNameMappings.GetValueOrDefault(rawName, rawName);
            parts.Add($"{name}x{match.Groups["count"].Value}");
        }

        // 资源点中的委托符固定只会掉落一个；数量末位被 OCR 截断时按该规则补全。
        if (parts.Count == 0 && Regex.IsMatch(text, @"获得\s*委托符\s*[×xX]+\s*$"))
            parts.Add("委托符x1");

        return parts;
    }
}
