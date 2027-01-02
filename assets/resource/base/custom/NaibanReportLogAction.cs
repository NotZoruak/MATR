using Avalonia;
using Avalonia.Media.Imaging;
using MaaFramework.Binding;
using MaaFramework.Binding.Buffers;
using MaaFramework.Binding.Custom;
using MFAAvalonia.Configuration;
using MFAAvalonia.Extensions;
using MFAAvalonia.Extensions.MaaFW;
using MFAAvalonia.Extensions.MaaFW.Custom;
using MFAAvalonia.Helper;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace MFAAvalonia.Extensions.MaaFW.Custom;

/// <summary>
/// 通过模板、OCR 与背景颜色识别内番报告，记录四种结算状态并发送本地与外部通知。
/// </summary>
public class NaibanReportLogAction : IMaaCustomAction
{
    private static readonly int[] DefaultClickRoi = [569, 322, 138, 31];
    private static readonly int[] DefaultGoldLower = [170, 145, 90];
    private static readonly int[] DefaultGoldUpper = [255, 252, 220];
    private const string DefaultGrowthMarkerTemplate = "templates/Common/interruption/内番增长.png";
    private const string DefaultMaximumMarkerTemplate = "templates/Common/interruption/内番最大.png";
    private const double DefaultGoldMinimumRatio = 0.55;
    private static readonly TimeSpan DuplicateWindow = TimeSpan.FromSeconds(10);

    private string _lastSignature = "";
    private DateTime _lastEmittedAt;

    public string Name { get; set; } = nameof(NaibanReportLogAction);

    public bool Run<T>(T context, in RunArgs args, in RunResults results) where T : IMaaContext
    {
        var json = ActionParamHelper.Parse(args.ActionParam);
        var clickRoi = json["click"] is JArray click
            ? ParseRoi(click, "内番报告关闭区域")
            : DefaultClickRoi;
        var goldLower = json["gold_lower"] is JArray lower
            ? ParseColor(lower, "内番金色下限")
            : DefaultGoldLower;
        var goldUpper = json["gold_upper"] is JArray upper
            ? ParseColor(upper, "内番金色上限")
            : DefaultGoldUpper;
        var goldMinimumRatio = Math.Clamp((double?)json["gold_minimum_ratio"] ?? DefaultGoldMinimumRatio, 0.1, 1);
        var growthMarkerTemplate = json["growth_marker_template"]?.Value<string>()?.Trim()
            ?? DefaultGrowthMarkerTemplate;
        var growthMarkerThreshold = (double?)json["growth_marker_threshold"];
        var growthMarkerGreenMask = json["growth_marker_green_mask"]?.Value<bool>() ?? true;
        var maximumMarkerTemplate = json["maximum_marker_template"]?.Value<string>()?.Trim()
            ?? DefaultMaximumMarkerTemplate;
        var maximumMarkerThreshold = (double?)json["maximum_marker_threshold"];
        var maximumMarkerGreenMask = json["maximum_marker_green_mask"]?.Value<bool>() ?? true;

        try
        {
            var sections = ParseSections(json);
            if (sections.Count == 0)
            {
                LoggerHelper.Warning("[内番结果] 没有配置报告识别区域，跳过 OCR");
                return true;
            }

            using var image = context.GetImage();
            if (image == null)
            {
                LoggerHelper.Warning("[内番结果] 无法获取内番报告截图");
                return true;
            }

            using var bitmap = image.ToBitmap();
            if (bitmap == null)
            {
                LoggerHelper.Warning("[内番结果] 无法转换内番报告截图");
                return true;
            }

            var sectionTexts = new List<string>();
            foreach (var section in sections)
            {
                var swordTexts = new List<string>();
                foreach (var row in section.Rows)
                {
                    var nameText = Normalize(ReadText(context, image, row.NameRoi));
                    if (string.IsNullOrWhiteSpace(nameText))
                        continue;

                    var swordName = ResolveSwordName(nameText);
                    var statTexts = new List<string>();
                    foreach (var stat in row.Stats)
                    {
                        var marker = IsTemplateMarker(
                            context,
                            image,
                            stat.MarkerRoi,
                            growthMarkerTemplate,
                            growthMarkerThreshold,
                            growthMarkerGreenMask)
                            ? "+1"
                            : IsTemplateMarker(
                                context,
                                image,
                                stat.MarkerRoi,
                                maximumMarkerTemplate,
                                maximumMarkerThreshold,
                                maximumMarkerGreenMask)
                                ? "最大"
                                : ReadText(context, image, stat.MarkerRoi);
                        var golden = IsGoldenBackground(bitmap, stat.ColorRoi, goldLower, goldUpper, goldMinimumRatio);
                        var statText = NaibanReportResultParser.FormatStat(stat.Attribute, marker, golden);
                        if (NaibanReportResultParser.Classify(marker, golden) != NaibanReportGrowthKind.None)
                            statTexts.Add(statText);
                    }

                    swordTexts.Add(statTexts.Count == 0
                        ? $"{swordName} 无增长"
                        : $"{swordName} {string.Join("，", statTexts)}");
                }

                if (swordTexts.Count > 0)
                    sectionTexts.Add($"{section.DutyType}：{string.Join("；", swordTexts)}");
            }

            if (sectionTexts.Count == 0)
            {
                LoggerHelper.Warning("[内番结果] 内番报告未识别到刀剑结果");
                return true;
            }

            var summary = string.Join("；", sectionTexts);
            var message = "内番结果" + Environment.NewLine + string.Join(Environment.NewLine, sectionTexts);
            var now = DateTime.Now;
            if (_lastSignature == summary && now - _lastEmittedAt <= DuplicateWindow)
            {
                LoggerHelper.Info("[内番结果] 重复命中同一份报告，跳过重复通知");
                return true;
            }

            _lastSignature = summary;
            _lastEmittedAt = now;

            // 只输出一条聚合词表行，确保同一份报告不会被工作记录拆成重复条目。
            LoggerHelper.Info("[后勤] 内番结果 " + summary);
            var processor = ActionParamHelper.ResolveOwnerProcessor(context);
            // 文件日志保留词表格式；右侧日志面板显示普通级别的可读结果，但不再次写入文件。
            processor?.AddLog("[内番结果] " + summary, writeToFileLog: false);
            processor?.RecordExternalNotificationEvent("内番", "内番结果", message);

            ToastNotification.Show(message);
            if (ConfigurationManager.Current.GetValue(
                    ConfigurationKeys.ExternalNotificationIncludeNaibanResultBroadcast,
                    false))
            {
                _ = ExternalNotificationHelper.ExternalNotificationAsync($"{now:HH:mm:ss} {message}");
            }
        }
        catch (Exception exception)
        {
            LoggerHelper.Warning($"[内番结果] OCR 或颜色识别失败：{exception.Message}");
        }
        finally
        {
            // OCR 失败也不能让报告停留并阻塞后续任务。
            ClickRectangle(context, clickRoi);
        }

        return true;
    }

