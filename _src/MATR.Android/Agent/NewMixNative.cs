using System.Runtime.InteropServices;

internal static unsafe partial class Program
{
    [LibraryImport(AgentLibrary)]
    private static partial byte MaaTaskerStopping(nint tasker);

    [LibraryImport(AgentLibrary)]
    private static partial long MaaControllerPostScreencap(nint controller);

    [LibraryImport(AgentLibrary)]
    private static partial byte MaaControllerCachedImage(nint controller, nint image);

    [LibraryImport(AgentLibrary)]
    private static partial nint MaaImageBufferCreate();

    [LibraryImport(AgentLibrary)]
    private static partial void MaaImageBufferDestroy(nint image);

    [LibraryImport(AgentLibrary)]
    private static partial int MaaImageBufferWidth(nint image);

    [LibraryImport(AgentLibrary)]
    private static partial int MaaImageBufferHeight(nint image);

    [LibraryImport(AgentLibrary)]
    private static partial int MaaImageBufferType(nint image);

    [LibraryImport(AgentLibrary)]
    private static partial nint MaaImageBufferGetRawData(nint image);

    [LibraryImport(AgentLibrary, StringMarshalling = StringMarshalling.Utf8)]
    private static partial long MaaContextRunRecognitionDirect(nint context, string type, string parameters, nint image);

    [LibraryImport(AgentLibrary)]
    private static partial byte MaaTaskerGetRecognitionDetail(nint tasker, long recognitionId, nint nodeName,
        nint algorithm, byte* hit, TargetBox* box, nint detail, nint raw, nint draws);
}
