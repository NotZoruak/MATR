using System.Runtime.InteropServices;
using System.Text.Json;

internal static unsafe partial class Program
{
    private static readonly int[][] DragFatigueRois =
    [
        [340, 187, 80, 22], [340, 282, 80, 22], [340, 376, 80, 22],
        [340, 471, 80, 22], [340, 565, 80, 22], [340, 660, 80, 22]
    ];

    private static readonly int[][] DragPoints =
    [
        [477, 163], [477, 258], [477, 353], [477, 447], [477, 542], [477, 637]
    ];

    internal static bool RegisterDragCaptainCallbacks() =>
        DragRegisterAction("DragCaptainAction", &DragCaptain, 0) != 0 &&
        LogisticsRegisterRecognition("DragCaptainRecognition", &RecognizeDragCaptain, 0) != 0;

    [UnmanagedCallersOnly]
    private static byte RecognizeDragCaptain(nint context, long taskId, nint node, nint name,
        nint parameters, nint image, TargetBox* roi, nint data, TargetBox* outBox, nint outDetail)
    {
        var tasker = MaaContextGetTasker(context);
        if (tasker == 0 || image == 0 || outBox == null)
            return 0;
        var detail = MaaStringBufferCreate();
        if (detail == 0)
            return 0;
        try
        {
            var best = FindDragCaptain(context, tasker, image, detail, requireTarget: true);
            if (best <= 0)
                return 0;
            var r = DragFatigueRois[best];
            *outBox = new TargetBox { X = r[0], Y = r[1], Width = r[2], Height = r[3] };
            LogisticsSetString(outDetail, "{}");
            return 1;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[安卓换队长] 识别失败：{error.Message}");
            return 0;
        }
        finally
        {
            MaaStringBufferDestroy(detail);
        }
    }

    private static int FindDragCaptain(nint context, nint tasker, nint image, nint detail, bool requireTarget = false)
    {
        var best = -1;
        var lowest = int.MaxValue;
        for (var index = 0; index < DragFatigueRois.Length; index++)
        {
            // 首位不可读时无法判断换人是否有益。
            if (requireTarget && index == 1 && best < 0)
                return -1;
            var r = DragFatigueRois[index];
            var id = MaaContextRunRecognitionDirect(context, "OCR", $$"""{"roi":[{{r[0]}},{{r[1]}},{{r[2]}},{{r[3]}}],"only_rec":true}""", image);
            byte hit = 0;
            if (id <= 0 || MaaTaskerGetRecognitionDetail(tasker, id, 0, 0, &hit, null, detail, 0, 0) == 0 || hit == 0)
                continue;
            var value = DragReadValue(detail);
            if (value.HasValue && value.Value < lowest)
            {
                lowest = value.Value;
                best = index;
            }
        }

        return best;
    }

    [UnmanagedCallersOnly]
    private static byte DragCaptain(nint context, long taskId, nint node, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data)
    {
        try
        {
            var tasker = MaaContextGetTasker(context);
            var controller = tasker == 0 ? 0 : MaaTaskerGetController(tasker);
            var image = MaaImageBufferCreate();
            var detail = MaaStringBufferCreate();
            if (tasker == 0 || controller == 0 || image == 0 || detail == 0)
                return 0;

            try
            {
                var capture = MaaControllerPostScreencap(controller);
                if (capture <= 0 || MaaControllerWait(controller, capture) != MaaStatusSucceeded ||
                    MaaControllerCachedImage(controller, image) == 0)
                    return 0;

                var best = FindDragCaptain(context, tasker, image, detail,
                    requireTarget: Marshal.PtrToStringUTF8(node) == "SP_DragCaptain");
                if (best <= 0)
                    return 1;

                var from = DragPoints[best];
                var to = DragPoints[0];
                var down = MaaControllerPostTouchDown(controller, 0, from[0], from[1], 100);
                if (down <= 0 || MaaControllerWait(controller, down) != MaaStatusSucceeded)
                    return 0;
                Thread.Sleep(500);
                for (var step = 1; step <= 20; step++)
                {
                    var x = from[0] + (to[0] - from[0]) * step / 20;
                    var y = from[1] + (to[1] - from[1]) * step / 20;
                    var move = MaaControllerPostTouchMove(controller, 0, x, y, 100);
                    if (move <= 0 || MaaControllerWait(controller, move) != MaaStatusSucceeded)
                        return 0;
                    Thread.Sleep(25);
                }
                var up = MaaControllerPostTouchUp(controller, 0);
                return up > 0 && MaaControllerWait(controller, up) == MaaStatusSucceeded ? (byte)1 : (byte)0;
            }
            finally
            {
                if (detail != 0) MaaStringBufferDestroy(detail);
                if (image != 0) MaaImageBufferDestroy(image);
            }
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[安卓换队长] 执行失败：{error.Message}");
            return 0;
        }
    }

    private static int? DragReadValue(nint detail)
    {
        using var document = JsonDocument.Parse(Marshal.PtrToStringUTF8(MaaStringBufferGet(detail)) ?? "{}");
        if (document.RootElement.ValueKind != JsonValueKind.Object ||
            !document.RootElement.TryGetProperty("best", out var best) || best.ValueKind != JsonValueKind.Object ||
            !best.TryGetProperty("text", out var text) || text.ValueKind != JsonValueKind.String)
            return null;
        var value = text.GetString()?.Trim().Replace('B', '8').Replace('O', '0').Replace('S', '5');
        if (string.IsNullOrWhiteSpace(value))
            return null;

        // 游戏显示格式为“当前疲劳/上限”，只使用斜杠前的当前疲劳值。
        var currentValue = value.Split('/', 2)[0].Trim();
        return int.TryParse(currentValue, out var parsed) ? parsed : null;
    }

    [LibraryImport(AgentLibrary, EntryPoint = "MaaAgentServerRegisterCustomAction", StringMarshalling = StringMarshalling.Utf8)]
    private static partial byte DragRegisterAction(string name,
        delegate* unmanaged<nint, long, nint, nint, nint, long, TargetBox*, nint, byte> callback, nint data);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaControllerPostTouchDown")]
    private static partial long MaaControllerPostTouchDown(nint controller, int contact, int x, int y, int pressure);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaControllerPostTouchMove")]
    private static partial long MaaControllerPostTouchMove(nint controller, int contact, int x, int y, int pressure);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaControllerPostTouchUp")]
    private static partial long MaaControllerPostTouchUp(nint controller, int contact);
}
