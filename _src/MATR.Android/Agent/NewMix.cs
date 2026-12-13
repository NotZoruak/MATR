using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;

internal static unsafe partial class Program
{
    private const string NewMixScanActionName = "MatrAndroidNewMixScan";
    private const double NewMixMinimumOcrScore = 0.8;
    private const int NewMixImageWidth = 1280;
    private const int NewMixImageHeight = 720;
    private const int OpenCv8BitBgr = 16;
    private const int OpenCv8BitBgra = 24;

    // 目标列表的取色和等级区域沿用桌面习合的前六个位置。
    private static readonly NewMixRoi[] NewMixLevelRois =
    [
        new(614, 148, 16, 17), new(614, 249, 16, 17), new(614, 351, 17, 18),
        new(614, 452, 18, 19), new(614, 552, 18, 21), new(614, 653, 19, 22)
    ];

    private static bool RegisterNewMixActions() =>
        MaaAgentServerRegisterCustomAction(NewMixScanActionName, &ScanNewMix, 0) != 0;

    [UnmanagedCallersOnly]
    private static byte ScanNewMix(nint context, long taskId, nint nodeName, nint name, nint parameters,
        long recognitionId, TargetBox* box, nint data)
    {
        try
        {
            return RunNewMixScan(context) ? (byte)1 : (byte)0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[安卓习合] 读取失败：{error.Message}");
            return 0;
        }
    }

    private static bool RunNewMixScan(nint context)
    {
        var tasker = MaaContextGetTasker(context);
        var controller = tasker == 0 ? 0 : MaaTaskerGetController(tasker);
        if (controller == 0 || MaaTaskerStopping(tasker) != 0)
            return false;

        var detail = MaaStringBufferCreate();
        var image = MaaImageBufferCreate();
        try
        {
            if (detail == 0 || image == 0 || !TryReadNewMixAllowList(context, detail, out var allowedSwords))
            {
                Console.Error.WriteLine("[安卓习合] 固定许可名单无效或无法分配识别缓冲区。");
                return false;
            }

            var capture = MaaControllerPostScreencap(controller);
            if (capture <= 0 || MaaControllerWait(controller, capture) != MaaStatusSucceeded ||
                MaaControllerCachedImage(controller, image) == 0 ||
                MaaImageBufferWidth(image) != NewMixImageWidth || MaaImageBufferHeight(image) != NewMixImageHeight)
            {
                Console.Error.WriteLine("[安卓习合] 未取得 1280×720 游戏截图。");
                return false;
            }

            var frame = new NewMixFrame(context, tasker, image, detail);
            var isTargetList = frame.ReadText(new(254, 90, 45, 25)) == "习合";
            var isMaterialList = frame.ReadText(new(328, 389, 55, 32)) == "成果";
            if (isTargetList == isMaterialList)
            {
                Console.Error.WriteLine("[安卓习合] 无法唯一确认习合页面。");
                return false;
            }

            var scanned = isTargetList ? ScanNewMixTargets(frame) : ScanNewMixMaterials(frame, allowedSwords);
            if (!scanned || MaaTaskerStopping(tasker) != 0)
                return false;

            Console.Error.WriteLine("[安卓习合] 只读扫描结束，未执行游戏输入。");
            return true;
        }
        finally
        {
            if (image != 0)
                MaaImageBufferDestroy(image);
            if (detail != 0)
                MaaStringBufferDestroy(detail);
        }
    }

