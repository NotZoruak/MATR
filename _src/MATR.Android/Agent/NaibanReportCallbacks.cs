using Avalonia;
using MaaFramework.Binding;
using MaaFramework.Binding.Custom;
using MFAAvalonia.Extensions.MaaFW.Custom;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

internal static unsafe partial class Program
{
    private static bool RegisterNaibanReportAction()
    {
        if (MaaAgentServerRegisterCustomAction("NaibanReportLogAction", &RunNaibanReportAction, 0) != 0)
            return true;

        Console.Error.WriteLine("自定义动作注册失败：NaibanReportLogAction");
        return false;
    }

    [UnmanagedCallersOnly]
    private static byte RunNaibanReportAction(nint context, long taskId, nint nodeName, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data)
    {
        try
        {
            var binding = new AndroidMixContext(context);
            var action = new NaibanReportAction((visible, fileRecord) =>
                LogisticsGuiLog(context, visible, notify: true, fileContent: fileRecord));
            return action.Run(binding, new RunArgs(Marshal.PtrToStringUTF8(parameters) ?? "{}"), new RunResults())
                ? (byte)1
                : (byte)0;
        }
        catch (MaaStopException)
        {
            Console.Error.WriteLine("[内番结果] 任务已停止，取消报告处理。");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[内番结果] 回调执行失败：{error.Message}");
            return 0;
        }
    }

    internal static NaibanReportOcrReading ReadNaibanReportOcrDetail(string json, bool hit)
    {
        if (!hit)
            return NaibanReportOcrReading.Empty();

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (!root.TryGetProperty("best", out var best) || best.ValueKind != JsonValueKind.Object ||
                !best.TryGetProperty("text", out var text) || text.ValueKind != JsonValueKind.String)
                return NaibanReportOcrReading.Empty();

            var value = text.GetString() ?? string.Empty;
            return string.IsNullOrWhiteSpace(value)
                ? NaibanReportOcrReading.Empty()
                : NaibanReportOcrReading.Success(value.Trim());
        }
        catch (JsonException)
        {
            return NaibanReportOcrReading.Failed();
        }
    }
}

internal enum NaibanReportReadingState
{
    Failed,
    Empty,
    Succeeded,
}

internal readonly record struct NaibanReportOcrReading(NaibanReportReadingState State, string Text)
{
    public static NaibanReportOcrReading Failed() => new(NaibanReportReadingState.Failed, string.Empty);
    public static NaibanReportOcrReading Empty() => new(NaibanReportReadingState.Empty, string.Empty);
    public static NaibanReportOcrReading Success(string text) => new(NaibanReportReadingState.Succeeded, text);
}

/// <summary>
/// 识别一份内番报告并关闭报告页。动作实例每次回调重新创建，去重状态单独按运行会话保存。
/// </summary>
internal sealed class NaibanReportAction : IMaaCustomAction
{
    internal static readonly int[] DefaultClick = [569, 322, 138, 31];
    internal static readonly int[] DefaultGoldLower = [170, 145, 90];
    internal static readonly int[] DefaultGoldUpper = [255, 252, 220];
    internal const double DefaultGoldMinimumRatio = 0.55;
    internal const int FrameWidth = 1280;
    internal const int FrameHeight = 720;
    internal const string ReportTemplate = "templates/Common/interruption/internal_report.png";
    internal const double ReportThreshold = 0.97;
    private const long DuplicateWindowMilliseconds = 10_000;

    private static readonly object DedupGate = new();
    private static nint _dedupTasker;
    private static string _dedupSignature = string.Empty;
    private static long _dedupAt;

    private readonly Action<string, string> _emit;
    private readonly Func<long> _clock;
    private readonly Func<int[], (int X, int Y)> _point;

    public string Name { get; set; } = "NaibanReportLogAction";

    public NaibanReportAction(
        Action<string, string> emit,
        Func<long>? clock = null,
        Func<int[], (int X, int Y)>? point = null)
    {
        _emit = emit;
        _clock = clock ?? (() => Environment.TickCount64);
        _point = point ?? (rectangle => (
            rectangle[0] + Random.Shared.Next(rectangle[2]),
            rectangle[1] + Random.Shared.Next(rectangle[3])));
    }

