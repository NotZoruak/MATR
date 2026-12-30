extern alias desktop;
using System.Runtime.InteropServices;
using System.Text.Json;
using MaaFramework.Binding;
using MaaFramework.Binding.Custom;
using MFAAvalonia.Extensions.MaaFW;
using MFAAvalonia.Extensions.MaaFW.Custom;
using MFAAvalonia.Helper;
using SkiaSharp;
using Real = desktop::SkiaSharp;

internal static class ActivityRegression
{
    private static void CheckDailyAndFormation()
    {
        var old = Environment.GetEnvironmentVariable("PI_MATR_PROGRESS_DIR");
        var folder = Directory.CreateTempSubdirectory("matr-daily-");
        try
        {
            Environment.SetEnvironmentVariable("PI_MATR_PROGRESS_DIR", folder.FullName);
            var now = new DateTime(2026, 12, 22, 20, 59, 0, DateTimeKind.Utc);
            Check(MFAAvalonia.Services.DailyTaskCompletionService.ShouldRun("A", "Forge", 2, now), "首次日课应执行");
            for (var count = 1; count <= 3; count++)
                Check(MFAAvalonia.Services.DailyTaskCompletionService.RecordProgress("A", "Forge", 2, now)
                      == Math.Min(count, 2), "日课次数未正确封顶");
            Check(!MFAAvalonia.Services.DailyTaskCompletionService.ShouldRun("A", "Forge", 2, now), "已完成日课不应重复执行");
            Check(MFAAvalonia.Services.DailyTaskCompletionService.ShouldRun("B", "Forge", 2, now), "不同运行配置应隔离");
            Check(MFAAvalonia.Services.DailyTaskCompletionService.ShouldRun("A", "Forge", 2, now.AddMinutes(1)), "北京时间五点应刷新");
        }
        finally
        {
            Environment.SetEnvironmentVariable("PI_MATR_PROGRESS_DIR", old);
            File.Delete(Path.Combine(folder.FullName, "daily-task-completion.log"));
            folder.Delete();
        }
        var names = FormationContext.LoadSwordTypeMap().Keys.Take(2).ToArray();
        var first = $$"""{"sword":"{{names[0]}}","equip":"轻步重骑盾","horse":"王庭","treasure":"月下"}""";
        var last = $$"""{"sword":"{{names[1]}}","equip":"","horse":"无","treasure":""}""";
        const string empty = """{"sword":""}""";
        using var preset = JsonDocument.Parse($$"""{"team":5,"mode":"edit","slots":[{{first}},{{empty}},{{empty}},{{empty}},{{empty}},{{last}}]}""");
        var result = Program.ParseFormation(preset.RootElement);
        var plan = """{"title":"编队","preset":""" + preset.RootElement.GetRawText() + ""","patch":{"FC_ClickTeam":{"enabled":true}}}""";
        using var start = JsonDocument.Parse($$"""{"index":0,"plans":[{{plan}},{{plan}}]}""");
        var begin = Program.InitialFormationPatch(start.RootElement, "begin", out var active, out _);
        Check(active is { IsInitial: true, Team: 5 } && begin["FC_InitialPresetDone"]!["enabled"]!.GetValue<bool>()
              && !begin["FC_BackToHome"]!["enabled"]!.GetValue<bool>(), "首次编队必须回到选队页");
        var advance = Program.InitialFormationPatch(start.RootElement, "complete", out _, out _);
        using var next = JsonDocument.Parse(Program.MatrSerializeJsonNode(advance["SP_InitialFormation"]!["attach"]!));
        Check(next.RootElement.GetProperty("index").GetInt32() == 1, "应继续第二份预设");
        var reset = Program.InitialFormationPatch(next.RootElement, "interrupted", out _, out _);
        Check(reset["SP_InitialFormation"]!["attach"]!["index"]!.GetValue<int>() == 0
              && reset["FC_InterruptedAfterEquip"]!["enabled"]!.GetValue<bool>(), "中断须重置整组且不保存半成品");
        var end = Program.InitialFormationPatch(next.RootElement, "complete", out _, out _);
        Check(!end["SP_InitialFormation"]!["enabled"]!.GetValue<bool>(), "末份预设完成后须关闭入口");
        Check(result.Team == 5 && result.MemberSlots.SequenceEqual([1, 6]), "编队位置错误");
        Check(result.Horses[0] == "王庭" && result.Treasures[0] == "月下"
              && FormationContext.SplitEquip(result.Equips[0]).Count == 3, "预设装备错误");
        using var invalid = JsonDocument.Parse(preset.RootElement.GetRawText().Replace(last, first));
        try { Program.ParseFormation(invalid.RootElement); throw new Exception("重复刀剑未拒绝"); }
        catch (ArgumentException) { }
    }