    private static bool TryReadNewMixAllowList(nint context, nint buffer, out HashSet<string> allowedSwords)
    {
        allowedSwords = new(StringComparer.Ordinal);
        if (MaaContextGetNodeData(context, "MatrAndroidSettings", buffer) == 0 ||
            Marshal.PtrToStringUTF8(MaaStringBufferGet(buffer)) is not { Length: > 0 } json)
            return false;

        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object ||
            !document.RootElement.TryGetProperty("attach", out var attach) || attach.ValueKind != JsonValueKind.Object ||
            !attach.TryGetProperty("allowed_swords", out var list) || list.ValueKind != JsonValueKind.Array)
            return false;

        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || item.GetString() is not { Length: > 0 } sword ||
                sword.Any(char.IsWhiteSpace) || !allowedSwords.Add(sword))
                return false;
        }

        return allowedSwords.Count > 0;
    }

    private static bool ScanNewMixTargets(NewMixFrame frame)
    {
        var channels = MaaImageBufferType(frame.Image) switch
        {
            OpenCv8BitBgr => 3,
            OpenCv8BitBgra => 4,
            _ => 0
        };
        var pixels = (byte*)MaaImageBufferGetRawData(frame.Image);
        if (channels == 0 || pixels == null)
        {
            Console.Error.WriteLine("[安卓习合] 截图像素格式不支持锁标记取色。");
            return false;
        }

        var complete = true;
        for (var index = 0; index < NewMixLevelRois.Length; index++)
        {
            if (MaaTaskerStopping(frame.Tasker) != 0)
                return false;

            var marker = new NewMixRoi(88, 127 + 101 * index, 7, 8);
            var empty = NewMixHasColor(pixels, channels, marker, 220, 220, 220);
            var locked = NewMixHasColor(pixels, channels, marker, 212, 173, 31);
            var unlocked = NewMixHasColor(pixels, channels, marker, 43, 43, 43);
            if ((empty ? 1 : 0) + (locked ? 1 : 0) + (unlocked ? 1 : 0) != 1)
            {
                Console.Error.WriteLine($"[安卓习合] 第 {index + 1} 位的锁标记无法确认。");
                complete = false;
                continue;
            }

            if (empty || locked)
            {
                Console.Error.WriteLine($"[安卓习合] 第 {index + 1} 位：{(empty ? "空位" : "上锁，跳过")}。");
                continue;
            }

            var roi = NewMixLevelRois[index];
            var expanded = new NewMixRoi(roi.X - 4, roi.Y - 4, roi.Width + 8, roi.Height + 8);
            var level = ReadNewMixLevel(frame.ReadText(roi)) ?? ReadNewMixLevel(frame.ReadText(expanded));
            if (level is null)
                complete = false;
            Console.Error.WriteLine($"[安卓习合] 第 {index + 1} 位未上锁，乱舞等级：{level?.ToString() ?? "未确认"}。");
        }

        return complete;
    }

    private static bool NewMixHasColor(byte* pixels, int channels, NewMixRoi roi, int red, int green, int blue)
    {
        // 读取 OpenCV BGR 或 BGRA 像素，使用与桌面位图相同的 RGB 阈值。
        for (var y = roi.Y; y < roi.Y + roi.Height; y++)
        {
            var pixel = pixels + (y * NewMixImageWidth + roi.X) * channels;
            for (var x = 0; x < roi.Width; x++, pixel += channels)
            {
                if (Math.Abs(pixel[2] - red) <= 2 && Math.Abs(pixel[1] - green) <= 2 &&
                    Math.Abs(pixel[0] - blue) <= 2)
                    return true;
            }
        }

        return false;
    }

    private static bool ScanNewMixMaterials(NewMixFrame frame, HashSet<string> allowedSwords)
    {
        // 桌面在此区域读取的是习合对象，不能用于判定右侧任何一行素材的身份或锁状态。
        var target = frame.ReadText(new(293, 240, 140, 28));
        var level = ReadNewMixLevel(frame.ReadText(new(415, 299, 20, 24)));
        var selection = frame.ReadText(new(1148, 315, 109, 26))?.Replace(" ", "").Replace('／', '/');
        if (target is null || !allowedSwords.Contains(target) || level is null || selection is null ||
            !selection.EndsWith("/30", StringComparison.Ordinal) ||
            !int.TryParse(selection.AsSpan(0, selection.Length - 3), NumberStyles.None, CultureInfo.InvariantCulture,
                out var selected) || selected is < 0 or > 30)
        {
            Console.Error.WriteLine("[安卓习合] 无法确认对象刀名在许可名单中，或无法确认乱舞等级及已选数量。");
            return false;
        }

        Console.Error.WriteLine($"[安卓习合] 对象刀名「{target}」符合许可名单，乱舞 {level} 级，素材计数 {selected}/30。");
        return true;
    }

    private static int? ReadNewMixLevel(string? text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var level) && level is >= 1 and <= 10
            ? level
            : null;

    private readonly record struct NewMixRoi(int X, int Y, int Width, int Height)
    {
        public string ToJson() => FormattableString.Invariant($"[{X},{Y},{Width},{Height}]");
    }

    private readonly record struct NewMixFrame(nint Context, nint Tasker, nint Image, nint Detail)
    {
        public string? ReadText(NewMixRoi roi)
        {
            if (!RecognizeText(roi) ||
                Marshal.PtrToStringUTF8(MaaStringBufferGet(Detail)) is not { Length: > 0 } json)
                return null;

            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("all", out var hits) || hits.ValueKind != JsonValueKind.Array ||
                hits.GetArrayLength() != 1 || !hits[0].TryGetProperty("score", out var score) ||
                !score.TryGetDouble(out var confidence) || confidence < NewMixMinimumOcrScore ||
                !hits[0].TryGetProperty("text", out var text) || text.ValueKind != JsonValueKind.String)
                return null;

            return text.GetString()?.Trim();
        }

        private bool RecognizeText(NewMixRoi roi)
        {
            if (MaaTaskerStopping(Tasker) != 0)
                return false;

            var id = MaaContextRunRecognitionDirect(Context, "OCR", $$"""{"roi":{{roi.ToJson()}}}""", Image);
            byte hit = 0;
            return id > 0 && MaaTaskerGetRecognitionDetail(Tasker, id, 0, 0, &hit, null, Detail, 0, 0) != 0 && hit != 0;
        }
    }
}
