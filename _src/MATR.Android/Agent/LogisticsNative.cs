using System.Runtime.InteropServices;

internal static unsafe partial class Program
{
    [LibraryImport(AgentLibrary, EntryPoint = "MaaAgentServerRegisterCustomAction", StringMarshalling = StringMarshalling.Utf8)]
    private static partial byte LogisticsRegisterAction(string name,
        delegate* unmanaged<nint, long, nint, nint, nint, long, TargetBox*, nint, byte> callback, nint data);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaAgentServerRegisterCustomRecognition", StringMarshalling = StringMarshalling.Utf8)]
    private static partial byte LogisticsRegisterRecognition(string name,
        delegate* unmanaged<nint, long, nint, nint, nint, nint, TargetBox*, nint, TargetBox*, nint, byte> callback, nint data);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaContextGetTasker")]
    private static partial nint LogisticsGetTasker(nint context);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaTaskerGetController")]
    private static partial nint LogisticsGetController(nint tasker);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaTaskerStopping")]
    private static partial byte LogisticsStopping(nint tasker);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaControllerPostScreencap")]
    private static partial long LogisticsPostScreencap(nint controller);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaControllerStatus")]
    private static partial int LogisticsControllerStatus(nint controller, long actionId);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaControllerCachedImage")]
    private static partial byte LogisticsCachedImage(nint controller, nint image);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaControllerPostClick")]
    private static partial long LogisticsPostClick(nint controller, int x, int y);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaImageBufferCreate")]
    private static partial nint LogisticsCreateImage();

    [LibraryImport(AgentLibrary, EntryPoint = "MaaImageBufferDestroy")]
    private static partial void LogisticsDestroyImage(nint image);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaImageBufferWidth")]
    private static partial int LogisticsImageGetWidth(nint image);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaImageBufferHeight")]
    private static partial int LogisticsImageGetHeight(nint image);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaImageBufferType")]
    private static partial int LogisticsImageGetType(nint image);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaImageBufferGetRawData")]
    private static partial nint LogisticsImageGetRawData(nint image);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaStringBufferCreate")]
    private static partial nint LogisticsCreateString();

    [LibraryImport(AgentLibrary, EntryPoint = "MaaStringBufferDestroy")]
    private static partial void LogisticsDestroyString(nint buffer);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaStringBufferGet")]
    private static partial nint LogisticsGetString(nint buffer);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaStringBufferSet", StringMarshalling = StringMarshalling.Utf8)]
    private static partial byte LogisticsSetString(nint buffer, string value);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaContextRunRecognitionDirect", StringMarshalling = StringMarshalling.Utf8)]
    private static partial long LogisticsRunRecognition(nint context, string type, string parameters, nint image);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaTaskerGetRecognitionDetail")]
    private static partial byte LogisticsGetRecognitionDetail(nint tasker, long recognitionId, nint nodeName,
        nint algorithm, byte* hit, TargetBox* box, nint detail, nint raw, nint draws);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaContextGetNodeData", StringMarshalling = StringMarshalling.Utf8)]
    private static partial byte LogisticsGetNodeData(nint context, string name, nint buffer);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaContextOverridePipeline", StringMarshalling = StringMarshalling.Utf8)]
    private static partial byte LogisticsOverridePipeline(nint context, string pipelineOverride);
    [LibraryImport(AgentLibrary, EntryPoint = "MaaContextRunTask", StringMarshalling = StringMarshalling.Utf8)]
    private static partial long LogisticsRunTask(nint context, string entry, string pipelineOverride);
}