    private static void CheckResourcePoint()
    {
        long clock = 0;
        Queue<(string, bool?)> frames = new([
            ("", null), ("获得", null), ("获得末炭×2", null), ("", true),
            ("获得末炭×20\n获得冷材x×65", null), ("", false), ("", null),
            ("", false), ("", false)
        ]);
        var result = Program.CollectResourcePoint("获得", 500, 3000,
            _ => frames.Dequeue(), () => clock += 200, () => clock);
        if (!result.Closed || frames.Count != 0 || !result.Rewards.SequenceEqual(["木炭x20", "冷却材x65"]))
            throw new Exception("资源点逐字显示或连续消失判定异常");

        clock = 0;
        result = Program.CollectResourcePoint("获得", 400, 1000,
            _ => ("", true), () => clock += 200, () => clock);
        if (!result.Closed || clock != 400 || result.Rewards.Count != 0)
            throw new Exception("未发现奖励时未按时交还流程");

        clock = 0;
        result = Program.CollectResourcePoint("获得", 400, 1000,
            check => check ? ("", true) : ("获得委托符×", null), () => clock += 200, () => clock);
        if (result.Closed || clock != 1000 || !result.Rewards.SequenceEqual(["委托符x1"]))
            throw new Exception("资源点超时或委托符解析异常");
    }

    private static void Main()
    {
        CheckResourcePoint();
        CheckDailyAndFormation();
        const string message = "[百鬼迎击] 完成一圈";
        Check(Program.FormatRoundProgress(message, 1, 99) == message + "（1/99）", "首圈进度不正确。");
        Check(Program.FormatRoundProgress(message, 99, 99) == message + "（99/99）", "末圈进度不正确。");
        Check(Program.FormatRoundProgress(message, 1, 0) == message, "未知总数时保留原日志。");
        CheckNativeDecode();
        using (var edo = new FakeContext("{}") { Pt = "1" })
        {
            var retreat = new EdoLastActionRetreatRecognition();
            Check(retreat.Analyze(edo, new AnalyzeArgs("{}"), new AnalyzeResults()), "起点只余一次行动时应撤退。");
            Check(!retreat.Analyze(edo, new AnalyzeArgs("""{"strategy":"aggressive"}"""), new AnalyzeResults()),
                "激进策略不触发末步撤退。");
            edo.Pt = "2";
            Check(!retreat.Analyze(edo, new AnalyzeArgs("{}"), new AnalyzeResults()), "两次行动时不提前撤退。");
        }
        Check(TeamSwitchState.ShouldSwitch("222222222", 9, 1), "联队战第二轮应换队。");
        TeamSwitchState.SetCurrentTeam(2);
        Check(!TeamSwitchState.ShouldSwitch("222222222", 8, 1), "当前部队符合计划时不重复换队。");
        Check(Program.ReadCallbackBestText("{\"best\":{\"text\":\"10\"},\"filtered\":[{\"text\":\"10\"},{\"text\":\"20\"}]}") == "10", "不能把多个OCR结果拼接为虚假PT。");
        Check(Program.ReadCallbackBestText("{\"best\":null}") == "", "空OCR结果不能抛异常。");
        CheckGoal("{\"goal_enabled\":true,\"total_goal\":10000}", "10,000", null, true);
        CheckGoal("{\"goal_enabled\":true,\"total_goal\":10000}", "9,999", null, false);
        CheckGoal("{\"goal_enabled\":false,\"total_goal\":10000}", "10000", null, false);
        CheckGoal("{\"goal_enabled\":true,\"total_goal\":10000}", "10 000 20", null, false);
        var today = ActivityGoalPtPlanner.GetPlanDay(DateTime.Now);
        var manual = $$"""{"prefix":"HK_","goal_enabled":true,"total_goal":100000,"date_plan":true,"start_date":"{{today:yyyy-MM-dd}}","end_date":"{{today.AddDays(9):yyyy-MM-dd}}"}""";
        CheckGoal(manual, "10000", null, true);
        CheckGoal(manual, "9999", null, false);
        CheckGoal(manual.Replace($"{today:yyyy-MM-dd}", $"{today.AddDays(1):yyyy-MM-dd}"), "100000", null, false);
        var end = today.AddDays(1).ToDateTime(new TimeOnly(5, 0));
        var auto = "{\"goal_enabled\":true,\"total_goal\":10000,\"date_plan\":true,\"time_mode\":\"Auto\",\"duration_days\":14}";
        CheckGoal(auto, "10000", $"{end:yyyy-MM-dd HH:mm:ss}", true);
        CheckGoal(auto, "10000", "结束时间未知", false);
        CheckGoal(auto, "10000", $"{end:yyyy-MM-dd HH:mm:ss}\n{end.AddDays(1):yyyy-MM-dd HH:mm:ss}", false);
        var manualRb = manual.Replace("HK_", "RB_").Replace("\"date_plan\":true", "\"date_plan\":true,\"time_mode\":\"Manual\"");
        CheckGoal(manualRb, "10000", null, true);
        Check(ActivityGoalPtPlanner.GetPlanDay(new(2026, 12, 13, 4, 59, 59)) == new DateOnly(2026, 12, 12), "05:00前归上一计划日。");
        Check(ActivityGoalPtPlanner.GetPlanDay(new(2026, 12, 13, 5, 0, 0)) == new DateOnly(2026, 12, 13), "05:00切换计划日。");
        CompareSampling();
        CheckTactical();
        Console.WriteLine("活动回归通过：江户末步撤退、联队换队、目标PT、开关、手动与自动日期、05:00边界、无效时间、桌面采样一致性和真实剪影识别分流。");
    }