    /// <summary>解析三个内番分组及每个分组最多两振刀剑的识别区域。</summary>
    private static List<NaibanReportSection> ParseSections(JObject json)
    {
        var result = new List<NaibanReportSection>();
        if (json["sections"] is not JArray sections)
            return result;

        foreach (var sectionToken in sections.OfType<JObject>())
        {
            var dutyType = sectionToken["duty_type"]?.Value<string>()?.Trim();
            if (string.IsNullOrWhiteSpace(dutyType) || sectionToken["rows"] is not JArray rows)
                continue;

            var parsedRows = new List<NaibanReportRow>();
            foreach (var rowToken in rows.OfType<JObject>())
            {
                var nameRoi = rowToken["name_roi"] is JArray nameArray
                    ? ParseRoi(nameArray, $"{dutyType}刀剑名 OCR ROI")
                    : null;
                if (nameRoi == null || rowToken["stats"] is not JArray stats)
                    continue;

                var parsedStats = stats.OfType<JObject>()
                    .Select(stat => ParseStat(stat, dutyType))
                    .Where(stat => stat != null)
                    .Cast<NaibanReportStat>()
                    .ToList();
                if (parsedStats.Count > 0)
                    parsedRows.Add(new NaibanReportRow(nameRoi, parsedStats));
            }

            if (parsedRows.Count > 0)
                result.Add(new NaibanReportSection(dutyType, parsedRows));
        }

        return result;
    }

    private static NaibanReportStat? ParseStat(JObject stat, string dutyType)
    {
        var attribute = stat["attribute"]?.Value<string>()?.Trim();
        var colorRoi = stat["color_roi"] is JArray colorArray
            ? ParseRoi(colorArray, $"{dutyType}{attribute}数值背景 ROI")
            : null;
        var markerRoi = stat["marker_roi"] is JArray markerArray
            ? ParseRoi(markerArray, $"{dutyType}{attribute}增长标记 ROI")
            : null;
        return string.IsNullOrWhiteSpace(attribute) || colorRoi == null || markerRoi == null
            ? null
            : new NaibanReportStat(attribute, colorRoi, markerRoi);
    }

