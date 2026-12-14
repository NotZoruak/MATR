using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

internal static unsafe partial class Program
{
    private const string LogisticsStateNode = "MatrAndroidLogisticsRuntime";
    private const int LogisticsDefaultInterval = 600;
    private const int LogisticsStopPollMs = 200;
    private const int LogisticsImageWidth = 1280;
    private const int LogisticsImageHeight = 720;
    private static readonly string[] LogisticsExpeditionRois =
        ["[166,38,159,31]", "[166,152,159,31]", "[166,268,159,31]", "[166,383,159,31]", "[166,498,159,31]"];
    private const string LogisticsNaibanRoi = "[1050,310,88,24]";
    private static readonly Regex LogisticsCountdown = new(
        @"(?<![0-9:：])([0-9]{1,3})[:：]([0-9]{1,2})(?:[:：]([0-9]{1,2}))?(?![0-9:：])",
        RegexOptions.CultureInvariant);

    internal static bool RegisterLogisticsCallbacks() =>
        LogisticsRegisterAction("MatrApplyExpeditionPlan", &ApplyExpeditionPlan, 0) != 0 &&
        LogisticsRegisterAction("ExpeditionTimeTracker", &LogisticsTrackExpedition, 0) != 0 &&
        LogisticsRegisterAction("ExpeditionTimerAction", &LogisticsStartTimer, 0) != 0 &&
        LogisticsRegisterAction("SmartWaitAction", &LogisticsSmartWait, 0) != 0 &&
        LogisticsRegisterRecognition("ExpeditionTimerRecognition", &LogisticsTimerExpired, 0) != 0;

    [UnmanagedCallersOnly]
    private static byte LogisticsTrackExpedition(nint context, long taskId, nint node, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data) =>
        LogisticsScan(context, parameters, armTimer: false);

    [UnmanagedCallersOnly]
    private static byte LogisticsStartTimer(nint context, long taskId, nint node, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data) =>
        LogisticsStartTimerCore(context, parameters);

    private static byte LogisticsStartTimerCore(nint context, nint parameters)
    {
        if (LogisticsScan(context, parameters, armTimer: true) == 0)
            return 0;

        var tasker = LogisticsGetTasker(context);
        if (LogisticsIsStopping(tasker))
            return 0;

        using var options = LogisticsReadOptions(parameters);
        var interval = LogisticsReadInterval(options.RootElement);
        var state = LogisticsReadState(context);
        var deadline = state.NextCheck > 0 ? state.NextCheck : LogisticsWaitDeadline(state.Completion, Environment.TickCount64, interval);
        var seconds = Math.Max(0, (int)Math.Ceiling((deadline - Environment.TickCount64) / 1000d));
        var message = $"[后勤计时] 倒计时开始：{LogisticsFormatDuration(seconds)}";
        // 同步远征在关闭面板的动作完成后显示开始消息。
        if (options.RootElement.TryGetProperty("wait", out var wait) && wait.ValueKind == JsonValueKind.False)
        {
            var patch = new System.Text.Json.Nodes.JsonObject
            {
                ["MatrAndroidBattleCloseExpedition"] = new System.Text.Json.Nodes.JsonObject
                {
                    ["focus"] = new System.Text.Json.Nodes.JsonObject { ["Node.Action.Succeeded"] = message }
                }
            };
            return LogisticsOverridePipeline(context, patch.ToJsonString());
        }
        LogisticsGuiLog(context, message);
        var result = LogisticsWaitUntil(tasker, deadline);
        if (result != 0)
            LogisticsGuiLog(context, "[后勤计时] 倒计时结束");
        return result;
    }

