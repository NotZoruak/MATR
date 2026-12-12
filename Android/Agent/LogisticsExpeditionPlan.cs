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
            var armTimer = options.RootElement.TryGetProperty("arm_timer", out var timer) && timer.GetBoolean();
            var patch = CreateExpeditionPlanPatch(definition.RootElement.GetProperty("attach"), armTimer);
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
        for (var team = 1; team <= 5; team++)
        {
            var active = plan.TryGetProperty($"team{team}", out var map) && map.ValueKind != JsonValueKind.Null;
            patch[$"E_CheckTeam{team}"] = new JsonObject { ["enabled"] = active };
            if (!active)
                continue;

            patch[$"E_SelectMap{team}"] = CreateExpeditionMapClick(map.GetProperty("era"));
            patch[$"E_ClickSmallMap{team}"] = CreateExpeditionMapClick(map.GetProperty("region"));
        }

        patch[armTimer ? "E_TimerStart" : "E_SmartWait"] = new JsonObject
        {
            ["action"] = new JsonObject
            {
                ["type"] = "Custom",
                ["custom_action"] = armTimer ? "ExpeditionTimerAction" : "SmartWaitAction",
                ["custom_action_param"] = new JsonObject { ["interval"] = LogisticsReadInterval(plan) }
            }
        };
        return patch;
    }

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
