using System.Runtime.InteropServices;
using MaaFramework.Binding.Custom;
using MFAAvalonia.Extensions.MaaFW.Custom;

internal static unsafe partial class Program
{
    private static readonly object EquipCraftRecognitionGate = new();
    private static EquipCraftRecognition? _equipCraftRecognition;
    private static long _equipCraftTaskId = -1;
    private static nint _equipCraftContext;

    internal static bool RegisterEquipCraftRecognition() =>
        LogisticsRegisterRecognition("EquipCraftRecognition", &RecognizeEquipCraft, 0) != 0;

    [UnmanagedCallersOnly]
    private static byte RecognizeEquipCraft(nint context, long taskId, nint node, nint name,
        nint parameters, nint image, TargetBox* roi, nint data, TargetBox* outBox, nint outDetail)
    {
        try
        {
            if (image == 0)
                return 0;

            EquipCraftRecognition recognition;
            lock (EquipCraftRecognitionGate)
            {
                if (_equipCraftRecognition == null || _equipCraftTaskId != taskId || _equipCraftContext != context)
                {
                    _equipCraftRecognition = new EquipCraftRecognition();
                    _equipCraftTaskId = taskId;
                    _equipCraftContext = context;
                }

                recognition = _equipCraftRecognition;
            }

            var args = new AnalyzeArgs(Marshal.PtrToStringUTF8(parameters) ?? "{}");
            var results = new AnalyzeResults();
            if (!recognition.Analyze(new AndroidMixContext(context, image), args, results))
                return 0;

            if (roi != null && outBox != null)
                *outBox = *roi;
            return 1;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[安卓刀装制作] 识别失败：{error.Message}");
            return 0;
        }
    }
}