    private static byte LogisticsScan(nint context, nint parameters, bool armTimer)
    {
        try
        {
            var tasker = LogisticsGetTasker(context);
            if (LogisticsIsStopping(tasker))
                return 0;

            // 计时保存在本次任务的上下文中，扫描失败后也不会沿用上一轮的结果。
            if (!LogisticsWriteState(context, 0, 0))
                return 0;

            using var options = LogisticsReadOptions(parameters);
            var settings = options.RootElement;
            var interval = LogisticsReadInterval(settings);
            var expedition = !settings.TryGetProperty("expedition_enabled", out var enabled) || enabled.GetBoolean();
            var naiban = settings.TryGetProperty("naiban_enabled", out enabled) && enabled.GetBoolean();
            if (!expedition && !naiban)
                return 1;

            var controller = LogisticsGetController(tasker);
            if (controller == 0)
                return 0;

            var image = LogisticsCreateImage();
            var detail = LogisticsCreateString();
            try
            {
                if (image == 0 || detail == 0 || !LogisticsCapture(tasker, controller, image))
                    return 0;

                var capturedAt = Environment.TickCount64;
                int? earliest = null;
                if (expedition)
                {
                    foreach (var roi in LogisticsExpeditionRois)
                        LogisticsReadCountdown(context, tasker, image, detail, roi, ref earliest);
                }
                if (naiban)
                    LogisticsReadCountdown(context, tasker, image, detail, LogisticsNaibanRoi, ref earliest);
                if (LogisticsIsStopping(tasker))
                    return 0;
                if (earliest is not int seconds)
                {
                    Console.Error.WriteLine("[安卓后勤] 未读到有效倒计时，10 秒后复查。");
                    var check = capturedAt + Math.Min(interval, 10) * 1000L;
                    return LogisticsWriteState(context, check, armTimer ? check : 0) ? (byte)1 : (byte)0;
                }

                var completion = capturedAt + seconds * 1000L;
                var nextCheck = armTimer ? LogisticsWaitDeadline(completion, capturedAt, interval) : 0;
                return LogisticsWriteState(context, completion, nextCheck) ? (byte)1 : (byte)0;
            }
            finally
            {
                if (detail != 0)
                    LogisticsDestroyString(detail);
                if (image != 0)
                    LogisticsDestroyImage(image);
            }
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[安卓后勤] 扫描失败：{error.Message}");
            return 0;
        }
    }

    [UnmanagedCallersOnly]
    private static byte LogisticsSmartWait(nint context, long taskId, nint node, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data)
    {
        try
        {
            var tasker = LogisticsGetTasker(context);
            if (LogisticsIsStopping(tasker))
                return 0;
            using var options = LogisticsReadOptions(parameters);
            var interval = LogisticsReadInterval(options.RootElement);
            var state = LogisticsReadState(context);
            var deadline = LogisticsWaitDeadline(state.Completion, Environment.TickCount64, interval);
            var seconds = Math.Max(0, (int)Math.Ceiling((deadline - Environment.TickCount64) / 1000d));
            LogisticsGuiLog(context, $"[后勤计时] 倒计时开始：{LogisticsFormatDuration(seconds)}");
            var result = LogisticsWaitUntil(tasker, deadline);
            if (result != 0)
                LogisticsGuiLog(context, "[后勤计时] 倒计时结束");
            return result;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[安卓后勤] 等待失败：{error.Message}");
            return 0;
        }
    }

    [UnmanagedCallersOnly]
    private static byte LogisticsTimerExpired(nint context, long taskId, nint node, nint name,
        nint parameters, nint image, TargetBox* roi, nint data, TargetBox* outBox, nint outDetail)
    {
        try
        {
            var tasker = LogisticsGetTasker(context);
            if (LogisticsIsStopping(tasker) || roi == null || outBox == null ||
                LogisticsReadState(context).NextCheck > Environment.TickCount64 || LogisticsIsStopping(tasker))
                return 0;

            var state = LogisticsReadState(context);
            if (state.NextCheck > 0)
            {
                if (!LogisticsWriteState(context, state.Completion, 0))
                    return 0;
                LogisticsGuiLog(context, "[后勤计时] 倒计时结束");
            }
            *outBox = *roi;
            return LogisticsSetString(outDetail, "{}");
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[安卓后勤] 无法检查计时状态：{error.Message}");
            return 0;
        }
    }

    private static bool LogisticsCapture(nint tasker, nint controller, nint image)
    {
        if (LogisticsIsStopping(tasker))
            return false;

        var capture = LogisticsPostScreencap(controller);
        if (capture <= 0)
            return false;

        while (!LogisticsIsStopping(tasker))
        {
            var status = LogisticsControllerStatus(controller, capture);
            if (status == MaaStatusSucceeded)
            {
                if (LogisticsCachedImage(controller, image) == 0)
                    return false;
                if (LogisticsImageGetWidth(image) == LogisticsImageWidth &&
                    LogisticsImageGetHeight(image) == LogisticsImageHeight)
                    return true;
                Console.Error.WriteLine("[安卓后勤] 截图尺寸须为 1280×720。");
                return false;
            }
            // v6.0.0 的待运行和运行中状态分别为 1000、2000。
            if (status is not (1000 or 2000))
                return false;
            Thread.Sleep(LogisticsStopPollMs);
        }
        return false;
    }

    private static void LogisticsReadCountdown(nint context, nint tasker, nint image, nint detail,
        string roi, ref int? earliest)
    {
        if (LogisticsIsStopping(tasker))
            return;

        var id = LogisticsRunRecognition(context, "OCR", $$"""{"roi":{{roi}}}""", image);
        byte hit = 0;
        if (id <= 0 || LogisticsGetRecognitionDetail(tasker, id, 0, 0, &hit, null, detail, 0, 0) == 0 || hit == 0)
            return;

        using var result = JsonDocument.Parse(Marshal.PtrToStringUTF8(LogisticsGetString(detail)) ?? "{}");
        if (!result.RootElement.TryGetProperty("filtered", out var lines))
            return;
        foreach (var line in lines.EnumerateArray())
        {
            if (line.TryGetProperty("text", out var text) &&
                LogisticsParseCountdown(text.GetString()) is int seconds &&
                (!earliest.HasValue || seconds < earliest.Value))
                earliest = seconds;
        }
    }

