using MFAAvalonia.Services;
using System.Runtime.InteropServices;
using System.Text.Json;

internal static unsafe partial class Program
{
    private static string DailyInstance(nint context)
    {
        using var node = ReadTaskNode(context, "DailyTask");
        return node.RootElement.GetProperty("attach").GetProperty("configuration").GetString()
            ?? throw new InvalidOperationException("缺少日课配置标识");
    }

    internal static bool RegisterDailyCallbacks() =>
        DailyRegisterAction("DailyTaskCompletionMarkAction", &DailyMark, 0) != 0 &&
        DailyRegisterRecognition("DailyTaskStepRecognition", &DailyStep, 0) != 0;

    [UnmanagedCallersOnly]
    private static byte DailyMark(nint context, long taskId, nint node, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data)
    {
        try
        {
            using var options = DailyReadOptions(parameters);
            var item = DailyString(options.RootElement, "item");
            var required = DailyInt(options.RootElement, "required_count", 1);
            if (string.IsNullOrWhiteSpace(item))
                return 0;
            var count = DailyTaskCompletionService.RecordProgress(DailyInstance(context), item, required, DateTime.UtcNow);
            Console.Error.WriteLine($"[安卓日课] 已记录 {item}：{count}/{required}");
            return 1;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[安卓日课] 记录进度失败：{error.Message}");
            return 0;
        }
    }

    [UnmanagedCallersOnly]
    private static byte DailyStep(nint context, long taskId, nint node, nint name,
        nint parameters, nint image, TargetBox* roi, nint data, TargetBox* outBox, nint outDetail)
    {
        try
        {
            using var options = DailyReadOptions(parameters);
            var item = DailyString(options.RootElement, "item");
            var required = DailyInt(options.RootElement, "required_count", 1);
            if (string.IsNullOrWhiteSpace(item) || !DailyTaskCompletionService.ShouldRun(DailyInstance(context), item, required, DateTime.UtcNow))
                return 0;
            if (roi != null && outBox != null)
                *outBox = *roi;
            if (outDetail != 0)
                LogisticsSetString(outDetail, "{}");
            return 1;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[安卓日课] 读取进度失败：{error.Message}");
            return 0;
        }
    }

    private static JsonDocument DailyReadOptions(nint parameters) =>
        ReadCallbackOptions(parameters);

    private static string? DailyString(JsonElement value, string name) =>
        value.TryGetProperty(name, out var result) && result.ValueKind == JsonValueKind.String ? result.GetString() : null;

    private static int DailyInt(JsonElement value, string name, int fallback) =>
        value.TryGetProperty(name, out var result) && result.ValueKind == JsonValueKind.Number && result.TryGetInt32(out var number) ? number : fallback;

    [LibraryImport(AgentLibrary, EntryPoint = "MaaAgentServerRegisterCustomAction", StringMarshalling = StringMarshalling.Utf8)]
    private static partial byte DailyRegisterAction(string name,
        delegate* unmanaged<nint, long, nint, nint, nint, long, TargetBox*, nint, byte> callback, nint data);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaAgentServerRegisterCustomRecognition", StringMarshalling = StringMarshalling.Utf8)]
    private static partial byte DailyRegisterRecognition(string name,
        delegate* unmanaged<nint, long, nint, nint, nint, nint, TargetBox*, nint, TargetBox*, nint, byte> callback, nint data);
}
