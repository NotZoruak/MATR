using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using MaaFramework.Binding;
using MFAAvalonia.Extensions.MaaFW.Custom;
using MFAAvalonia.Services;

internal static unsafe partial class Program
{
    private static readonly object NaibanOutfitStateGate = new();
    private static readonly Dictionary<nint, NaibanOutfitRecognitionState> NaibanOutfitStates = [];

    private static bool RegisterNaibanOutfitActions()
    {
        if (MaaAgentServerRegisterCustomAction(
                "NaibanOutfitSelectionAction", &RunNaibanOutfitSelection, 0) == 0)
        {
            Console.Error.WriteLine("自定义动作注册失败：NaibanOutfitSelectionAction");
            return false;
        }
        if (MaaAgentServerRegisterCustomAction("NaibanFilterClickAction", &RunNaibanOutfitFilter, 0) == 0)
        {
            Console.Error.WriteLine("自定义动作注册失败：NaibanFilterClickAction");
            return false;
        }
        if (MaaAgentServerRegisterCustomAction("NaibanFindSwordAction", &RunNaibanOutfitFindSword, 0) == 0)
        {
            Console.Error.WriteLine("自定义动作注册失败：NaibanFindSwordAction");
            return false;
        }
        if (MaaAgentServerRegisterCustomAction("NaibanOutfitLogAction", &RunNaibanOutfitLog, 0) == 0)
        {
            Console.Error.WriteLine("自定义动作注册失败：NaibanOutfitLogAction");
            return false;
        }

        return true;
    }

    [UnmanagedCallersOnly]
    private static byte RunNaibanOutfitSelection(nint context, long taskId, nint node, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data)
    {
        try
        {
            new AndroidMixContext(context).ThrowIfStopping();
            // 安卓不读取本丸刀帐；显式清空静态上下文，筛选与补位路径始终选择当前列表的任意可用刀剑。
            NaibanOutfitSelectionContext.SetTargets(Array.Empty<NaibanOutfitTarget>());
            LogisticsGuiLog(context, "[后勤] 安卓端不联动刀帐，将使用任意可用刀剑安排内番");
            return 1;
        }
        catch (MaaStopException)
        {
            Console.Error.WriteLine("[后勤] 自动内番选刀已停止。");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[后勤] 准备自动内番选刀失败：{error.Message}");
            return 0;
        }
    }

    [UnmanagedCallersOnly]
    private static byte RunNaibanOutfitFilter(nint context, long taskId, nint node, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data) =>
        ExecuteDesktopAction(new NaibanFilterClickAction(), context, parameters);

    [UnmanagedCallersOnly]
    private static byte RunNaibanOutfitFindSword(nint context, long taskId, nint node, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data) =>
        ExecuteDesktopAction(new NaibanFindSwordAction(), context, parameters);

    [UnmanagedCallersOnly]
    private static byte RunNaibanOutfitLog(nint context, long taskId, nint node, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data)
    {
        try
        {
            using var options = ReadCallbackOptions(parameters);
            var root = options.RootElement;
            var mode = root.TryGetProperty("mode", out var modeValue) && modeValue.ValueKind == JsonValueKind.String
                ? modeValue.GetString() ?? "recognize"
                : "recognize";
            var binding = new AndroidMixContext(context);
            binding.ThrowIfStopping();

            switch (mode)
            {
                case "begin":
                    lock (NaibanOutfitStateGate)
                        NaibanOutfitStates[binding.TaskerId] = new NaibanOutfitRecognitionState();
                    return 1;
                case "finish":
                    FinishNaibanOutfit(context, binding.TaskerId, root);
                    return 1;
                case "recognize":
                    return RecognizeNaibanOutfit(binding, root);
                default:
                    Console.Error.WriteLine($"[后勤] 未知内番服识别模式：{mode}");
                    return 1;
            }
        }
        catch (MaaStopException)
        {
            Console.Error.WriteLine("[后勤] 内番服识别已停止。");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[后勤] 内番服处理失败：{error.Message}");
            return 0;
        }
    }

