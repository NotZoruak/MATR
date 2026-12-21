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
            var standalone = options.RootElement.ValueKind == JsonValueKind.Object &&
                options.RootElement.TryGetProperty("standalone", out var standaloneValue) &&
                standaloneValue.ValueKind == JsonValueKind.True;
            // 兼容旧版未保存远征计划时返回的空数据。
            var attach = definition.RootElement.ValueKind == JsonValueKind.Object &&
                definition.RootElement.TryGetProperty("attach", out var attachElement) &&
                attachElement.ValueKind == JsonValueKind.Object
                ? attachElement
                : default;
            var patch = CreateExpeditionPlanPatch(attach, armTimer, standalone);
            return MaaContextOverridePipeline(context, MatrSerializeJsonNode(patch));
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

    private static JsonObject CreateExpeditionPlanPatch(JsonElement plan, bool armTimer, bool standalone = false)
    {
        var patch = new JsonObject();
        var hasPlan = plan.ValueKind == JsonValueKind.Object;
        // 派遣批次从计划中直接读取地图。关闭远征时仍允许修刀和内番继续。
        var expedition = !hasPlan || !plan.TryGetProperty("expedition_enabled", out var value) ||
            value.ValueKind == JsonValueKind.True;
        var naiban = hasPlan && plan.TryGetProperty("naiban_enabled", out var enabled) &&
            enabled.ValueKind == JsonValueKind.True;
        patch["E_BatchScan"] = new JsonObject { ["enabled"] = expedition };
        if (!armTimer)
        {
            patch["E_TrackerOCR"] = new JsonObject
            {
                ["action"] = new JsonObject
                {
                    ["type"] = MatrCreateJsonStringNode("Custom"),
                    ["custom_action"] = MatrCreateJsonStringNode("ExpeditionTimeTracker"),
                    ["custom_action_param"] = new JsonObject
                    {
                        ["expedition_enabled"] = expedition,
                        ["naiban_enabled"] = naiban
                    }
                }
            };
        }

        patch[armTimer ? "E_TimerStart" : "E_SmartWait"] = new JsonObject
        {
            ["action"] = new JsonObject
            {
                    ["type"] = MatrCreateJsonStringNode("Custom"),
                    ["custom_action"] = MatrCreateJsonStringNode(armTimer ? "ExpeditionTimerAction" : "SmartWaitAction"),
                ["custom_action_param"] = new JsonObject
                {
                    ["interval"] = hasPlan ? LogisticsReadInterval(plan) : 600,
                    ["expedition_enabled"] = expedition,
                    ["naiban_enabled"] = naiban,
                    ["wait"] = !armTimer,
                    ["low_power"] = standalone,
                }
            }
        };
        if (standalone)
        {
            var resumeNext = new JsonArray();
            resumeNext.Add(MatrCreateJsonStringNode("Expedition"));
            patch["WH_CheckIsHome"] = new JsonObject { ["next"] = resumeNext };
        }
        return patch;
    }
}
