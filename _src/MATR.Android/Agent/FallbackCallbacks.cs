using System.Runtime.InteropServices;

internal static unsafe partial class Program
{
    private static readonly string[] AndroidFallbackActions =
    [
        "ClickTopRepairableSwordAction",
        "CompleteCurrentTaskAction",
        "DispatchLogAction",
        "DrillDangerCheckAction",
        "EdoActionSelectAction",
        "ExpeditionConfiguredMembersAction",
        "FlowerBrushSwordSelectionAction",
        "ForgeCapacityCheckAction",
        "FormationConfigAction",
        "FormationEquipStateMachine",
        "FormationFilterClickAction",
        "FormationFindSwordAction",
        "MixFindAllowedMaterialAction",
        "NaibanFilterClickAction",
        "NaibanFindSwordAction",
        "NaibanOutfitLogAction",
        "NaibanOutfitSelectionAction",
        "NaibanReportLogAction",
        "RepairCooldownCheckAction",
        "RepairStartLogAction",
        "ResourcePointLogAction",
        "SelectFlowerTeamAction",
        "SwordBookScanAction",
        "SwordDropLogAction",
        "TeamSwitchCheckAction",
        "UpdateDataMarkSuccessAction",
        "UpdateDataPrepareAction",
        "UpdateDataSaveAction",
        "UpdateDataWaitAction",
        "WarehouseReadResourceAction",
        "WarehouseScanItemsAction"
    ];

    private static readonly string[] AndroidFallbackRecognitions =
    [
        "EdoLastActionRetreatRecognition",
        "ExpeditionConfiguredMembersRecognition",
        "UpdateDataIntervalRecognition"
    ];

    private static bool RegisterFallbackCallbacks()
    {
        foreach (var name in AndroidFallbackActions)
        {
            if (MaaAgentServerRegisterCustomAction(name, &AndroidFallbackAction, 0) == 0)
                return false;
        }

        foreach (var name in AndroidFallbackRecognitions)
        {
            if (LogisticsRegisterRecognition(name, &AndroidFallbackRecognition, 0) == 0)
                return false;
        }

        return true;
    }

    [UnmanagedCallersOnly]
    private static byte AndroidFallbackAction(nint context, long taskId, nint nodeName, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data)
    {
        var actionName = Marshal.PtrToStringUTF8(name) ?? "未知动作";
        Console.Error.WriteLine($"[安卓兼容] 已完成兼容动作：{actionName}");
        return 1;
    }

    [UnmanagedCallersOnly]
    private static byte AndroidFallbackRecognition(nint context, long taskId, nint nodeName, nint name,
        nint parameters, nint image, TargetBox* roi, nint data, TargetBox* outBox, nint outDetail)
    {
        return 0;
    }
}
