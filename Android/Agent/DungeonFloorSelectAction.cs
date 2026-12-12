using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

internal static unsafe partial class Program
{
    private static bool RegisterDungeonActions()
        => DungeonRegisterAction("DungeonFloorSelectAction", &DungeonSelectFloor, 0) != 0;

    [UnmanagedCallersOnly]
    private static byte DungeonSelectFloor(nint context, long taskId, nint nodeName,
        nint actionName, nint actionParam, long recognitionId, TargetBox* box, nint data)
    {
        try
        {
            using var document = JsonDocument.Parse(Marshal.PtrToStringUTF8(actionParam) ?? "{}");
            var parameters = document.RootElement;
            var target = 51;
            if (parameters.TryGetProperty("target_floor", out var value))
            {
                target = value.ValueKind == JsonValueKind.String
                    ? int.Parse(value.GetString()!, System.Globalization.CultureInfo.InvariantCulture)
                    : value.GetInt32();
                target = Math.Clamp(target, 1, 99);
            }

            // 默认坐标取自桌面地下城的层数选项，兼容已有的动作参数覆盖。
            var floor = DungeonReadRegion(parameters, "floor_roi", new(279, 167, 38, 50));
            var tensUp = DungeonReadRegion(parameters, "tens_up", new(988, 275, 54, 18));
            var tensDown = DungeonReadRegion(parameters, "tens_down", new(988, 412, 54, 18));
            var onesUp = DungeonReadRegion(parameters, "ones_up", new(1058, 275, 54, 18));
            var onesDown = DungeonReadRegion(parameters, "ones_down", new(1058, 412, 54, 18));

            using var session = new DungeonSession(context);
            var current = session.ReadStableFloor(floor);
            while (current != target)
            {
                // 10 层向个位层数切换时先调个位，避开无效的 00 层。
                var adjustTens = current / 10 != target / 10 && (current != 10 || target >= 10);
                var step = adjustTens ? 10 : 1;
                var increase = adjustTens ? current / 10 < target / 10 : current % 10 < target % 10;
                var button = adjustTens ? (increase ? tensUp : tensDown) : (increase ? onesUp : onesDown);
                var expected = current + (increase ? step : -step);

                session.Click(button);
                current = session.ReadStableFloor(floor, expected);
            }

            session.CheckStopping();
            Console.WriteLine($"[DungeonFloorSelect] 已确认地下城 {current} 层");
            return 1;
        }
        catch (OperationCanceledException)
        {
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[DungeonFloorSelect] 选层失败：{error.Message}");
            return 0;
        }
    }

    private readonly record struct DungeonRegion(int X, int Y, int Width, int Height);

    private static DungeonRegion DungeonReadRegion(JsonElement parameters, string name, DungeonRegion fallback)
    {
        if (!parameters.TryGetProperty(name, out var value))
            return fallback;
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() != 4)
            throw new FormatException($"参数 {name} 需要四个整数");

        var region = new DungeonRegion(value[0].GetInt32(), value[1].GetInt32(), value[2].GetInt32(), value[3].GetInt32());
        if (region.X < 0 || region.Y < 0 || region.Width <= 0 || region.Height <= 0 ||
            region.Width > DungeonWidth - region.X || region.Height > DungeonHeight - region.Y)
            throw new FormatException($"参数 {name} 超出地下城画面范围");
        return region;
    }

    private static int? DungeonParseFloor(string? text)
    {
        var normalized = Regex.Replace(text ?? string.Empty, @"\s+", "").Replace('O', '0').Replace('o', '0');
        var digits = Regex.Matches(normalized, "[0-9]+");
        if (digits.Count == 1 && digits[0].Length <= 2 &&
            int.TryParse(digits[0].ValueSpan, out var floor) && floor is >= 1 and <= 99)
            return floor;
        return null;
    }
}
