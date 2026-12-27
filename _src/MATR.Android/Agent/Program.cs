using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

internal static unsafe partial class Program
{
    private const string AgentLibrary = "libMaaAgentServer.so";
    private const int MaaStatusSucceeded = 3000;
    private static readonly Regex PackageNamePattern = new("^[A-Za-z][A-Za-z0-9_]*(\\.[A-Za-z][A-Za-z0-9_]*)+$", RegexOptions.CultureInvariant);

    private static int Main(string[] args)
    {
        if (args.Length == 0 || string.IsNullOrWhiteSpace(args[^1]))
        {
            Console.Error.WriteLine("缺少 MaaFwApp 提供的连接标识。");
            return 1;
        }

        try
        {
            if (MaaAgentServerRegisterCustomAction("MatrApplySettings", &ApplySettings, 0) == 0 ||
                MaaAgentServerRegisterCustomAction("MatrRestartGame", &RestartGame, 0) == 0 ||
                MaaAgentServerRegisterCustomAction("RestartGameAction", &RestartGame, 0) == 0 ||
                MaaAgentServerRegisterCustomAction("SwordDropLogAction", &NotifySwordDrop, 0) == 0 ||
                MaaAgentServerRegisterCustomAction("ResourcePointLogAction", &LogResourcePoint, 0) == 0 ||
                MaaAgentServerRegisterCustomAction("MatrReportRound", &ReportRound, 0) == 0 ||
                !RegisterDisassembleActions() ||
                !RegisterLogisticsCallbacks() ||
                !RegisterExpeditionBatchCallbacks() ||
                !RegisterNaibanReportAction() ||
                !RegisterNaibanOutfitActions() ||
                !RegisterFatigueCallbacks() ||
                !RegisterTaskActions() ||
                !RegisterDailyCallbacks() ||
                !RegisterDragCaptainCallbacks() ||
                !RegisterDungeonActions() ||
                !RegisterFlowerBrushActions() ||
                !RegisterNewMixPreviewActions() ||
                !RegisterNewMixExecutionActions() ||
                !RegisterRepairStartLogAction() ||
                !RegisterEquipCraftRecognition() ||
                !RegisterActivityRecognitions() ||
                !RegisterWarehouseCallbacks() ||
                MaaAgentServerStartUp(args[^1]) == 0)
            {
                Console.Error.WriteLine("C# 回调注册或 Agent 启动失败。");
                return 2;
            }

            MaaAgentServerJoin();
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 3;
        }
    }

    [UnmanagedCallersOnly]
    private static byte ApplySettings(nint context, long taskId, nint nodeName, nint name, nint parameters,
        long recognitionId, TargetBox* box, nint data)
    {
        try
        {
            var settingsBuffer = MaaStringBufferCreate();
            if (settingsBuffer == 0)
            {
                Console.Error.WriteLine("无法分配 MaaFW 字符串缓冲区。");
                return 0;
            }

            try
            {
                if (!TryGetClientPackage(context, settingsBuffer, out var packageName))
                {
                    return 0;
                }

                var tasker = MaaContextGetTasker(context);
                var controller = tasker == 0 ? 0 : MaaTaskerGetController(tasker);
                if (controller == 0)
                {
                    Console.Error.WriteLine("MaaFW 控制器不可用，无法启动游戏。");
                    return 0;
                }

                var pipelineOverride = $"{{\"MatrAndroidStartApp\":{{\"action\":{{\"type\":\"StartApp\",\"param\":{{\"package\":\"{packageName}\"}}}}}}}}";
                if (MaaContextOverridePipeline(context, pipelineOverride) == 0)
                {
                    Console.Error.WriteLine("无法把全局设置应用到 MaaFW StartApp 动作。");
                    return 0;
                }

                Console.Error.WriteLine($"已应用游戏客户端设置：{packageName}");
                return 1;
            }
            finally
            {
                MaaStringBufferDestroy(settingsBuffer);
            }
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 0;
        }
    }

    [UnmanagedCallersOnly]
    private static byte RestartGame(nint context, long taskId, nint nodeName, nint name, nint parameters,
        long recognitionId, TargetBox* box, nint data)
    {
        try
        {
            var settingsBuffer = MaaStringBufferCreate();
            if (settingsBuffer == 0)
            {
                Console.Error.WriteLine("无法分配 MaaFW 字符串缓冲区。");
                return 0;
            }

            try
            {
                if (!TryGetClientPackage(context, settingsBuffer, out var packageName))
                {
                    return 0;
                }

                var tasker = MaaContextGetTasker(context);
                var controller = tasker == 0 ? 0 : MaaTaskerGetController(tasker);
                if (controller == 0)
                {
                    Console.Error.WriteLine("MaaFW 控制器不可用，无法重启游戏。");
                    return 0;
                }

                var stop = MaaControllerPostStopApp(controller, packageName);
                if (stop == 0 || MaaControllerWait(controller, stop) != MaaStatusSucceeded)
                {
                    Console.Error.WriteLine($"MaaFW 控制器停止游戏失败：{packageName}");
                    return 0;
                }

                return StartClient(controller, packageName, tasker) ? (byte)1 : (byte)0;
            }
            finally
            {
                MaaStringBufferDestroy(settingsBuffer);
            }
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 0;
        }
    }

