using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using MaaFramework.Binding;

internal static unsafe partial class Program
{
    private sealed class AndroidRepairLogState
    {
        public string CapturedDetail { get; set; } = string.Empty;
        public string LastMessage { get; set; } = string.Empty;
    }

    private static readonly Dictionary<nint, AndroidRepairLogState> AndroidRepairLogStates = [];

    private static bool RegisterRepairStartLogAction() =>
        MaaAgentServerRegisterCustomAction("RepairStartLogAction", &ExecuteRepairStartLog, 0) != 0;

    [UnmanagedCallersOnly]
    private static byte ExecuteRepairStartLog(nint context, long taskId, nint nodeName, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data)
    {
        try
        {
            using var options = ReadCallbackOptions(parameters);
            var root = options.RootElement;
            var mode = ReadRepairString(root, "mode") ?? "record";
            var state = GetRepairLogState(context);

            if (mode == "gui")
            {
                if (!string.IsNullOrWhiteSpace(state.LastMessage))
                    LogisticsGuiLog(context, state.LastMessage);
                return 1;
            }

            var repairContext = new AndroidMixContext(context);
            if (mode == "capture")
            {
                using var image = repairContext.GetImage()
                    ?? throw new InvalidOperationException("无法取得修刀截图。");
                state.CapturedDetail = ReadRepairDetail(repairContext, image, root);
                return 1;
            }

            if (mode == "emit")
            {
                var prefix = ReadRepairString(root, "prefix") ?? "修复";
                var action = ReadRepairString(root, "action") ?? "修复";
                var detail = string.IsNullOrWhiteSpace(state.CapturedDetail)
                    ? "信息识别失败"
                    : state.CapturedDetail;
                state.LastMessage = $"[{prefix}] {action} {detail}";
                Console.Error.WriteLine(state.LastMessage);
                if (ReadRepairBool(root, "gui"))
                    LogisticsGuiLog(context, state.LastMessage, notify: true);
                return 1;
            }

            using (var image = repairContext.GetImage()
                ?? throw new InvalidOperationException("无法取得修刀截图。"))
            {
                state.CapturedDetail = ReadRepairDetail(repairContext, image, root);
                state.LastMessage = string.IsNullOrWhiteSpace(state.CapturedDetail)
                    ? "[后勤] 开始修复信息识别失败"
                    : $"[后勤] 开始修复 {state.CapturedDetail}";
                Console.Error.WriteLine(state.LastMessage);
                LogisticsGuiLog(context, state.LastMessage, notify: true);
            }

            var click = ReadRepairRoi(root, "click", "修复确认区域");
            var clickX = click[0] + (click[2] > 0 ? Random.Shared.Next(click[2]) : 0);
            var clickY = click[1] + (click[3] > 0 ? Random.Shared.Next(click[3]) : 0);
            repairContext.ClickWithProgress(clickX, clickY);
            return 1;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[安卓修刀] 自定义动作失败：{error.Message}");
            return 0;
        }
    }

    private static AndroidRepairLogState GetRepairLogState(nint context)
    {
        if (!AndroidRepairLogStates.TryGetValue(context, out var state))
        {
            state = new AndroidRepairLogState();
            AndroidRepairLogStates[context] = state;
        }

        return state;
    }

    private static string ReadRepairDetail(AndroidMixContext context, MaaImageBuffer image, JsonElement root)
    {
        var name = Regex.Replace(
            ReadRepairText(context, image, ReadRepairRoi(root, "name_roi", "修复刀剑 OCR ROI")),
            @"\s+",
            string.Empty);
        var costs = root.TryGetProperty("cost_rois", out var costRois) && costRois.ValueKind == JsonValueKind.Array
            ? costRois.EnumerateArray()
                .Select(roi => ParseRepairNumber(ReadRepairText(
                    context,
                    image,
                    ReadRepairRoi(roi, "修复资源 OCR ROI"),
                    onlyRec: true)))
                .ToList()
            : throw new InvalidOperationException("修复资源 OCR ROI 缺失。");

        if (string.IsNullOrWhiteSpace(name) && costs.All(cost => cost < 0))
            return string.Empty;

        var costText = string.Join('/', costs.Select(cost => cost >= 0 ? cost.ToString() : "未识别"));
        return string.IsNullOrWhiteSpace(name) ? costText : $"{name} {costText}";
    }

    private static string ReadRepairText(AndroidMixContext context, MaaImageBuffer image, int[] roi,
        bool onlyRec = false)
    {
        var detail = context.RunRecognition(new MaaNode
        {
            Name = "AndroidRepairStartOCR",
            Recognition = "OCR",
            OnlyRec = onlyRec,
            Roi = roi.ToList(),
        }, image);
        return detail == null ? string.Empty : ReadCallbackBestText(detail.Detail);
    }

    private static int ParseRepairNumber(string text)
    {
        var digits = string.Concat((text ?? string.Empty).Where(char.IsDigit));
        return int.TryParse(digits, out var value) ? value : -1;
    }

    private static int[] ReadRepairRoi(JsonElement root, string name, string description)
    {
        if (!root.TryGetProperty(name, out var value))
            throw new InvalidOperationException($"{description}缺失。");
        return ReadRepairRoi(value, description);
    }

    private static int[] ReadRepairRoi(JsonElement value, string description)
    {
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() != 4)
            throw new InvalidOperationException($"{description}必须是 [x, y, w, h]。");
        return value.EnumerateArray().Select(item => item.GetInt32()).ToArray();
    }

    private static string? ReadRepairString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static bool ReadRepairBool(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
}