    public bool Run<T>(T context, in RunArgs args, in RunResults results) where T : IMaaContext
    {
        NaibanReportOptions options;
        try
        {
            options = ParseOptions(args.ActionParam);
        }
        catch (Exception error) when (error is JsonException or FormatException or InvalidOperationException)
        {
            Console.Error.WriteLine($"[内番结果] 动作参数无效，不关闭报告页：{error.Message}");
            return false;
        }

        try
        {
            context.ThrowIfStopping();
            using var image = context.GetImage();
            if (image == null)
            {
                Console.Error.WriteLine("[内番结果] 无法取得 1280×720 报告截图，不关闭报告页。");
                return false;
            }

            using var bitmap = image.ToBitmap();
            if (bitmap.PixelSize.Width != FrameWidth || bitmap.PixelSize.Height != FrameHeight)
            {
                Console.Error.WriteLine(
                    $"[内番结果] 报告截图尺寸为 {bitmap.PixelSize.Width}×{bitmap.PixelSize.Height}，不关闭报告页。");
                return false;
            }

            if (!IsReportVisible(context, image, options.Click))
            {
                Console.Error.WriteLine("[内番结果] 当前截图未通过内番报告模板复核，不关闭报告页。");
                return false;
            }

            var summary = ReadSummary(context, image, bitmap, options);
            context.ThrowIfStopping();
            if (ShouldEmit(context.TaskerId, summary, _clock()))
            {
                try
                {
                    _emit($"[内番结果] {summary}", $"[后勤] 内番结果 {summary}");
                }
                catch (Exception error) when (error is not MaaStopException)
                {
                    Console.Error.WriteLine($"[内番结果] 结果展示或写入失败：{error.Message}");
                }
            }

            // 识别和通知之后再次确认停止状态，规范路径以外不得产生输入。
            context.ThrowIfStopping();
            var (x, y) = _point(options.Click);
            context.ClickWithProgress(x, y);
            Console.Error.WriteLine(
                $"[内番结果] 已点击关闭内番报告（{x},{y}），由下一帧识别确认是否离开报告页。");
            return true;
        }
        catch (MaaStopException)
        {
            Console.Error.WriteLine("[内番结果] 任务已停止，未继续处理内番报告。");
            return false;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[内番结果] 截图、识别或输入失败：{error.Message}");
            return false;
        }
    }

    internal static void ResetDedupForTests()
    {
        lock (DedupGate)
        {
            _dedupTasker = 0;
            _dedupSignature = string.Empty;
            _dedupAt = 0;
        }
    }

    private static bool ShouldEmit(nint tasker, string signature, long now)
    {
        lock (DedupGate)
        {
            if (tasker != _dedupTasker)
            {
                _dedupTasker = tasker;
                _dedupSignature = string.Empty;
                _dedupAt = 0;
            }

            var duplicate = _dedupSignature == signature && now >= _dedupAt &&
                now - _dedupAt <= DuplicateWindowMilliseconds;
            if (duplicate)
                return false;

            _dedupSignature = signature;
            _dedupAt = now;
            return true;
        }
    }

    private static bool IsReportVisible<T>(T context, MaaImageBuffer image, int[] roi) where T : IMaaContext
    {
        try
        {
            var detail = context.RunRecognition(new MaaNode
            {
                Name = "NaibanReportPageCheck",
                Recognition = "TemplateMatch",
                Roi = [.. roi],
                Template = ReportTemplate,
                Threshold = ReportThreshold,
                GreenMask = true,
            }, image);
            return detail?.IsHit() == true;
        }
        catch (MaaStopException)
        {
            throw;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[内番结果] 报告页面复核失败：{error.Message}");
            return false;
        }
    }

    private static string ReadSummary<T>(
        T context,
        MaaImageBuffer image,
        Avalonia.Media.Imaging.Bitmap bitmap,
        NaibanReportOptions options) where T : IMaaContext
    {
        var sections = new List<string>();
        foreach (var section in options.Sections)
        {
            var rows = new List<string>();
            for (var rowIndex = 0; rowIndex < section.Rows.Count; rowIndex++)
            {
                var row = section.Rows[rowIndex];
                var name = ReadOcr(context, image, row.NameRoi);
                if (name.State == NaibanReportReadingState.Empty)
                    continue;

                var details = new List<string>();
                var label = $"第{rowIndex + 1}行未识别刀剑";
                if (name.State == NaibanReportReadingState.Failed)
                {
                    details.Add("刀剑名未识别");
                }
                else
                {
                    label = ResolveSwordName(Normalize(name.Text));
                }

                foreach (var stat in row.Stats)
                {
                    var marker = ReadOcr(context, image, stat.MarkerRoi);
                    if (marker.State == NaibanReportReadingState.Failed)
                    {
                        details.Add(NaibanReportResultParser.FormatStat(
                            stat.Attribute,
                            NaibanReportOcrState.Failed,
                            null,
                            false));
                        continue;
                    }

                    var golden = TryReadGolden(bitmap, stat.ColorRoi, options);
                    var ocrState = marker.State == NaibanReportReadingState.Empty
                        ? NaibanReportOcrState.Empty
                        : NaibanReportOcrState.Succeeded;
                    var kind = NaibanReportResultParser.Classify(ocrState, marker.Text, golden ?? false);
                    if (golden == null && kind == NaibanReportGrowthKind.Increased)
                        details.Add($"{stat.Attribute}满值状态未识别");
                    if (kind != NaibanReportGrowthKind.None)
                    {
                        details.Add(NaibanReportResultParser.FormatStat(
                            stat.Attribute,
                            ocrState,
                            marker.Text,
                            golden ?? false));
                    }
                }

                if (details.Count == 0)
                    rows.Add($"{label} 无增长");
                else
                    rows.Add($"{label} {string.Join("，", details)}");
            }

            if (rows.Count > 0)
                sections.Add($"{section.DutyType}：{string.Join("；", rows)}");
        }

        return sections.Count == 0 ? "未识别到内番文字" : string.Join("；", sections);
    }