    private static bool TryGetClientPackage(nint context, nint settingsBuffer, out string packageName)
    {
        packageName = string.Empty;
        if (MaaContextGetNodeData(context, "MatrAndroidSettings", settingsBuffer) == 0)
        {
            Console.Error.WriteLine("任务中没有找到 MatrAndroidSettings 设置数据。");
            return false;
        }

        var settingsJson = Marshal.PtrToStringUTF8(MaaStringBufferGet(settingsBuffer));
        if (settingsJson is not null && TryReadClientPackage(settingsJson, out packageName))
        {
            return true;
        }

        Console.Error.WriteLine("全局设置中的游戏客户端包名无效。");
        return false;
    }

    private static bool StartClient(nint controller, string packageName, nint tasker = 0)
    {
        var start = MaaControllerPostStartApp(controller, packageName);
        if (start == 0 || MaaControllerWait(controller, start) != MaaStatusSucceeded)
        {
            Console.Error.WriteLine($"MaaFW 控制器启动游戏失败：{packageName}");
            return false;
        }

        Console.Error.WriteLine($"已请求 MaaFW 控制器启动游戏：{packageName}");
        if (tasker != 0 && !LogisticsWaitForFreshFrame(tasker, controller))
        {
            Console.Error.WriteLine($"游戏启动后未取得可识别画面：{packageName}");
            return false;
        }

        return true;
    }

    private static bool TryReadClientPackage(string settingsJson, out string packageName)
    {
        packageName = string.Empty;
        using var document = JsonDocument.Parse(settingsJson);
        if (!document.RootElement.TryGetProperty("attach", out var attach) ||
            !attach.TryGetProperty("client_package", out var package) ||
            package.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        var candidate = package.GetString();
        if (string.IsNullOrWhiteSpace(candidate) || !PackageNamePattern.IsMatch(candidate))
        {
            return false;
        }

        packageName = candidate;
        return true;
    }

    [LibraryImport(AgentLibrary, StringMarshalling = StringMarshalling.Utf8)]
    private static partial byte MaaAgentServerRegisterCustomAction(string name,
        delegate* unmanaged<nint, long, nint, nint, nint, long, TargetBox*, nint, byte> callback, nint data);

    [LibraryImport(AgentLibrary, StringMarshalling = StringMarshalling.Utf8)]
    private static partial byte MaaAgentServerStartUp(string identifier);

    [LibraryImport(AgentLibrary)]
    private static partial void MaaAgentServerJoin();

    [LibraryImport(AgentLibrary, StringMarshalling = StringMarshalling.Utf8)]
    private static partial byte MaaContextGetNodeData(nint context, string nodeName, nint buffer);

    [LibraryImport(AgentLibrary, StringMarshalling = StringMarshalling.Utf8)]
    private static partial byte MaaContextOverridePipeline(nint context, string pipelineOverride);

    [LibraryImport(AgentLibrary)]
    private static partial nint MaaStringBufferCreate();

    [LibraryImport(AgentLibrary)]
    private static partial void MaaStringBufferDestroy(nint buffer);

    [LibraryImport(AgentLibrary)]
    private static partial nint MaaStringBufferGet(nint buffer);

    [LibraryImport(AgentLibrary)]
    private static partial nint MaaContextGetTasker(nint context);

    [LibraryImport(AgentLibrary)]
    private static partial nint MaaTaskerGetController(nint tasker);

    [LibraryImport(AgentLibrary, StringMarshalling = StringMarshalling.Utf8)]
    private static partial long MaaControllerPostStartApp(nint controller, string packageName);

    [LibraryImport(AgentLibrary, StringMarshalling = StringMarshalling.Utf8)]
    private static partial long MaaControllerPostStopApp(nint controller, string packageName);

    [LibraryImport(AgentLibrary)]
    private static partial int MaaControllerWait(nint controller, long actionId);
}

[StructLayout(LayoutKind.Sequential)]
internal struct TargetBox
{
    public int X;
    public int Y;
    public int Width;
    public int Height;
}
