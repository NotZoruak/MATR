using System.Runtime.InteropServices;
using System.Text.Json;

internal static unsafe partial class Program
{
    internal static string ReadCallbackBestText(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        return root.ValueKind == JsonValueKind.Object && root.TryGetProperty("best", out var best) &&
            best.ValueKind == JsonValueKind.Object && best.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String
            ? text.GetString() ?? "" : "";
    }
    // MaaFW 未配置自定义参数时会传入 JSON null，按空对象使用默认参数。
    private static JsonDocument ReadCallbackOptions(nint pointer)
    {
        var text = Marshal.PtrToStringUTF8(pointer);
        var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text);
        if (document.RootElement.ValueKind == JsonValueKind.Object)
            return document;
        var kind = document.RootElement.ValueKind;
        document.Dispose();
        if (kind == JsonValueKind.Null)
            return JsonDocument.Parse("{}");
        throw new FormatException("自定义回调参数必须为对象或 null。");
    }
}
