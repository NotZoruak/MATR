using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text.Json;

internal static unsafe partial class Program
{
    private static readonly ConcurrentDictionary<string, int> DailyProgress = new(StringComparer.Ordinal);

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
            DailyProgress.AddOrUpdate(item, 1, (_, current) => Math.Min(required, current + 1));
            Console.Error.WriteLine($"[安卓日课] 已记录 {item}：{DailyProgress[item]}/{required}");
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
            if (string.IsNullOrWhiteSpace(item) || !DailyProgress.TryGetValue(item, out var current) || current < required)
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
        JsonDocument.Parse(string.IsNullOrWhiteSpace(Marshal.PtrToStringUTF8(parameters)) ? "{}" : Marshal.PtrToStringUTF8(parameters)!);

    private static string? DailyString(JsonElement value, string name) =>
        value.TryGetProperty(name, out var result) && result.ValueKind == JsonValueKind.String ? result.GetString() : null;

    private static int DailyInt(JsonElement value, string name, int fallback) =>
        value.TryGetProperty(name, out var result) && result.TryGetInt32(out var number) ? number : fallback;

    [LibraryImport(AgentLibrary, EntryPoint = "MaaAgentServerRegisterCustomAction", StringMarshalling = StringMarshalling.Utf8)]
    private static partial byte DailyRegisterAction(string name,
        delegate* unmanaged<nint, long, nint, nint, nint, long, TargetBox*, nint, byte> callback, nint data);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaAgentServerRegisterCustomRecognition", StringMarshalling = StringMarshalling.Utf8)]
    private static partial byte DailyRegisterRecognition(string name,
        delegate* unmanaged<nint, long, nint, nint, nint, nint, TargetBox*, nint, TargetBox*, nint, byte> callback, nint data);
}
