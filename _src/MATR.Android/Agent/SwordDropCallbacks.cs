using System.Runtime.InteropServices;
using System.Text.Json;
using MFAAvalonia.Extensions.MaaFW.Custom;

internal static unsafe partial class Program
{
    private static readonly Lazy<Dictionary<string, string>> DropCatalog = new(LoadDropCatalog);

    private static Dictionary<string, string> LoadDropCatalog()
    {
        using var stream = typeof(Program).Assembly.GetManifestResourceStream("SwordBookCatalog.json")
            ?? throw new InvalidOperationException("缺少刀剑名册");
        using var catalog = JsonDocument.Parse(stream);
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in catalog.RootElement.EnumerateArray())
        {
            if (item.TryGetProperty("typeOnly", out var flag) && flag.ValueKind == JsonValueKind.True)
                continue;
            map.TryAdd(item.GetProperty("name").GetString()!, item.GetProperty("type").GetString()!);
        }
        return map;
    }

    [UnmanagedCallersOnly]
    private static byte NotifySwordDrop(nint context, long taskId, nint node, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data)
    {
        try
        {
            using var options = ReadCallbackOptions(parameters);
            var target = options.RootElement.GetProperty("click");
            var binding = new AndroidMixContext(context);
            try
            {
                ReportSelectedDrop(context, binding, options.RootElement.GetProperty("roi"));
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                Console.Error.WriteLine($"[掉落播报] 跳过本次播报：{error.Message}");
            }
            // 使用共享流程确认的掉落画面及点击范围，播报开关不影响关闭弹窗。
            binding.ClickWithProgress(target[0].GetInt32() + target[2].GetInt32() / 2,
                target[1].GetInt32() + target[3].GetInt32() / 2);
            return 1;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[刀剑掉落] 处理失败：{error.Message}");
            return 0;
        }
    }

    private static void ReportSelectedDrop(nint context, AndroidMixContext binding, JsonElement roi)
    {
        var buffer = MaaStringBufferCreate();
        if (buffer == 0) return;
        try
        {
            if (MaaContextGetNodeData(context, "MatrAndroidSettings", buffer) == 0) return;
            using var json = JsonDocument.Parse(Marshal.PtrToStringUTF8(MaaStringBufferGet(buffer)) ?? "{}");
            var enabled = json.RootElement.TryGetProperty("attach", out var settings) &&
                settings.ValueKind == JsonValueKind.Object &&
                settings.TryGetProperty("sword_drop_notification", out var active) &&
                active.ValueKind == JsonValueKind.True;
            using var image = binding.GetImage();
            if (image == null) return;
            var text = binding.GetText(roi[0].GetInt32(), roi[1].GetInt32(),
                roi[2].GetInt32(), roi[3].GetInt32(), image);
            if (!SwordNameResolver.TryResolve(text, DropCatalog.Value, out var sword)) return;
            var announce = enabled && settings.TryGetProperty($"drop_sword:{sword}", out var selected) &&
                selected.ValueKind == JsonValueKind.True;
            // 沿用桌面掉落识别的动画标记区域，排除特化动画。
            if (SwordDropNotificationMatcher.GetAnimationKind(binding.GetText(131, 354, 136, 126, image))
                == SwordDropAnimationKind.Specialization) return;
            // 未选中播报的刀剑只写会话日志，供日报和月报统计。
            LogisticsGuiLog(context, SwordDropNotificationMatcher.FormatMessage(DropCatalog.Value[sword], sword),
                fileOnly: !announce);
        }
        finally
        {
            MaaStringBufferDestroy(buffer);
        }
    }
}
