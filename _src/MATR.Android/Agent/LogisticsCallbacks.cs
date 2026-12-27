using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

internal static unsafe partial class Program
{
    private const string LogisticsStateNode = "MatrAndroidLogisticsRuntime";
    private const int LogisticsDefaultInterval = 600;
    // 低耗等待只需及时响应停止请求，不需要高频唤醒线程。
    private const int LogisticsStopPollMs = 1000;
    private const int LogisticsImageWidth = 1280;
    private const int LogisticsImageHeight = 720;
    private const int LogisticsFreshFrameTimeoutMs = 15000;
    private const int LogisticsNotificationLeadSeconds = 30;
    private const string LogisticsCountdownFinishedMessage = "[后勤计时] 倒计时结束";
    private static readonly string[] LogisticsExpeditionRois =
        ["[166,38,159,31]", "[166,152,159,31]", "[166,268,159,31]", "[166,383,159,31]", "[166,498,159,31]"];
    private const string LogisticsNaibanRoi = "[1050,310,88,24]";
    private static readonly Regex LogisticsCountdown = new(
        @"(?<![0-9:：])([0-9]{1,3})[:：]([0-9]{1,2})(?:[:：]([0-9]{1,2}))?(?![0-9:：])",
        RegexOptions.CultureInvariant);

    internal static bool RegisterLogisticsCallbacks() =>
        LogisticsRegisterAction("MatrApplyExpeditionPlan", &ApplyExpeditionPlan, 0) != 0 &&
        LogisticsRegisterAction("MatrStartLogisticsClient", &LogisticsStartClientAction, 0) != 0 &&
        LogisticsRegisterAction("ExpeditionTimeTracker", &LogisticsTrackExpedition, 0) != 0 &&
        LogisticsRegisterAction("ExpeditionTimerAction", &LogisticsStartTimer, 0) != 0 &&
        LogisticsRegisterAction("SmartWaitAction", &LogisticsSmartWait, 0) != 0 &&
        LogisticsRegisterRecognition("ExpeditionTimerRecognition", &LogisticsTimerExpired, 0) != 0;

    internal static bool LogisticsTaskIsStopping(nint tasker) => LogisticsIsStopping(tasker);

