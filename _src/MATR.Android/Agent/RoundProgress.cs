using System.Runtime.InteropServices;
using System.Text.Json;

internal static unsafe partial class Program
{
    [LibraryImport(AgentLibrary, StringMarshalling = StringMarshalling.Utf8)]
    private static partial byte MaaContextGetHitCount(nint context, string nodeName, out ulong count);

    [UnmanagedCallersOnly]
    private static byte ReportRound(nint context, long taskId, nint node, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data)
    {
        var message = "完成一圈";
        try
        {
            using var options = ReadCallbackOptions(parameters);
            message = options.RootElement.GetProperty("message").GetString() ?? message;
            var counter = options.RootElement.GetProperty("counter").GetString();
            if (counter != null && MaaContextGetHitCount(context, counter, out var current) != 0)
                message = FormatRoundProgress(message, current, ReadRoundTotal(context, counter));
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[轮次进度] 读取失败：{error.Message}");
        }

        // 日志失败不能改变任务结果，也不能触发再次出阵。
        try { LogisticsGuiLog(context, message); }
        catch (Exception error) { Console.Error.WriteLine($"[轮次进度] 显示失败：{error.Message}"); }
        return 1;
    }

    private static ulong ReadRoundTotal(nint context, string counter)
    {
        var buffer = MaaStringBufferCreate();
        if (buffer == 0) return 0;
        try
        {
            if (MaaContextGetNodeData(context, counter, buffer) == 0) return 0;
            using var json = JsonDocument.Parse(Marshal.PtrToStringUTF8(MaaStringBufferGet(buffer)) ?? "{}");
            return json.RootElement.TryGetProperty("max_hit", out var limit) && limit.TryGetUInt64(out var total)
                ? total : 0;
        }
        finally { MaaStringBufferDestroy(buffer); }
    }

    internal static string FormatRoundProgress(string message, ulong current, ulong total) =>
        current > 0 && current <= total ? $"{message}（{current}/{total}）" : message;
}
