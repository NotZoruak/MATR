using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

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
            using var image = binding.GetImage();
            if (image is null) return 1;

            var rewards = new List<string>();
            foreach (var row in root.GetProperty("rois").EnumerateArray())
            {
                var text = binding.GetText(row[0].GetInt32(), row[1].GetInt32(),
                    row[2].GetInt32(), row[3].GetInt32(), image);
                foreach (Match match in Regex.Matches(text, @"获得\s*([^×xX\s]+)\s*(?:[×xX]\s*)+(\d+)"))
                {
                    var resource = match.Groups[1].Value switch
                    {
                        "末炭" => "木炭",
                        "冷材" => "冷却材",
                        var label => label
                    };
                    rewards.Add($"{resource}x{match.Groups[2].Value}");
                }
            }
            if (rewards.Count > 0)
                LogisticsGuiLog(context, $"[{root.GetProperty("task").GetString()}] 资源点获取 {string.Join(" ", rewards)}");
        }
        catch (OperationCanceledException) { return 0; }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[资源点] 读取奖励失败：{error.Message}");
        }
        return 1;
    }
}
