using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using MFAAvalonia.Extensions.MaaFW.Custom;

internal static unsafe partial class Program
{
    private static bool RegisterTaskActions() =>
        MaaAgentServerRegisterCustomAction("DrillDangerCheckAction", &RunTaskAction, 0) != 0 &&
        MaaAgentServerRegisterCustomAction("ForgeCapacityCheckAction", &RunTaskAction, 1) != 0 &&
        MaaAgentServerRegisterCustomAction("MixFindAllowedMaterialAction", &RunTaskAction, 2) != 0 &&
        MaaAgentServerRegisterCustomAction("FormationConfigAction", &RunTaskAction, 3) != 0 &&
        MaaAgentServerRegisterCustomAction("FormationFilterClickAction", &RunTaskAction, 4) != 0 &&
        MaaAgentServerRegisterCustomAction("FormationFindSwordAction", &RunTaskAction, 5) != 0 &&
        MaaAgentServerRegisterCustomAction("FormationEquipStateMachine", &RunTaskAction, 6) != 0;

    [UnmanagedCallersOnly]
    private static byte RunTaskAction(nint context, long taskId, nint node, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data)
    {
        try
        {
            return data switch
            {
                0 => ExecuteDesktopAction(new DrillDangerCheckAction(), context, parameters),
                1 => ExecuteDesktopAction(new ForgeCapacityCheckAction(), context, parameters),
                2 => ExecuteDesktopAction(new MixFindAllowedMaterialAction(), context, parameters),
                3 => ConfigureFormation(context, parameters),
                4 => ExecuteDesktopAction(new FormationFilterClickAction(), context, parameters),
                5 => ExecuteDesktopAction(new FormationFindSwordAction(message => LogisticsGuiLog(context, message)), context, parameters),
                6 => ExecuteDesktopAction(new FormationEquipStateMachine(), context, parameters),
                _ => 0
            };
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[任务配置] {error.Message}");
            return 0;
        }
    }

    private static JsonDocument ReadTaskNode(nint context, string name)
    {
        var buffer = MaaStringBufferCreate();
        try
        {
            if (buffer == 0 || MaaContextGetNodeData(context, name, buffer) == 0)
                throw new InvalidOperationException($"无法读取 {name}");
            return JsonDocument.Parse(Marshal.PtrToStringUTF8(MaaStringBufferGet(buffer)) ?? "{}");
        }
        finally { if (buffer != 0) MaaStringBufferDestroy(buffer); }
    }

    [LibraryImport(AgentLibrary, EntryPoint = "MaaContextClearHitCount", StringMarshalling = StringMarshalling.Utf8)]
    private static partial byte ClearFormationHits(nint context, string node);

    // 进度保存在本次作战的上下文内，重开任务时重新从第一份预设开始。
    internal static JsonObject InitialFormationPatch(JsonElement state, string stage,
        out FormationContext? formation, out string message)
    {
        formation = null;
        message = "";
        var plans = state.GetProperty("plans");
        var index = state.GetProperty("index").GetInt32();
        if (index < 0 || index >= plans.GetArrayLength())
            throw new InvalidOperationException("首次编队预设进度无效");
        var current = plans[index];
        var title = current.GetProperty("title").GetString();
        var patch = new JsonObject();
        void Enable(string name, bool enabled) => patch[name] = new JsonObject { ["enabled"] = enabled };
        void Progress(int next)
        {
            var updated = JsonNode.Parse(state.GetRawText())!.AsObject();
            updated["index"] = next;
            patch["SP_InitialFormation"] = new JsonObject { ["attach"] = updated };
        }
        switch (stage)
        {
            case "begin":
                formation = ParseFormation(current.GetProperty("preset"));
                formation.IsInitial = true;
                patch = JsonNode.Parse(current.GetProperty("patch").GetRawText())!.AsObject();
                Enable("FC_InitialPresetDone", true);
                Enable("FC_ResumeSortie", true);
                Enable("FC_InterruptedAfterEquip", false);
                Enable("FC_ResumeAfterRecall", true);
                Enable("FC_RecallBlocked", true);
                Enable("FC_FinishAtTeamSelect", false);
                Enable("FC_BackToHome", false);
                message = $"[首次编队] 正在执行「{title}」";
                break;
            case "complete":
                if (index + 1 == plans.GetArrayLength()) Enable("SP_InitialFormation", false);
                else Progress(index + 1);
                message = $"[首次编队] 已完成「{title}」";
                break;
            case "interrupted":
                Progress(0);
                Enable("FC_InterruptedAfterEquip", true);
                message = "[首次编队] 编队中断，返回选队页后重新执行";
                break;
            default:
                throw new InvalidOperationException("未知首次编队阶段");
        }
        return patch;
    }

    private static byte ConfigureFormation(nint context, nint parameters)
    {
        using var args = ReadCallbackOptions(parameters);
        if (args.RootElement.TryGetProperty("stage", out var stage))
        {
            using var node = ReadTaskNode(context, "SP_InitialFormation");
            var patch = InitialFormationPatch(node.RootElement.GetProperty("attach"),
                stage.GetString() ?? "", out var current, out var message);
            if (MaaContextOverridePipeline(context, MatrSerializeJsonNode(patch)) == 0) return 0;
            if (current != null)
            {
                for (var slot = 1; slot <= 6; slot++)
                    if (ClearFormationHits(context, $"FC_FindSword{slot}") == 0) return 0;
                FormationContext.Install(MaaContextGetTasker(context), current);
            }
            LogisticsGuiLog(context, message);
            return 1;
        }
        var formation = ParseFormation(args.RootElement);
        FormationContext.Install(MaaContextGetTasker(context), formation);
        return 1;
    }

    internal static FormationContext ParseFormation(JsonElement preset)
    {
        var team = preset.GetProperty("team").GetInt32();
        if (team is < 1 or > 5) throw new ArgumentException("部队编号无效");
        var result = new FormationContext { Team = team };
        var mode = preset.GetProperty("mode").GetString();
        if (mode is "use" or "save") return result;
        if (mode != "edit") throw new ArgumentException("编队模式无效");
        var slots = preset.GetProperty("slots");
        if (slots.GetArrayLength() != 6) throw new ArgumentException("编队必须包含六个位置");
        var names = new HashSet<string>();
        for (var i = 0; i < 6; i++)
        {
            var slot = slots[i];
            var sword = slot.GetProperty("sword").GetString() ?? "";
            if (sword.Length == 0 && i > 0) continue;
            if (sword.Length == 0 || FormationContext.GetSwordType(sword) == null || !names.Add(sword))
                throw new ArgumentException($"第{i + 1}位刀剑缺失、无效或重复");
            result.Swords[i] = sword;
            result.MemberSlots.Add(i + 1);
            var equip = slot.GetProperty("equip").GetString() ?? "";
            var parts = FormationContext.SplitEquip(equip);
            if (parts.Count > 3 || string.Concat(parts) != equip) throw new ArgumentException("刀装无效");
            result.Equips[i] = equip;
            result.Horses[i] = slot.GetProperty("horse").GetString() ?? "无";
            result.Treasures[i] = slot.GetProperty("treasure").GetString() ?? "";
        }
        return result;
    }
}