    private static NaibanReportOcrReading ReadOcr<T>(T context, MaaImageBuffer image, int[] roi) where T : IMaaContext
    {
        if (context is Program.AndroidMixContext android)
            return android.ReadNaibanReportText(roi, image);

        try
        {
            var detail = context.RunRecognition(new MaaNode
            {
                Name = "NaibanReportOCR",
                Recognition = "OCR",
                OnlyRec = true,
                Roi = [.. roi],
            }, image);
            return detail == null
                ? NaibanReportOcrReading.Failed()
                : Program.ReadNaibanReportOcrDetail(detail.Detail, true);
        }
        catch (MaaStopException)
        {
            throw;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[内番结果] OCR 调用失败：{error.Message}");
            return NaibanReportOcrReading.Failed();
        }
    }

    private static bool? TryReadGolden(
        Avalonia.Media.Imaging.Bitmap bitmap,
        int[] roi,
        NaibanReportOptions options)
    {
        var width = roi[2];
        var height = roi[3];
        var pixels = new byte[width * height * 4];
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            // 共用位图适配层按原始 BGR/BGRA 顺序复制，并补齐不透明 alpha；
            // 检测器只读取其中蓝、绿、红三个通道。
            bitmap.CopyPixels(
                new PixelRect(roi[0], roi[1], width, height),
                handle.AddrOfPinnedObject(),
                pixels.Length,
                width * 4);
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[内番结果] 金色背景读取失败：{error.Message}");
            return null;
        }
        finally
        {
            handle.Free();
        }

