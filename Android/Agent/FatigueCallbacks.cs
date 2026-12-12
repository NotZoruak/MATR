using System.Runtime.InteropServices;
using System.Text.Json;

internal static unsafe partial class Program
{
    private static readonly int[][] FatigueSortieRois =
    [
        [340, 187, 80, 22],
        [340, 282, 80, 22],
        [340, 376, 80, 22],
        [340, 471, 80, 22],
        [340, 565, 80, 22],
        [340, 660, 80, 22]
    ];

    private static readonly int[][] FatigueExpeditionRois =
    [
        [839, 190, 77, 22],
        [839, 284, 77, 22],
        [839, 379, 77, 22],
        [839, 473, 77, 22],
        [839, 568, 77, 22],
        [839, 662, 77, 22]
    ];

    internal static bool RegisterFatigueCallbacks() =>
        LogisticsRegisterRecognition("FatigueCheckRecognition", &FatigueCheck, 0) != 0;

    [UnmanagedCallersOnly]
    private static byte FatigueCheck(nint context, long taskId, nint node, nint name,
        nint parameters, nint image, TargetBox* roi, nint data, TargetBox* outBox, nint outDetail)
    {
        try
        {
            if (image == 0 || outBox == null)
                return 0;

            using var options = LogisticsReadOptions(parameters);
            var root = options.RootElement;
            var mode = root.TryGetProperty("mode", out var modeValue) ? modeValue.GetString() : null;
            var threshold = root.TryGetProperty("threshold", out var thresholdValue) && thresholdValue.TryGetInt32(out var configured)
                ? Math.Clamp(configured, 1, 100)
                : string.Equals(mode, "check_sortie_first", StringComparison.Ordinal) ? 30 : 91;
            var rois = string.Equals(mode, "check_sortie_first", StringComparison.Ordinal)
                ? FatigueSortieRois
                : FatigueExpeditionRois;
            var tasker = LogisticsGetTasker(context);
            var detail = LogisticsCreateString();
            if (tasker == 0 || detail == 0)
                return 0;

            try
            {
                foreach (var item in rois)
                {
                    var query = $$"""{"roi":[{{item[0]}},{{item[1]}},{{item[2]}},{{item[3]}}],"only_rec":true}""";
                    var recognition = LogisticsRunRecognition(context, "OCR", query, image);
                    byte hit = 0;
                    if (recognition <= 0 || LogisticsGetRecognitionDetail(tasker, recognition, 0, 0, &hit, null, detail, 0, 0) == 0 || hit == 0)
                        continue;

                    var text = FatigueReadBestText(detail);
                    if (!FatigueTryParseValue(text, out var value) || value >= threshold)
                        continue;

                    *outBox = new TargetBox { X = item[0], Y = item[1], Width = item[2], Height = item[3] };
                    LogisticsSetString(outDetail, "{}");
                    Console.Error.WriteLine($"[安卓疲劳检测] 命中：{value} < {threshold}");
                    return 1;
                }

                return 0;
            }
            finally
            {
                LogisticsDestroyString(detail);
            }
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[安卓疲劳检测] 识别失败：{error.Message}");
            return 0;
        }
    }

    private static string? FatigueReadBestText(nint detail)
    {
        using var document = JsonDocument.Parse(Marshal.PtrToStringUTF8(LogisticsGetString(detail)) ?? "{}");
        if (!document.RootElement.TryGetProperty("best", out var best) || best.ValueKind != JsonValueKind.Object)
            return null;
        return best.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String ? text.GetString() : null;
    }

    private static bool FatigueTryParseValue(string? text, out int value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        var normalized = text.Trim().Replace('B', '8').Replace('O', '0').Replace('S', '5');
        if (normalized.Contains('/'))
            normalized = normalized.Split('/')[0];
        return int.TryParse(normalized.Trim(), out value) && value >= 0;
    }
}