    private static byte RecognizeNaibanOutfit(AndroidMixContext context, JsonElement root)
    {
        var indicatorRoi = ReadNaibanOutfitRoi(root, "indicator_roi", "内番服提示");
        var nameRoi = ReadNaibanOutfitRoi(root, "name_roi", "内番服刀剑名");
        var clickRoi = ReadNaibanOutfitRoi(root, "click", "内番对话关闭区域");
        var state = GetNaibanOutfitState(context.TaskerId);

        using (var image = context.GetImage())
        {
            if (image == null)
            {
                Console.Error.WriteLine("[后勤] 内番服 OCR 未能取得截图。");
            }
            else
            {
                var indicator = NormalizeNaibanOutfitText(
                    ReadNaibanOutfitText(context, image, indicatorRoi));
                var swordText = NormalizeNaibanOutfitText(
                    ReadNaibanOutfitText(context, image, nameRoi));
                if ((indicator.Contains('饲') || indicator.Contains('耕'))
                    && TryResolveNaibanOutfitSword(swordText, out var swordName))
                {
                    state.TryRecord(swordName);
                }
                else
                {
                    state.NoteFailedReading(indicator, swordText);
                }
            }
        }

        // 动画可能延续多帧，每帧命中都须点击；这里不使用无条件 finally，停止或参数无效时不输入。
        context.ThrowIfStopping();
        var x = clickRoi[0] + Random.Shared.Next(clickRoi[2]);
        var y = clickRoi[1] + Random.Shared.Next(clickRoi[3]);
        context.ClickWithProgress(x, y);
        return 1;
    }

    private static void FinishNaibanOutfit(nint nativeContext, nint tasker, JsonElement root)
    {
        NaibanOutfitRecognitionState state;
        lock (NaibanOutfitStateGate)
        {
            if (!NaibanOutfitStates.Remove(tasker, out state!))
                state = new NaibanOutfitRecognitionState();
        }

        if (state.TryFinishMissingOutfit())
        {
            LogisticsGuiLog(nativeContext, "[后勤] 未显示内番服立绘");
            foreach (var reading in state.FailedReadings)
                LogisticsGuiLog(nativeContext, $"[后勤] 内番服识别失败 {reading}");
            return;
        }

        if (state.SwordNames.Count > 0)
            LogisticsGuiLog(nativeContext, $"[后勤] 内番服 {string.Join("、", state.SwordNames)}");

        if (root.TryGetProperty("sync_swordbook", out var sync) && sync.ValueKind == JsonValueKind.True)
            LogisticsGuiLog(nativeContext, "[后勤] 安卓端不联动刀帐，未同步内番服");
    }

    private static NaibanOutfitRecognitionState GetNaibanOutfitState(nint tasker)
    {
        lock (NaibanOutfitStateGate)
        {
            if (!NaibanOutfitStates.TryGetValue(tasker, out var state))
            {
                state = new NaibanOutfitRecognitionState();
                NaibanOutfitStates[tasker] = state;
            }

            return state;
        }
    }

    private static string ReadNaibanOutfitText(
        AndroidMixContext context,
        MaaImageBuffer image,
        int[] roi)
    {
        var detail = context.RunRecognition(new MaaNode
        {
            Name = "NaibanOutfitOCR",
            Recognition = "OCR",
            Roi = [.. roi],
        }, image);
        return detail == null ? string.Empty : ReadCallbackBestText(detail.Detail);
    }

    private static bool TryResolveNaibanOutfitSword(string text, out string swordName)
    {
        var map = FormationContext.SwordTypeMap;
        if (map == null || map.Count == 0)
        {
            map = FormationContext.LoadSwordTypeMap();
            FormationContext.SwordTypeMap = map;
        }

        return SwordNameResolver.TryResolve(text, map, out swordName);
    }

    private static int[] ReadNaibanOutfitRoi(JsonElement root, string name, string label)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Array ||
            value.GetArrayLength() != 4)
            throw new FormatException($"{label}必须是 [x, y, w, h]");

        var result = new int[4];
        var index = 0;
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt32(out result[index]))
                throw new FormatException($"{label}必须全部是整数");
            index++;
        }

        if (result[2] <= 0 || result[3] <= 0 || result[0] < 0 || result[1] < 0 ||
            result[0] + result[2] > NaibanReportAction.FrameWidth ||
            result[1] + result[3] > NaibanReportAction.FrameHeight)
            throw new FormatException($"{label}超出 1280×720 画面");
        return result;
    }

    private static string NormalizeNaibanOutfitText(string text) =>
        Regex.Replace(text ?? string.Empty, @"\s+", string.Empty);
}