    private static void CheckNativeDecode()
    {
        var library = NativeLibrary.Load(Path.Combine(AppContext.BaseDirectory, "runtimes", "win-x64", "native", "MaaFramework.dll"));
        NativeLibrary.SetDllImportResolver(typeof(Program).Assembly, (name, assembly, path) =>
            name == "libMaaAgentServer.so" ? library : 0);
        using var source = new Real.SKBitmap(300, 300);
        source.Erase(new Real.SKColor(10, 20, 30));
        using var data = source.Encode(Real.SKEncodedImageFormat.Png, 100);
        using var decoded = Program.DecodeActivityImage(data.ToArray());
        Check(decoded != null && decoded.Width == 300 && decoded.Height == 300 &&
            decoded.GetPixel(100, 100) == new SKColor(10, 20, 30), "MaaFW原生解码必须保持RGB通道。");
    }

    private static void CheckGoal(string settings, string pt, string? endTime, bool expected)
    {
        using var context = new FakeContext(settings) { Pt = pt, EndTime = endTime };
        var args = new AnalyzeArgs("{\"roi\":[885,206,185,33]}");
        var results = new AnalyzeResults();
        var actual = new GoalPtCheckRecognition().Analyze(context, args, results);
        Check(actual == expected, $"目标PT判断：{settings}，PT={pt}，预期{expected}，实际{actual}");
    }

    private static void CompareSampling()
    {
        using var source = new SKBitmap(337, 337);
        using var real = new Real.SKBitmap(337, 337);
        for (var y = 0; y < 337; y++)
            for (var x = 0; x < 337; x++)
            {
                var c = new SKColor((byte)(x * 7), (byte)(y * 13), (byte)(x + y));
                source.SetPixel(x, y, c);
                real.SetPixel(x, y, new(c.Red, c.Green, c.Blue));
            }
        var cellSize = 337 / 3f;
        for (var row = 0; row < 3; row++)
            for (var col = 0; col < 3; col++)
            {
                using var portable = new SKBitmap(100, 100);
                using var baseline = new Real.SKBitmap(100, 100);
                var src = new SKRect(col * cellSize, row * cellSize, (col + 1) * cellSize, (row + 1) * cellSize);
                using (var canvas = new SKCanvas(portable)) canvas.DrawBitmap(source, src, new(0, 0, 100, 100));
                using (var canvas = new Real.SKCanvas(baseline)) canvas.DrawBitmap(real, new Real.SKRect(src.Left, src.Top, src.Right, src.Bottom), new Real.SKRect(0, 0, 100, 100));
                for (var y = 0; y < 100; y++)
                    for (var x = 0; x < 100; x++)
                    {
                        var a = portable.GetPixel(x, y);
                        var b = baseline.GetPixel(x, y);
                        Check(a.Red == b.Red && a.Green == b.Green && a.Blue == b.Blue, $"采样不一致：格{row},{col} 像素{x},{y}");
                    }
            }
    }