    /// <summary>读取指定 ROI 的 OCR 文本。</summary>
    private static string ReadText<T>(T context, IMaaImageBuffer image, int[] roi) where T : IMaaContext
    {
        var node = new MaaNode
        {
            Name = "NaibanReportOCR",
            Recognition = "OCR",
            OnlyRec = true,
            Roi = roi,
        };
        using var detail = context.RunRecognition(node, image);
        if (detail?.Detail == null)
            return string.Empty;

        var query = JsonConvert.DeserializeObject<MaaExtensions.RecognitionQuery>(detail.Detail);
        return query?.Best?.Text ?? string.Empty;
    }

    /// <summary>用绿色背景模板匹配内番报告标记，避免 OCR 漏读蓝色文字。</summary>
    private static bool IsTemplateMarker<T>(
        T context,
        IMaaImageBuffer image,
        int[] roi,
        string template,
        double? threshold,
        bool greenMask) where T : IMaaContext
    {
        if (string.IsNullOrWhiteSpace(template))
            return false;

        var node = new MaaNode
        {
            Name = "NaibanReportGrowthMarker",
            Recognition = "TemplateMatch",
            Template = [template],
            GreenMask = greenMask,
            Roi = roi,
        };
        if (threshold is double configuredThreshold)
            node.Threshold = new List<double> { configuredThreshold };
        using var detail = context.RunRecognition(node, image);
        return detail?.IsHit() == true;
    }

    /// <summary>
    /// 统计数值格顶部空白带的颜色。区域避开数字主体，并允许渐变、压缩噪声和少量边缘污染。
    /// </summary>
    private static bool IsGoldenBackground(
        Bitmap bitmap,
        int[] roi,
        int[] lower,
        int[] upper,
        double minimumRatio)
    {
        var x = roi[0];
        var y = roi[1];
        var width = roi[2];
        var height = roi[3];
        if (width <= 0 || height <= 0
            || x < 0 || y < 0
            || x + width > bitmap.PixelSize.Width
            || y + height > bitmap.PixelSize.Height)
        {
            LoggerHelper.Warning($"[内番结果] 金色识别 ROI 越界：{string.Join(",", roi)}");
            return false;
        }

        var pixels = new byte[width * height * 4];
        var handle = System.Runtime.InteropServices.GCHandle.Alloc(
            pixels,
            System.Runtime.InteropServices.GCHandleType.Pinned);
        try
        {
            bitmap.CopyPixels(
                new PixelRect(x, y, width, height),
                handle.AddrOfPinnedObject(),
                pixels.Length,
                width * 4);
        }
        finally
        {
            handle.Free();
        }

        return NaibanReportColorDetector.IsGoldenBackground(
            pixels,
            lower,
            upper,
            minimumRatio);
    }

    /// <summary>与内番服识别共用刀名归一逻辑，无法解析时保留 OCR 原文。</summary>
    private static string ResolveSwordName(string text)
    {
        var map = FormationContext.SwordTypeMap;
        if (map == null || map.Count == 0)
        {
            map = FormationContext.LoadSwordTypeMap();
            FormationContext.SwordTypeMap = map;
        }

        return SwordNameResolver.TryResolve(text, map, out var swordName)
            ? swordName
            : text;
    }

    private static void ClickRectangle<T>(T context, int[] rectangle) where T : IMaaContext
    {
        var x = rectangle[0] + (rectangle[2] > 0 ? Random.Shared.Next(rectangle[2]) : 0);
        var y = rectangle[1] + (rectangle[3] > 0 ? Random.Shared.Next(rectangle[3]) : 0);
        context.ClickWithProgress(x, y);
    }

    private static int[] ParseRoi(JArray value, string name)
    {
        if (value.Count != 4)
            throw new Exception($"{name}必须是 [x, y, w, h]");
        return value.ToObject<int[]>()!;
    }

    private static int[] ParseColor(JArray value, string name)
    {
        if (value.Count != 3)
            throw new Exception($"{name}必须是 [r, g, b]");
        return value.ToObject<int[]>()!;
    }

    private static string Normalize(string text) =>
        Regex.Replace(text ?? string.Empty, @"\s+", string.Empty);

    private sealed record NaibanReportSection(string DutyType, List<NaibanReportRow> Rows);
    private sealed record NaibanReportRow(int[] NameRoi, List<NaibanReportStat> Stats);
    private sealed record NaibanReportStat(string Attribute, int[] ColorRoi, int[] MarkerRoi);
}
