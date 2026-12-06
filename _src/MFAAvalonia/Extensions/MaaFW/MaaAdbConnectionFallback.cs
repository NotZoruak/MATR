using MaaFramework.Binding;
using Newtonsoft.Json.Linq;

namespace MFAAvalonia.Extensions.MaaFW;

/// <summary>
/// ADB 截图方式连接失败时的降级策略。
/// </summary>
public static class MaaAdbConnectionFallback
{
    /// <summary>通过 MaaFW 命令配置将重连限制在目标设备，保留其余识别和输入配置。</summary>
    public static string WithIsolatedRecovery(string? config, string serial)
    {
        var root = string.IsNullOrWhiteSpace(config) ? new JObject() : JObject.Parse(config);
        var commands = root["command"] as JObject ?? new JObject();
        commands["KillServer"] = serial.Contains(':')
            ? new JArray("{ADB}", "disconnect", "{ADB_SERIAL}")
            : string.IsNullOrWhiteSpace(serial)
                ? new JArray("{ADB}", "get-state")
                : new JArray("{ADB}", "-s", "{ADB_SERIAL}", "reconnect");
        root["command"] = commands;
        return root.ToString(Newtonsoft.Json.Formatting.None);
    }

    /// <summary>
    /// MuMu 专用截图方式不可用时回退到通用 ADB 截图方式。
    /// </summary>
    public static AdbScreencapMethods GetFallbackScreenCap(AdbScreencapMethods screenCap) =>
        screenCap.HasFlag(AdbScreencapMethods.EmulatorExtras)
            ? AdbScreencapMethods.Default
            : screenCap;
}