    private static void CheckTactical()
    {
        var original = Environment.CurrentDirectory;
        var directory = Path.Combine(original, "temp", "android-activity-regression");
        var templates = Path.Combine(directory, "resource", "base", "image", "silhouette");
        Directory.CreateDirectory(templates);
        PortableImageCodec.Decode = bytes =>
        {
            using var image = Real.SKBitmap.Decode(bytes);
            if (image == null) return null;
            var result = new SKBitmap(image.Width, image.Height);
            for (var y = 0; y < image.Height; y++)
                for (var x = 0; x < image.Width; x++)
                {
                    var p = image.GetPixel(x, y);
                    result.SetPixel(x, y, new(p.Red, p.Green, p.Blue, p.Alpha));
                }
            return result;
        };
        using var target = new Real.SKBitmap(300, 300);
        using var other = new Real.SKBitmap(300, 300);
        for (var y = 0; y < 300; y++)
            for (var x = 0; x < 300; x++)
            {
                target.SetPixel(x, y, x < 190 ? Real.SKColors.Black : Real.SKColors.White);
                other.SetPixel(x, y, x > 110 ? Real.SKColors.Black : Real.SKColors.White);
            }
        File.WriteAllBytes(Path.Combine(templates, "00001_测试甲_head.png"), target.Encode(Real.SKEncodedImageFormat.Png, 100).ToArray());
        File.WriteAllBytes(Path.Combine(templates, "00002_测试乙_head.png"), other.Encode(Real.SKEncodedImageFormat.Png, 100).ToArray());
        Environment.CurrentDirectory = directory;
        try
        {
            var recognition = new TacticalTargetSwordRecognition();
            using var context = new FakeContext("{\"target_filter\":true,\"target_swords\":\"[\\\"测试甲\\\"]\"}");
            context.DrawTarget();
            var results = new AnalyzeResults();
            Check(recognition.Analyze(context, new AnalyzeArgs("{\"mode\":\"target\"}"), results), "目标刀剑应继续出阵。");
            Check(!recognition.Analyze(context, new AnalyzeArgs("{\"mode\":\"non_target\"}"), results), "目标刀剑不能刷新。");
            context.Settings = "{\"target_filter\":true,\"target_swords\":\"[\\\"测试乙\\\"]\"}";
            Check(recognition.Analyze(context, new AnalyzeArgs("{\"mode\":\"non_target\"}"), results), "可靠非目标必须进入刷新分支。");
            context.Settings = "{\"target_filter\":false}";
            Check(!recognition.Analyze(context, new AnalyzeArgs("{\"mode\":\"non_target\"}"), results), "关闭筛选时不刷新。");
            Check(context.Messages.Any(message => message.Contains("测试甲")), "可靠剪影应显示中文识别日志。");
        }
        finally { Environment.CurrentDirectory = original; }
    }

    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }

    private sealed unsafe class FakeContext(string settings) : IMaaContext, IPortableActivityContext, IDisposable
    {
        public string Settings = settings;
        public string Pt = "";
        public string? EndTime;
        public List<string> Messages = [];
        private readonly byte[] _pixels = Enumerable.Repeat((byte)255, 1280 * 720 * 3).ToArray();
        private GCHandle _pin;
        public PortableActivityTask ActivityTask
        {
            get { using var json = JsonDocument.Parse(Settings); return Program.CreateAndroidActivityTask(json.RootElement); }
        }
        public void AddLog(string message) => Messages.Add(message);
        public MaaImageBuffer GetImage()
        {
            if (!_pin.IsAllocated) _pin = GCHandle.Alloc(_pixels, GCHandleType.Pinned);
            return new(0, new(1280, 720, 3, _pin.AddrOfPinnedObject()), () => { });
        }
        public string GetText(int x, int y, int width, int height, MaaImageBuffer image) => Pt;
        public MaaRecognitionDetail? RunRecognition(MaaNode node, MaaImageBuffer image)
            => node.Recognition == "TemplateMatch"
                ? node.Template == "templates/EdoCastle/action_select/江户潜入_旗帜.png" && node.Roi.SequenceEqual([766, 511, 18, 13])
                    ? new MaaRecognitionDetail("{}") : null
                : new("{\"filtered\":[{\"text\":\"" + JsonEncodedText.Encode(EndTime ?? "") + "\"}]}");
        public void DrawTarget()
        {
            for (var y = 238; y < 238 + 337; y++)
                for (var x = 706; x < 706 + 337; x++)
                {
                    var value = (x - 706) * 300 / 337 < 190 ? (byte)0 : (byte)255;
                    for (var channel = 0; channel < 3; channel++) _pixels[(y * 1280 + x) * 3 + channel] = value;
                }
        }
        public void ThrowIfStopping() { }
        public void ClickWithProgress(int x, int y) => throw new Exception("识别器不能点击。");
        public void TouchDownWithProgress(int contact, int x, int y, int pressure) => throw new Exception("识别器不能触摸。");
        public void TouchMoveWithProgress(int contact, int x, int y, int pressure) => throw new Exception("识别器不能触摸。");
        public void TouchUpWithProgress(int contact) => throw new Exception("识别器不能触摸。");
        public void Dispose() { if (_pin.IsAllocated) _pin.Free(); }
    }
}
