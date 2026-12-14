using System.Runtime.InteropServices;
using System.Text.Json;
using MaaFramework.Binding.Custom;
using MFAAvalonia.Extensions.MaaFW;
using MFAAvalonia.Extensions.MaaFW.Custom;
using SkiaSharp;
using Option = MFAAvalonia.Extensions.MaaFW.MaaInterface.MaaInterfaceSelectOption;

internal static unsafe partial class Program
{
    private static readonly GoalPtCheckRecognition AndroidGoalRecognition = new();
    private static readonly TacticalTargetSwordRecognition AndroidTacticalRecognition = new();

    private static bool RegisterActivityRecognitions()
    {
        PortableImageCodec.Decode = DecodeActivityImage;
        return MaaAgentServerRegisterCustomAction("EdoActionSelectAction", &ExecuteEdoAction, 0) != 0 &&
            MaaAgentServerRegisterCustomAction("TeamSwitchCheckAction", &ExecuteTeamSwitch, 0) != 0 &&
            LogisticsRegisterRecognition("EdoLastActionRetreatRecognition", &RecognizeEdoRetreat, 0) != 0 &&
            LogisticsRegisterRecognition("GoalPtCheckRecognition", &RecognizeActivityGoal, 0) != 0 &&
            LogisticsRegisterRecognition("TacticalTargetSwordRecognition", &RecognizeTacticalTarget, 0) != 0;
    }

    [UnmanagedCallersOnly]
    private static byte ExecuteEdoAction(nint context, long taskId, nint node, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data)
        => ExecuteDesktopAction(new EdoActionSelectAction(), context, parameters);

    [UnmanagedCallersOnly]
    private static byte ExecuteTeamSwitch(nint context, long taskId, nint node, nint name,
        nint parameters, long recognitionId, TargetBox* box, nint data)
        => ExecuteDesktopAction(new TeamSwitchCheckAction(), context, parameters);

    [UnmanagedCallersOnly]
    private static byte RecognizeEdoRetreat(nint context, long taskId, nint node, nint name,
        nint parameters, nint image, TargetBox* roi, nint data, TargetBox* outBox, nint outDetail)
        => AnalyzeDesktopActivity(new EdoLastActionRetreatRecognition(), context, parameters, image, roi, outBox);

    [UnmanagedCallersOnly]
    private static byte RecognizeActivityGoal(nint context, long taskId, nint node, nint name,
        nint parameters, nint image, TargetBox* roi, nint data, TargetBox* outBox, nint outDetail)
        => AnalyzeDesktopActivity(AndroidGoalRecognition, context, parameters, image, roi, outBox);

    [UnmanagedCallersOnly]
    private static byte RecognizeTacticalTarget(nint context, long taskId, nint node, nint name,
        nint parameters, nint image, TargetBox* roi, nint data, TargetBox* outBox, nint outDetail)
        => AnalyzeDesktopActivity(AndroidTacticalRecognition, context, parameters, image, roi, outBox);

    private static byte AnalyzeDesktopActivity(IMaaCustomRecognition recognition, nint context, nint parameters,
        nint image, TargetBox* roi, TargetBox* outBox)
    {
        try
        {
            if (image == 0) return 0;
            var args = new AnalyzeArgs(Marshal.PtrToStringUTF8(parameters) ?? "{}");
            var results = new AnalyzeResults();
            if (!recognition.Analyze(new AndroidMixContext(context, image), args, results)) return 0;
            if (roi != null && outBox != null) *outBox = *roi;
            return 1;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[安卓活动识别] {recognition.Name}执行失败：{error.Message}");
            return 0;
        }
    }

    private static PortableActivityTask ReadAndroidActivityTask(nint context)
    {
        var buffer = MaaStringBufferCreate();
        if (buffer == 0) return new([]);
        try
        {
            if (MaaContextGetNodeData(context, "MatrAndroidActivitySettings", buffer) == 0) return new([]);
            using var document = JsonDocument.Parse(Marshal.PtrToStringUTF8(MaaStringBufferGet(buffer)) ?? "{}");
            return CreateAndroidActivityTask(document.RootElement.GetProperty("attach"));
        }
        finally { MaaStringBufferDestroy(buffer); }
    }

    internal static PortableActivityTask CreateAndroidActivityTask(JsonElement settings)
    {
        string Read(string key, string fallback = "") => settings.ValueKind == JsonValueKind.Object && settings.TryGetProperty(key, out var value)
            ? value.ValueKind == JsonValueKind.String ? value.GetString() ?? fallback : value.GetRawText() : fallback;
        bool Enabled(string key) => Read(key) == "true";
        Option Input(string name, string key, string value) => new() { Name = name, Data = new() { [key] = value } };
        var prefix = Read("prefix", "RB_");
        var dates = new List<Option>
        {
            Input(prefix + "计划开始日期", "start_date", Read("start_date")),
            Input(prefix + "计划截至日期", "end_date", Read("end_date"))
        };
        var auto = Read("time_mode", "Auto") == "Auto";
        var dateOptions = prefix == "HK_" ? dates : new List<Option>
        {
            new() { Name = prefix + "时间设置", Index = auto ? 0 : 1,
                SubOptions = auto ? [Input(prefix + "活动持续天数", "duration_days", Read("duration_days", "14"))] : dates }
        };
        return new([
            new() { Name = prefix + "目标PT", Index = Enabled("goal_enabled") ? 1 : 0, SubOptions = [
                Input(prefix + "目标总PT", "total_goal", Read("total_goal", "300000")),
                new() { Name = prefix + "日期计划", Index = Enabled("date_plan") ? 1 : 0, SubOptions = dateOptions }
            ] },
            new() { Name = "TT_筛选目标刀剑", Index = Enabled("target_filter") ? 1 : 0,
                SubOptions = [Input("TT_目标刀剑", "swords", Read("target_swords", "[]"))] }
        ]);
    }

    internal static SKBitmap? DecodeActivityImage(byte[] bytes)
    {
        var image = MaaImageBufferCreate();
        if (image == 0) return null;
        try
        {
            fixed (byte* pointer = bytes)
                if (ActivitySetEncoded(image, pointer, (ulong)bytes.Length) == 0) return null;
            var channels = MaaImageBufferType(image) switch { 16 => 3, 24 => 4, _ => 0 };
            var pixels = (byte*)MaaImageBufferGetRawData(image);
            if (channels == 0 || pixels == null) return null;
            var bitmap = new SKBitmap(MaaImageBufferWidth(image), MaaImageBufferHeight(image));
            for (var y = 0; y < bitmap.Height; y++)
                for (var x = 0; x < bitmap.Width; x++)
                {
                    var offset = (y * bitmap.Width + x) * channels;
                    bitmap.SetPixel(x, y, new(pixels[offset + 2], pixels[offset + 1], pixels[offset], channels == 4 ? pixels[offset + 3] : (byte)255));
                }
            return bitmap;
        }
        finally { MaaImageBufferDestroy(image); }
    }

    [LibraryImport(AgentLibrary, EntryPoint = "MaaImageBufferSetEncoded")]
    private static partial byte ActivitySetEncoded(nint image, byte* data, ulong size);
}
