using System;
using System.Text.RegularExpressions;

namespace MFAAvalonia.Extensions.MaaFW.Custom;

/// <summary>内番报告的增长状态。</summary>
public enum NaibanReportGrowthKind
{
    None,
    Increased,
    IncreasedAndMaximum,
    Maximum,
}

/// <summary>解析并格式化内番报告的 OCR 与颜色识别结果。</summary>
public static class NaibanReportResultParser
{
    private static readonly Regex IncreaseRegex = new(
        @"\+\s*(?<value>[1-9]\d*|[lI])",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>结合下方增长标记与数值格背景，判定四种结算状态。</summary>
    public static NaibanReportGrowthKind Classify(string? marker, bool goldenBackground)
    {
        var normalized = Normalize(marker);
        var hasIncrease = IncreaseRegex.IsMatch(normalized);
        if (hasIncrease)
            return goldenBackground
                ? NaibanReportGrowthKind.IncreasedAndMaximum
                : NaibanReportGrowthKind.Increased;

        var hasMaximumLabel = normalized.Contains("最大", StringComparison.Ordinal)
            || normalized.Contains("满", StringComparison.Ordinal)
            || normalized.Contains("MAX", StringComparison.OrdinalIgnoreCase);

        // OCR 漏读“最大”时，金色背景仍足以确认该属性已达到最大值。
        return hasMaximumLabel || goldenBackground
            ? NaibanReportGrowthKind.Maximum
            : NaibanReportGrowthKind.None;
    }

    /// <summary>生成工作记录、通知与外部推送共用的属性结果文本。</summary>
    public static string FormatStat(string attribute, string? marker, bool goldenBackground)
    {
        var kind = Classify(marker, goldenBackground);
        var normalized = Normalize(marker);
        var increase = IncreaseRegex.Match(normalized);
        var amount = increase.Success
            ? increase.Groups["value"].Value.Equals("l", StringComparison.OrdinalIgnoreCase)
                || increase.Groups["value"].Value.Equals("I", StringComparison.Ordinal)
                ? "1"
                : increase.Groups["value"].Value
            : "1";

        return kind switch
        {
            NaibanReportGrowthKind.Increased => $"{attribute}+{amount}",
            NaibanReportGrowthKind.IncreasedAndMaximum => $"{attribute}+{amount}（MAX）",
            NaibanReportGrowthKind.Maximum => $"{attribute}MAX",
            _ => $"{attribute}-",
        };
    }

    /// <summary>统一全角符号与空白，降低 OCR 排版差异造成的误判。</summary>
    private static string Normalize(string? text) =>
        Regex.Replace((text ?? string.Empty).Replace('＋', '+'), @"\s+", string.Empty);
}
