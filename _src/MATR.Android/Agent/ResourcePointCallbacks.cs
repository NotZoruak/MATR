using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using MFAAvalonia.Helper;
using MaaFramework.Binding;

internal static unsafe partial class Program
{
    [UnmanagedCallersOnly]
    private static byte LogResourcePoint(nint context, long taskId, nint node, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data)
    {
        try
        {
            using var options = ReadCallbackOptions(parameters);
            var root = options.RootElement;
            var binding = new AndroidMixContext(context);
            var rows = root.GetProperty("rois").EnumerateArray()
                .Select(row => new MaaNode { OnlyRec = true, Roi = row.EnumerateArray().Select(v => v.GetInt32()).ToList() }).ToArray();
            var expected = root.TryGetProperty("expected", out var word) ? word.GetString() ?? "获得" : "获得";
            int Option(string key, int fallback) =>
                root.TryGetProperty(key, out var value) ? value.GetInt32() : fallback;

            (string Text, bool? Marker) ReadFrame(bool checkMarker)
            {
                using var image = binding.GetImage();
                if (image is null) return ("", null);
                var text = string.Join("\n", rows.Select(row =>
                    binding.RunRecognition(row, image) is { } detail ? ReadCallbackBestText(detail.Detail) : ""));
                if (!checkMarker || HasRewardText(text, expected)) return (text, null);

                // 同帧复核标志，区分确实未命中和识别详情不可用。
                var id = LogisticsRunRecognition(context, "TemplateMatch",
                    """{"roi":[1125,577,33,26],"template":["templates/Common/drop/资源点.png"],"threshold":[0.8],"green_mask":true}""",
                    image.NativeHandle);
                byte hit = 0;
                if (id <= 0 || LogisticsGetRecognitionDetail(LogisticsGetTasker(context), id, 0, 0, &hit, null, 0, 0, 0) == 0)
                    return (text, null);
                return (text, hit != 0);
            }

            var interval = Math.Max(50, Option("poll_interval", 200));
            var result = CollectResourcePoint(expected, Math.Max(0, Option("detect_timeout", 2500)),
                Math.Max(1000, Option("timeout", 120000)), ReadFrame,
                () => ActionParamHelper.SleepWithStopCheck(binding, interval), () => Environment.TickCount64);
            var task = root.TryGetProperty("task", out var label) ? label.GetString() : null;
            if (result.Rewards.Count > 0)
                LogisticsGuiLog(context, $"[{(string.IsNullOrWhiteSpace(task) ? "资源点" : task)}] 资源点获取 {string.Join(" ", result.Rewards)}");
            if (!result.Closed)
            {
                Console.Error.WriteLine("[资源点] 等待奖励弹窗消失超时");
                return 0;
            }
            return 1;
        }
        catch (OperationCanceledException) { return 0; }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[资源点] 读取奖励失败：{error.Message}");
            return 0;
        }
    }

    private static bool HasRewardText(string text, string expected) =>
        text.Replace(" ", "").Contains(expected, StringComparison.Ordinal);

    internal static (bool Closed, IReadOnlyList<string> Rewards) CollectResourcePoint(
        string expected, int detectTimeout, int timeout, Func<bool, (string Text, bool? Marker)> read,
        Action wait, Func<long> now)
    {
        var best = read(false).Text;
        var start = now();
        while (!HasRewardText(best, expected))
        {
            // 共用模板也可能来自修行申请，未见奖励时交还原流程。
            if (now() - start >= detectTimeout) return (true, []);
            wait();
            best = read(false).Text;
        }

        start = now();
        var absent = 0;
        while (now() - start < timeout)
        {
            wait();
            var frame = read(true);
            var visible = HasRewardText(frame.Text, expected);
            absent = ResourcePointRewardParser.CountAbsentFrames(visible, frame.Marker, absent);
            if (absent >= 2) break;
            if (visible && ResourcePointRewardParser.IsMoreComplete(best, frame.Text))
                best = frame.Text;
        }
        return (absent >= 2, ResourcePointRewardParser.Parse(best));
    }
}

// 桌面资源动作由宿主单文件编译，此处保持相同的解析规则。
internal static class ResourcePointRewardParser
{
    private static readonly IReadOnlyDictionary<string, string> ResourceNameMappings =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["末炭"] = "木炭",
            ["冷材"] = "冷却材"
        };

    // 先比较资源条数，再比较数量的总位数；完整度相同时保留已有读数，不取数值最大值。
    public static bool IsMoreComplete(string previous, string current)
    {
        var oldParts = Parse(previous);
        var newParts = Parse(current);
        if (oldParts.Count != newParts.Count)
            return newParts.Count > oldParts.Count;
        var oldDigits = 0;
        var newDigits = 0;
        foreach (var part in oldParts)
            oldDigits += part.Length - part.LastIndexOf('x') - 1;
        foreach (var part in newParts)
            newDigits += part.Length - part.LastIndexOf('x') - 1;
        return newDigits > oldDigits;
    }

    // 截图或识别详情缺失属于未知状态，不能作为弹窗消失的证据。
    public static int CountAbsentFrames(bool hasText, bool? hasTemplate, int previous) =>
        !hasText && hasTemplate == false ? previous + 1 : 0;

    public static IReadOnlyList<string> Parse(string text)
    {
        var parts = new List<string>();
        // OCR 可能把乘号识别为全角乘号或半角字母 x/X，甚至混出「x×65」这类变体（如「获得玉钢x×65」），
        // 因此乘号段允许连续出现多个 [×xX]。
        var matches = Regex.Matches(text, @"获得\s*(?<name>[^×xX\s]+)\s*(?:[×xX]\s*)+(?<count>\d+)");
        foreach (Match match in matches)
        {
            var rawName = match.Groups["name"].Value;
            var name = ResourceNameMappings.GetValueOrDefault(rawName, rawName);
            parts.Add($"{name}x{match.Groups["count"].Value}");
        }

        // 资源点中的委托符固定只会掉落一个；数量末位被 OCR 截断时按该规则补全。
        if (parts.Count == 0 && Regex.IsMatch(text, @"获得\s*委托符\s*[×xX]+\s*$"))
            parts.Add("委托符x1");

        return parts;
    }
}
