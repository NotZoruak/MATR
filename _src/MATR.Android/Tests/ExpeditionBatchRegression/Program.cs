using System.Runtime.InteropServices;
using System.Text.Json;

internal static unsafe partial class Program
{
    private const int MaaStatusSucceeded = 3000;
    private const int LogisticsStopPollMs = 0;
    [StructLayout(LayoutKind.Sequential, Size = 16)]
    private struct TargetBox { }
    private static bool RecognitionHit;
    private static string LastPipelinePatch = "";
    private static string LogisticsSettingsJson = """{"attach":{"prefix":"EC_"}}""";
    private static readonly List<(int, int)> Clicks = [];
    private static readonly List<string> Requests = [];

    private static void Main()
    {
        using var disabled = JsonDocument.Parse("""{"expedition_enabled":false,"naiban_enabled":true}""");
        var naibanOnly = CreateExpeditionPlanPatch(disabled.RootElement, false);
        Check(!naibanOnly["E_BatchScan"]["enabled"].GetValue<bool>(), "关闭远征应跳过批次扫描");
        Check(naibanOnly["E_TrackerOCR"]["action"]["custom_action_param"]["naiban_enabled"].GetValue<bool>(),
            "关闭远征后仍须读取内番计时");
        var syncPlan = CreateExpeditionPlanPatch(disabled.RootElement, true);
        AddActivityExpeditionReturnPatch(1, syncPlan);
        Check(syncPlan["MatrAndroidBattleCloseExpedition"]["next"][0].GetValue<string>() == "EC_NavigateToActivity",
            "关闭面板后应回到所选活动");
        Check(syncPlan["E_TimerStart"]["next"][0].GetValue<string>() == "MatrAndroidBattleCloseExpedition",
            "活动计时后应关闭面板");
        Check(syncPlan["E_TimerStart"]["action"]["custom_action_param"]["naiban_enabled"].GetValue<bool>(),
            "设置活动返回路径后应保留内番计时配置");
        Check(syncPlan["E_TimerStart"]["action"]["custom_action_param"]["wait"].GetValue<bool>() == false,
            "同步远征只设置检查时间，不能等待倒计时后才关闭面板");
        using var activitySettings = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(AppContext.BaseDirectory, "MatrAndroidActivitySettings.json")));
        LogisticsSettingsJson = activitySettings.RootElement
            .GetProperty("MatrAndroidActivitySettings").GetRawText();
        var sortieSyncPlan = CreateExpeditionPlanPatch(default, true);
        AddActivityExpeditionReturnPatch(1, sortieSyncPlan);
        Check(!sortieSyncPlan.ContainsKey("MatrAndroidBattleCloseExpedition"),
            "常驻作战开启同步后勤后不能套用活动返回路径");
        var standalonePlan = CreateExpeditionPlanPatch(default, false, true);
        Check(standalonePlan["E_SmartWait"]["action"]["custom_action_param"]["wait"].GetValue<bool>(),
            "独立后勤保留等待行为");
        Check(standalonePlan["E_SmartWait"]["action"]["custom_action_param"]["screen_off_after_wait"].GetValue<bool>(),
            "独立后勤默认在进入后勤倒计时等待后熄屏");
        Check(MatrSerializeJsonNode(standalonePlan).Contains("low_power", StringComparison.Ordinal),
            "独立后勤覆盖配置必须支持 NativeAOT 序列化");
        using var keepScreenOn = JsonDocument.Parse("""{"screen_off_after_wait":false}""");
        var keepScreenOnPlan = CreateExpeditionPlanPatch(keepScreenOn.RootElement, false, true);
        Check(!keepScreenOnPlan["E_SmartWait"]["action"]["custom_action_param"]["screen_off_after_wait"].GetValue<bool>(),
            "关闭进入后勤倒计时等待后熄屏选项后应保持屏幕状态");
        Check(RunRecognitionCallback("scan") == 0, "没有配置远征地图时应跳过派遣");
        // 重现日志中的配置：只派部队二去二之一。
        ExpeditionBatchCandidates = [2];
        ExpeditionBatchIndex = 0;
        ExpeditionBatchEras[1] = 2;
        ExpeditionBatchRegions[1] = 1;
        RecognitionHit = false;
        Check(VerifyExpeditionBatch(1, 1, false) == 0, "未选中部队二时必须拒绝派遣");
        Check(VerifyExpeditionBatch(1, 1, true) == 0, "地图未匹配时必须拒绝继续");
        Check(VerifyExpeditionBatch(1, 0, true) == 0, "没有回调画面时不能校验通过");
        RecognitionHit = true;
        Check(VerifyExpeditionBatch(1, 1, false) == 1, "部队二选中颜色匹配后允许继续");
        Check(VerifyExpeditionBatch(1, 1, true) == 1, "地图两个文字匹配后允许继续");
        Check(RunRecognitionCallback("map") == 1, "地图识别入口必须传递框架提供的画面");
        Check(RunRecognitionCallback("team") == 1, "队伍识别入口必须传递框架提供的画面");
        Check(Requests.Any(s => s.Contains("210,109,1,1")), "检查部队二的选中位置");
        Check(Requests.Any(s => s.Contains("1022,87,30,31")), "校验地域而非仅校验时代");
        RunAction("team");
        Check(Clicks.SequenceEqual(new[] { (276, 94) }), "只点击配置部队一次，避免连续点击打开弹窗");
        Check(HasPendingExpeditionBatch(), "选择部队后仍保留当前批次");
        using var patch = JsonDocument.Parse(LastPipelinePatch);
        Check(patch.RootElement.GetProperty("E_FlowerTeamSelect").GetProperty("next")[0].GetString() == "E_FlowerConfirmTeam2", "疲劳刷花必须绑定实际远征队伍的颜色验证分支");
        Check(patch.RootElement.GetProperty("E_FlowerTeamSelect").GetProperty("action").GetProperty("type").GetString() == "Click", "选队不能使用空成功的兼容动作");
        Check(patch.RootElement.GetProperty("E_LogDispatch").GetProperty("focus").GetProperty("Node.Action.Succeeded").GetString() == "[远征派遣] 部队2 → 2-1", "界面派遣日志必须包含配置队伍和地图");
        RunAction("complete");
        Check(!HasPendingExpeditionBatch(), "派遣完成后移出批次，不能再次派同一队");
        Check(VerifyExpeditionBatch(1, 1, false) == 0, "空批次不能通过队伍校验");
        // 模拟活动后勤：二队派出后，下一次选图必须使用三队的目的地。
        ExpeditionBatchCandidates = [2, 3];
        ExpeditionBatchIndex = 0;
        ExpeditionBatchEras[2] = 3;
        ExpeditionBatchRegions[2] = 2;
        RunAction("complete");
        Check(HasPendingExpeditionBatch(), "二队完成后还有三队待派遣");
        Clicks.Clear();
        RunAction("map");
        RunAction("team");
        Check(Clicks.SequenceEqual(new[] { (686, 200), (529, 429), (405, 91) }),
            "下一轮必须选择三队的 3-2，不能继续点击二队的 2-1");
        RunAction("complete");
        Check(!HasPendingExpeditionBatch(), "两队派遣后批次应结束");
        Console.WriteLine("远征回归检查全部通过。");
    }

    private static void Check(bool value, string message)
    {
        if (!value) throw new Exception(message);
    }
    private static byte RunRecognitionCallback(string mode)
    {
        var json = Marshal.StringToCoTaskMemUTF8($$"""{"mode":"{{mode}}"}""");
        try
        {
            delegate* unmanaged<nint, long, nint, nint, nint, nint, TargetBox*, nint, TargetBox*, nint, byte> recognition = &ExpeditionBatchRecognition;
            return recognition(1, 1, 0, 0, json, 1, null, 0, null, 0);
        }
        finally { Marshal.FreeCoTaskMem(json); }
    }
    private static void RunAction(string stage)
    {
        var json = Marshal.StringToCoTaskMemUTF8($$"""{"stage":"{{stage}}"}""");
        try
        {
            delegate* unmanaged<nint, long, nint, nint, nint, long, TargetBox*, nint, byte> action = &ExpeditionBatchAction;
            Check(action(1, 1, 0, 0, json, 0, null, 0) == 1, "远征动作执行成功");
        }
        finally { Marshal.FreeCoTaskMem(json); }
    }
    private const int LogisticsImageWidth = 1280;
    private const int LogisticsImageHeight = 720;
    private static bool LogisticsIsStopping(nint tasker) => false;
    private static nint MaaStringBufferCreate() => 1;
    private static void MaaStringBufferDestroy(nint buffer) { }
    private static nint MaaStringBufferGet(nint buffer) => 0;
    private static byte MaaContextGetNodeData(nint context, string name, nint buffer) => 0;
    private static byte MaaContextOverridePipeline(nint context, string patch) => 1;
    private static JsonDocument LogisticsReadOptions(nint parameters) => JsonDocument.Parse("{}");
    private static int LogisticsReadInterval(JsonElement options) => 600;
    private static byte LogisticsOverridePipeline(nint context, string patch)
    {
        LastPipelinePatch = patch;
        return 1;
    }
    private static nint LogisticsGetTasker(nint context) => 1;
    private static nint LogisticsGetController(nint tasker) => 1;
    private static int LogisticsImageGetWidth(nint image) => 1280;
    private static int LogisticsImageGetHeight(nint image) => 720;
    private static nint LogisticsCreateString() =>
        Marshal.StringToCoTaskMemUTF8(LogisticsSettingsJson);
    private static void LogisticsDestroyImage(nint image) => throw new Exception("不能释放框架传入的截图");
    private static void LogisticsDestroyString(nint text) => Marshal.FreeCoTaskMem(text);
    private static bool LogisticsCapture(nint tasker, nint controller, nint image) => throw new Exception("识别回调必须使用框架传入的画面，不能再次截图");
    private static nint LogisticsGetString(nint text) => text;
    private static byte LogisticsGetNodeData(nint context, string name, nint buffer) =>
        name == "MatrAndroidActivitySettings" ? (byte)1 : (byte)0;
    private static long LogisticsRunRecognition(nint context, string type, string parameters, nint image)
    {
        Check(image == 1, "识别必须使用框架传入的画面");
        Requests.Add(parameters);
        return 1;
    }
    private static byte LogisticsGetRecognitionDetail(nint tasker, long id, nint name, nint algorithm,
        byte* hit, TargetBox* box, nint detail, nint raw, nint draws)
    {
        *hit = RecognitionHit ? (byte)1 : (byte)0;
        return 1;
    }
    private static long LogisticsPostClick(nint controller, int x, int y)
    {
        Clicks.Add((x, y));
        return 1;
    }
    private static int MaaControllerWait(nint controller, long id) => MaaStatusSucceeded;
    private static byte LogisticsRegisterAction(string name,
        delegate* unmanaged<nint, long, nint, nint, nint, long, TargetBox*, nint, byte> callback, nint data) => 1;
    private static byte LogisticsRegisterRecognition(string name,
        delegate* unmanaged<nint, long, nint, nint, nint, nint, TargetBox*, nint, TargetBox*, nint, byte> callback, nint data) => 1;
}
