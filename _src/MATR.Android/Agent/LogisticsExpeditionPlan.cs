using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static unsafe partial class Program
{
    [UnmanagedCallersOnly]
    private static byte ApplyExpeditionPlan(nint context, long taskId, nint node, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data)
    {
        if (LogisticsIsStopping(LogisticsGetTasker(context)))
            return 0;

        var buffer = MaaStringBufferCreate();
        if (buffer == 0)
            return 0;

        try
        {
            if (MaaContextGetNodeData(context, "MatrAndroidExpeditionPlan", buffer) == 0)
                return 0;

            var json = Marshal.PtrToStringUTF8(MaaStringBufferGet(buffer));
            using var definition = JsonDocument.Parse(json ?? "{}");
            using var options = LogisticsReadOptions(parameters);
            var armTimer = options.RootElement.ValueKind == JsonValueKind.Object &&
                options.RootElement.TryGetProperty("arm_timer", out var timer) &&
                timer.ValueKind == JsonValueKind.True;
            // 旧版本或尚未保存全局远征设置时，节点数据可能是 null。
            // 这种情况应按“没有启用同步远征”继续当前任务，不能让日课整张任务失败。
            var attach = definition.RootElement.ValueKind == JsonValueKind.Object &&
                definition.RootElement.TryGetProperty("attach", out var attachElement) &&
                attachElement.ValueKind == JsonValueKind.Object
                ? attachElement
                : default;
            var patch = CreateExpeditionPlanPatch(attach, armTimer);
            return MaaContextOverridePipeline(context, patch.ToJsonString());
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[同步远征] 全局远征计划无效：{error.Message}");
            return 0;
        }
        finally
        {
            MaaStringBufferDestroy(buffer);
        }
    }

    private static JsonObject CreateExpeditionPlanPatch(JsonElement plan, bool armTimer)
    {
        var patch = new JsonObject();
        var hasPlan = plan.ValueKind == JsonValueKind.Object;
        for (var team = 1; team <= 5; team++)
        {
            var map = default(JsonElement);
            var active = hasPlan && plan.TryGetProperty($"team{team}", out map) &&
                TryReadMap(map, out _, out _);
            patch[$"E_CheckTeam{team}"] = new JsonObject { ["enabled"] = active };
            if (!active)
                continue;

            TryReadMap(map, out var era, out var region);
            patch[$"E_SelectMap{team}"] = CreateExpeditionMapClick(era);
            patch[$"E_ClickSmallMap{team}"] = CreateExpeditionMapClick(region);
        }

        patch[armTimer ? "E_TimerStart" : "E_SmartWait"] = new JsonObject
        {
            ["action"] = new JsonObject
            {
                ["type"] = "Custom",
                ["custom_action"] = armTimer ? "ExpeditionTimerAction" : "SmartWaitAction",
                ["custom_action_param"] = new JsonObject
                {
                    ["interval"] = hasPlan ? LogisticsReadInterval(plan) : 600,
                    ["wait"] = !armTimer
                }
            }
        };
        return patch;
    }

    private static bool TryReadMap(JsonElement map, out JsonElement era, out JsonElement region)
    {
        era = default;
        region = default;
        if (map.ValueKind != JsonValueKind.Object ||
            !map.TryGetProperty("era", out era) ||
            !map.TryGetProperty("region", out region))
            return false;

        return IsMapRectangle(era) && IsMapRectangle(region);
    }

    private static bool IsMapRectangle(JsonElement rectangle) =>
        rectangle.ValueKind == JsonValueKind.Array && rectangle.GetArrayLength() == 4;

    private static JsonObject CreateExpeditionMapClick(JsonElement rectangle)
    {
        if (rectangle.ValueKind != JsonValueKind.Array || rectangle.GetArrayLength() != 4)
            throw new InvalidOperationException("远征地图点击范围须为四个整数。");

        var x = rectangle[0].GetInt32();
        var y = rectangle[1].GetInt32();
        var width = rectangle[2].GetInt32();
        var height = rectangle[3].GetInt32();
        if (x < 0 || y < 0 || width <= 0 || height <= 0 ||
            (long)x + width > LogisticsImageWidth || (long)y + height > LogisticsImageHeight)
            throw new InvalidOperationException("远征地图点击范围超出游戏画面。");

        return new JsonObject
        {
            ["action"] = new JsonObject
            {
                ["type"] = "Click",
                ["param"] = new JsonObject { ["target"] = new JsonArray(x, y, width, height) }
            }
        };
    }
}