    private static int? LogisticsParseCountdown(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Contains("待机") || text.Contains("空闲"))
            return null;
        var match = LogisticsCountdown.Match(text);
        if (!match.Success)
            return null;

        var first = int.Parse(match.Groups[1].ValueSpan, CultureInfo.InvariantCulture);
        var second = int.Parse(match.Groups[2].ValueSpan, CultureInfo.InvariantCulture);
        var total = first * 60 + second;
        if (second >= 60)
            return null;
        if (match.Groups[3].Success)
        {
            var third = int.Parse(match.Groups[3].ValueSpan, CultureInfo.InvariantCulture);
            if (third >= 60)
                return null;
            total = first * 3600 + second * 60 + third;
        }
        return total > 0 ? total : null;
    }

    private static bool LogisticsIsStopping(nint tasker) => tasker == 0 || LogisticsStopping(tasker) != 0;

    private static JsonDocument LogisticsReadOptions(nint parameters)
        => ReadCallbackOptions(parameters);

    private static int LogisticsReadInterval(JsonElement options)
    {
        if (options.ValueKind != JsonValueKind.Object ||
            !options.TryGetProperty("interval", out var interval) ||
            interval.ValueKind == JsonValueKind.Null)
            return LogisticsDefaultInterval;
        if (!interval.TryGetInt32(out var seconds) || seconds <= 0)
            throw new ArgumentException("后勤刷新间隔须为正整数秒。");
        return seconds;
    }

    private static long LogisticsWaitDeadline(long completion, long now, int interval) =>
        completion == 0 ? now + interval * 1000L
            : Math.Min(completion, now + interval * 1000L);

    private static byte LogisticsWaitUntil(nint tasker, long deadline)
    {
        while (!LogisticsIsStopping(tasker))
        {
            var remaining = deadline - Environment.TickCount64;
            if (remaining <= 0)
            {
                Console.Error.WriteLine("[后勤计时] 倒计时结束，继续检查远征。");
                return 1;
            }
            Thread.Sleep((int)Math.Min(remaining, LogisticsStopPollMs));
        }
        return 0;
    }

    private static string LogisticsFormatDuration(int seconds)
    {
        var duration = TimeSpan.FromSeconds(seconds);
        return duration.TotalDays >= 1
            ? $"{(int)duration.TotalDays}.{duration:hh\\:mm\\:ss}"
            : duration.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
    }

    private static bool LogisticsWriteState(nint context, long completion, long nextCheck)
    {
        var json = FormattableString.Invariant(
            $"{{\"{LogisticsStateNode}\":{{\"attach\":{{\"completion\":{completion},\"next_check\":{nextCheck}}}}}}}");
        return LogisticsOverridePipeline(context, json) != 0;
    }

    private static (long Completion, long NextCheck) LogisticsReadState(nint context)
    {
        var buffer = LogisticsCreateString();
        if (buffer == 0)
            throw new InvalidOperationException("无法分配计时状态缓冲区。");
        try
        {
            if (LogisticsGetNodeData(context, LogisticsStateNode, buffer) == 0)
                return default;

            using var document = JsonDocument.Parse(Marshal.PtrToStringUTF8(LogisticsGetString(buffer)) ?? "{}");
            var attach = document.RootElement.GetProperty("attach");
            return (attach.GetProperty("completion").GetInt64(), attach.GetProperty("next_check").GetInt64());
        }
        finally
        {
            LogisticsDestroyString(buffer);
        }
    }
    private static void LogisticsGuiLog(nint context, string message)
    {
        // 使用框架日志事件送到界面，不依赖 Agent 的控制台输出。
        var node = new System.Text.Json.Nodes.JsonObject
        {
            ["pre_delay"] = 0,
            ["post_delay"] = 0,
            ["focus"] = new System.Text.Json.Nodes.JsonObject { ["Node.Action.Succeeded"] = message },
            ["next"] = new System.Text.Json.Nodes.JsonArray()
        };
        var patch = new System.Text.Json.Nodes.JsonObject { ["MatrAndroidLogisticsMessage"] = node };
        if (LogisticsRunTask(context, "MatrAndroidLogisticsMessage", patch.ToJsonString()) <= 0)
            Console.Error.WriteLine($"[安卓后勤] 界面日志提交失败：{message}");
    }
}