        return NaibanReportColorDetector.IsGoldenBackground(
            pixels,
            options.GoldLower,
            options.GoldUpper,
            options.GoldMinimumRatio);
    }

    private static string ResolveSwordName(string text)
    {
        var map = FormationContext.SwordTypeMap;
        if (map == null || map.Count == 0)
        {
            map = FormationContext.LoadSwordTypeMap();
            FormationContext.SwordTypeMap = map;
        }

        return SwordNameResolver.TryResolve(text, map, out var swordName) ? swordName : text;
    }

    private static string Normalize(string text) =>
        Regex.Replace(text ?? string.Empty, @"\s+", string.Empty);

    private static NaibanReportOptions ParseOptions(string? json)
    {
        using var document = JsonDocument.Parse(
            string.IsNullOrWhiteSpace(json) || json.Trim() == "null" ? "{}" : json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new FormatException("自定义动作参数必须是对象");

        var click = ReadOptionalRoi(root, "click", DefaultClick);
        var lower = ReadOptionalColor(root, "gold_lower", DefaultGoldLower);
        var upper = ReadOptionalColor(root, "gold_upper", DefaultGoldUpper);
        for (var index = 0; index < 3; index++)
        {
            if (lower[index] > upper[index])
                throw new FormatException("内番金色下限不能高于上限");
        }

        var ratio = DefaultGoldMinimumRatio;
        if (root.TryGetProperty("gold_minimum_ratio", out var ratioValue))
        {
            if (ratioValue.ValueKind != JsonValueKind.Number || !ratioValue.TryGetDouble(out ratio) ||
                !double.IsFinite(ratio) || ratio <= 0 || ratio > 1)
                throw new FormatException("gold_minimum_ratio 必须是大于 0 且不超过 1 的数值");
        }

        var sections = ReadSections(root);
        return new NaibanReportOptions(click, lower, upper, ratio, sections);
    }

    private static List<NaibanReportSectionOptions> ReadSections(JsonElement root)
    {
        if (!root.TryGetProperty("sections", out var sections) ||
            sections.ValueKind != JsonValueKind.Array || sections.GetArrayLength() == 0)
            throw new FormatException("sections 必须是非空数组");

        var result = new List<NaibanReportSectionOptions>();
        foreach (var section in sections.EnumerateArray())
        {
            if (section.ValueKind != JsonValueKind.Object ||
                !section.TryGetProperty("duty_type", out var dutyValue) ||
                dutyValue.ValueKind != JsonValueKind.String)
                throw new FormatException("内番分组缺少 duty_type");

            var dutyType = dutyValue.GetString()?.Trim();
            if (string.IsNullOrWhiteSpace(dutyType))
                throw new FormatException("内番分组 duty_type 不能为空");
            if (!section.TryGetProperty("rows", out var rowsValue) ||
                rowsValue.ValueKind != JsonValueKind.Array || rowsValue.GetArrayLength() == 0)
                throw new FormatException($"{dutyType} 的 rows 必须是非空数组");

            var rows = new List<NaibanReportRowOptions>();
            foreach (var row in rowsValue.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object)
                    throw new FormatException($"{dutyType} 的刀剑行必须是对象");
                var nameRoi = ReadRequiredRoi(row, "name_roi", $"{dutyType}刀剑名");
                if (!row.TryGetProperty("stats", out var statsValue) ||
                    statsValue.ValueKind != JsonValueKind.Array || statsValue.GetArrayLength() == 0)
                    throw new FormatException($"{dutyType} 的 stats 必须是非空数组");

                var stats = new List<NaibanReportStatOptions>();
                foreach (var stat in statsValue.EnumerateArray())
                {
                    if (stat.ValueKind != JsonValueKind.Object ||
                        !stat.TryGetProperty("attribute", out var attributeValue) ||
                        attributeValue.ValueKind != JsonValueKind.String)
                        throw new FormatException($"{dutyType} 的属性缺少 attribute");
                    var attribute = attributeValue.GetString()?.Trim();
                    if (string.IsNullOrWhiteSpace(attribute))
                        throw new FormatException($"{dutyType} 的属性名不能为空");

                    stats.Add(new NaibanReportStatOptions(
                        attribute,
                        ReadRequiredRoi(stat, "color_roi", $"{dutyType}{attribute}数值背景"),
                        ReadRequiredRoi(stat, "marker_roi", $"{dutyType}{attribute}增长标记")));
                }

                rows.Add(new NaibanReportRowOptions(nameRoi, stats));
            }

            result.Add(new NaibanReportSectionOptions(dutyType, rows));
        }

        return result;
    }

    private static int[] ReadOptionalRoi(JsonElement root, string name, int[] fallback)
    {
        if (!root.TryGetProperty(name, out var value))
            return [.. fallback];
        return ParseRoi(value, name);
    }

    private static int[] ReadRequiredRoi(JsonElement owner, string name, string label)
    {
        if (!owner.TryGetProperty(name, out var value))
            throw new FormatException($"{label}缺少 {name}");
        return ParseRoi(value, $"{label} {name}");
    }

    private static int[] ParseRoi(JsonElement value, string name)
    {
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() != 4)
            throw new FormatException($"{name}必须是 [x, y, w, h]");

        var result = new int[4];
        var index = 0;
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt32(out result[index++]))
                throw new FormatException($"{name}必须全部是整数");
        }

        if (result[2] <= 0 || result[3] <= 0 || result[0] < 0 || result[1] < 0 ||
            result[0] + result[2] > FrameWidth || result[1] + result[3] > FrameHeight)
            throw new FormatException($"{name}尺寸或坐标超出 1280×720 截图");
        return result;
    }

    private static int[] ReadOptionalColor(JsonElement root, string name, int[] fallback)
    {
        if (!root.TryGetProperty(name, out var value))
            return [.. fallback];
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() != 3)
            throw new FormatException($"{name}必须是 [r, g, b]");

        var result = new int[3];
        var index = 0;
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt32(out result[index]) ||
                result[index] < 0 || result[index] > 255)
                throw new FormatException($"{name}通道必须是 0 到 255 的整数");
            index++;
        }

        return result;
    }
}

internal sealed record NaibanReportOptions(
    int[] Click,
    int[] GoldLower,
    int[] GoldUpper,
    double GoldMinimumRatio,
    List<NaibanReportSectionOptions> Sections);

internal sealed record NaibanReportSectionOptions(string DutyType, List<NaibanReportRowOptions> Rows);

internal sealed record NaibanReportRowOptions(int[] NameRoi, List<NaibanReportStatOptions> Stats);

internal sealed record NaibanReportStatOptions(string Attribute, int[] ColorRoi, int[] MarkerRoi);