    [UnmanagedCallersOnly]
    private static byte LogisticsStartClientAction(nint context, long taskId, nint node, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data)
    {
        try
        {
            var settingsBuffer = LogisticsCreateString();
            if (settingsBuffer == 0)
                return 0;

            try
            {
                if (!TryGetClientPackage(context, settingsBuffer, out var packageName))
                    return 0;

                var tasker = LogisticsGetTasker(context);
                if (tasker == 0 || LogisticsIsStopping(tasker))
                    return 0;
                var controller = LogisticsGetController(tasker);
                if (controller == 0)
                    return 0;

                if (!WakeUnlockBridge.TryWakeUnlock(tasker))
                    return 0;

                return StartClient(controller, packageName, tasker) ? (byte)1 : (byte)0;
            }
            finally
            {
                LogisticsDestroyString(settingsBuffer);
            }
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[安卓后勤] 到点启动游戏失败：{error.Message}");
            return 0;
        }
    }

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
                    ["focus"] = new System.Text.Json.Nodes.JsonObject
                    {
                        ["Node.Action.Succeeded"] = MatrCreateJsonStringNode(message)
                    }
                }
            };
            return LogisticsOverridePipeline(context, MatrSerializeJsonNode(patch));
        }
        LogisticsGuiLog(context, message);
        var result = LogisticsWaitUntil(tasker, deadline);
        if (result != 0)
            LogisticsGuiLog(context, LogisticsCountdownFinishedMessage);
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
            if (!LogisticsWriteState(context, 0, 0, hasCountdown: false))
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
                    return LogisticsWriteState(context, check, armTimer ? check : 0, hasCountdown: false) ? (byte)1 : (byte)0;
                }

                var completion = capturedAt + seconds * 1000L;
                var nextCheck = armTimer ? LogisticsWaitDeadline(completion, capturedAt, interval) : 0;
                return LogisticsWriteState(context, completion, nextCheck, hasCountdown: true) ? (byte)1 : (byte)0;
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
            var lowPower = options.RootElement.TryGetProperty("low_power", out var lowPowerValue) &&
                lowPowerValue.ValueKind == JsonValueKind.True;
            var screenOffAfterWait = lowPower &&
                (!options.RootElement.TryGetProperty("screen_off_after_wait", out var screenOffValue) ||
                 screenOffValue.ValueKind == JsonValueKind.True);
            var hasCountdown = state.HasCountdown && state.Completion > 0;
            var deadline = lowPower && hasCountdown
                ? state.Completion
                : LogisticsWaitDeadline(state.Completion, Environment.TickCount64, interval);
            var seconds = Math.Max(0, (int)Math.Ceiling((deadline - Environment.TickCount64) / 1000d));
            LogisticsGuiLog(context, $"[后勤计时] 倒计时开始：{LogisticsFormatDuration(seconds)}");

            if (lowPower && hasCountdown)
            {
                if (LogisticsStopClient(context))
                    LogisticsGuiLog(context, "[后勤计时] 已关闭游戏，等待归队时间");
                else
                    Console.Error.WriteLine("[安卓后勤] 关闭游戏失败，继续等待并在归队时间重新启动。");

                if (screenOffAfterWait && WakeUnlockBridge.TryLockAndSleep(tasker))
                    LogisticsGuiLog(context, "[后勤计时] 已锁屏并熄灭屏幕，等待归队时间");
                else if (screenOffAfterWait)
                    Console.Error.WriteLine("[安卓后勤] 锁屏熄屏失败，保持当前屏幕状态继续等待。");
            }

            var result = LogisticsWaitUntil(
                tasker,
                deadline,
                lowPower && hasCountdown
                    ? () => LogisticsGuiLog(context, "[后勤计时] 30 秒后结束等待并启动游戏", notify: true)
                    : null);
            if (result == 0)
                return 0;

            // 等待结束立即输出统一结果，不受后续 next 改写或启动游戏失败影响。
            LogisticsGuiLog(context, LogisticsCountdownFinishedMessage);
            if (lowPower && hasCountdown)
            {
                if (!LogisticsSetSmartWaitNext(context, "MatrAndroidLogisticsStartClient"))
                    return 0;
                LogisticsGuiLog(context, "[后勤计时] 已到归队时间，准备启动游戏");
            }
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
                if (!LogisticsWriteState(context, state.Completion, 0, state.HasCountdown))
                    return 0;
                LogisticsGuiLog(context, LogisticsCountdownFinishedMessage);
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
        => LogisticsWaitUntil(tasker, deadline, null);

    private static byte LogisticsWaitUntil(nint tasker, long deadline, Action? onNotification)
    {
        var notificationSent = false;
        while (!LogisticsIsStopping(tasker))
        {
            var remaining = deadline - Environment.TickCount64;
            if (!notificationSent && onNotification is not null &&
                remaining <= LogisticsNotificationLeadSeconds * 1000L)
            {
                onNotification();
                notificationSent = true;
            }
            if (remaining <= 0)
            {
                Console.Error.WriteLine("[后勤计时] 倒计时结束，继续检查远征。");
                return 1;
            }
            Thread.Sleep((int)Math.Min(remaining, LogisticsStopPollMs));
        }
        return 0;
    }

    private static bool LogisticsWaitForFreshFrame(nint tasker, nint controller)
    {
        var image = LogisticsCreateImage();
        if (image == 0)
            return false;

        try
        {
            var deadline = Environment.TickCount64 + LogisticsFreshFrameTimeoutMs;
            while (!LogisticsIsStopping(tasker) && Environment.TickCount64 < deadline)
            {
                if (LogisticsCapture(tasker, controller, image) && LogisticsImageHasVisiblePixels(image))
                    return true;

                Thread.Sleep(LogisticsStopPollMs);
            }

            Console.Error.WriteLine("[安卓后勤] 启动后截图仍为空白，放弃进入本丸识别。");
            return false;
        }
        finally
        {
            LogisticsDestroyImage(image);
        }
    }

    private static bool LogisticsImageHasVisiblePixels(nint image)
    {
        var channels = LogisticsImageGetType(image) switch
        {
            16 => 3,
            24 => 4,
            _ => 0,
        };
        var pixels = (byte*)LogisticsImageGetRawData(image);
        if (channels == 0 || pixels == null)
            return false;

        // 采样整张截图的网格，排除 StaleFrameGuard 留下的全黑帧，同时避免逐像素扫描的开销。
        for (var y = 0; y < LogisticsImageHeight; y += 24)
        {
            for (var x = 0; x < LogisticsImageWidth; x += 24)
            {
                var offset = (y * LogisticsImageWidth + x) * channels;
                if (pixels[offset] > 8 || pixels[offset + 1] > 8 || pixels[offset + 2] > 8)
                    return true;
            }
        }

        return false;
    }

    private static string LogisticsFormatDuration(int seconds)
    {
        var duration = TimeSpan.FromSeconds(seconds);
        return duration.TotalDays >= 1
            ? $"{(int)duration.TotalDays}.{duration:hh\\:mm\\:ss}"
            : duration.ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture);
    }

    private static bool LogisticsStopClient(nint context)
    {
        var settingsBuffer = LogisticsCreateString();
        if (settingsBuffer == 0)
            return false;

        try
        {
            if (!TryGetClientPackage(context, settingsBuffer, out var packageName))
                return false;

            var tasker = LogisticsGetTasker(context);
            if (tasker == 0 || LogisticsIsStopping(tasker))
                return false;
            var controller = LogisticsGetController(tasker);
            if (controller == 0)
                return false;

            var stop = MaaControllerPostStopApp(controller, packageName);
            if (stop <= 0 || MaaControllerWait(controller, stop) != MaaStatusSucceeded)
            {
                Console.Error.WriteLine($"[安卓后勤] 停止游戏失败：{packageName}");
                return false;
            }

            Console.Error.WriteLine($"[安卓后勤] 已停止游戏：{packageName}");
            return true;
        }
        finally
        {
            LogisticsDestroyString(settingsBuffer);
        }
    }

    private static bool LogisticsSetSmartWaitNext(nint context, string entry)
    {
        var next = new System.Text.Json.Nodes.JsonArray();
        next.Add(MatrCreateJsonStringNode(entry));
        var patch = new System.Text.Json.Nodes.JsonObject
        {
            ["E_SmartWait"] = new System.Text.Json.Nodes.JsonObject { ["next"] = next },
        };
        return LogisticsOverridePipeline(context, MatrSerializeJsonNode(patch)) != 0;
    }

    private static bool LogisticsWriteState(nint context, long completion, long nextCheck, bool hasCountdown)
    {
        var json = FormattableString.Invariant(
            $"{{\"{LogisticsStateNode}\":{{\"attach\":{{\"completion\":{completion},\"next_check\":{nextCheck},\"has_countdown\":{hasCountdown.ToString().ToLowerInvariant()}}}}}}}");
        return LogisticsOverridePipeline(context, json) != 0;
    }

    private static (long Completion, long NextCheck, bool HasCountdown) LogisticsReadState(nint context)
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
            var hasCountdown = attach.TryGetProperty("has_countdown", out var value) &&
                value.ValueKind == JsonValueKind.True;
            return (attach.GetProperty("completion").GetInt64(), attach.GetProperty("next_check").GetInt64(), hasCountdown);
        }
        finally
        {
            LogisticsDestroyString(buffer);
        }
    }
    private static void LogisticsGuiLog(
        nint context,
        string message,
        bool notify = false,
        string? fileContent = null,
        bool fileOnly = false)
    {
        // 使用框架日志事件送到界面，不依赖 Agent 的控制台输出。
        System.Text.Json.Nodes.JsonNode focus;
        if (fileOnly)
        {
            focus = new System.Text.Json.Nodes.JsonObject
            {
                ["content"] = MatrCreateJsonStringNode(message),
                ["display"] = new System.Text.Json.Nodes.JsonArray { MatrCreateJsonStringNode("file") }
            };
        }
        else if (notify)
        {
            var entry = new System.Text.Json.Nodes.JsonObject
            {
                ["content"] = MatrCreateJsonStringNode(message),
                ["display"] = new System.Text.Json.Nodes.JsonArray
                {
                    MatrCreateJsonStringNode("log"),
                    MatrCreateJsonStringNode("notification"),
                },
            };
            // 安卓会话记录器会保存实时日志；附带文件正文后，同一事件可用业务格式落盘而不重复记录。
            if (!string.IsNullOrWhiteSpace(fileContent))
                entry["file_content"] = MatrCreateJsonStringNode(fileContent);
            focus = entry;
        }
        else
        {
            focus = MatrCreateJsonStringNode(message);
        }
        var node = new System.Text.Json.Nodes.JsonObject
        {
            ["pre_delay"] = 0,
            ["post_delay"] = 0,
            ["focus"] = new System.Text.Json.Nodes.JsonObject
            {
                ["Node.Action.Succeeded"] = focus,
            },
            ["next"] = new System.Text.Json.Nodes.JsonArray()
        };
        var patch = new System.Text.Json.Nodes.JsonObject { ["MatrAndroidLogisticsMessage"] = node };
        if (LogisticsRunTask(context, "MatrAndroidLogisticsMessage", MatrSerializeJsonNode(patch)) <= 0)
            Console.Error.WriteLine($"[安卓后勤] 界面日志提交失败：{message}");
    }
}
