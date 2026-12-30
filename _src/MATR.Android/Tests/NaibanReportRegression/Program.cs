using System.Runtime.InteropServices;
using System.Globalization;
using System.Text.Json;
using MaaFramework.Binding;
using MaaFramework.Binding.Custom;
using MFAAvalonia.Extensions.MaaFW.Custom;

internal static class NaibanReportRegression
{
    private const string Sword = "三日月宗近";

    private static void Main()
    {
        var parameters = LoadActionParameters();
        CheckNormalReport(parameters);
        CheckMissingOcr(parameters);
        CheckInvalidInputs(parameters);
        CheckStopping(parameters);
        CheckDedupAndSessionIsolation(parameters);
        CheckNaibanOutfitActions();
        CheckDropExclusions();
        Console.WriteLine("内番报告回归通过：四种状态、OCR缺失、参数与截图校验、停止保护、点击失败、去重和会话隔离。");
        Console.WriteLine("内番服回归通过：无优先目标不筛选、跳过不可用行、记录与缺失状态。");
    }

    private static void CheckNormalReport(string parameters)
    {
        NaibanReportAction.ResetDedupForTests();
        using var context = new FakeContext();
        context.PrepareReadableReport(parameters);

        var rows = ReadRows(parameters);
        var first = rows[0];
        var second = rows[1];
        var later = rows[3];
        context.SetMarker(first.Stats[0].MarkerRoi, "+1");
        context.SetMarker(first.Stats[1].MarkerRoi, "最大");
        context.FillColor(first.Stats[1].ColorRoi, true);
        context.SetMarker(second.Stats[0].MarkerRoi, "+1");
        context.FillColor(second.Stats[0].ColorRoi, true);
        context.SetMarker(second.Stats[1].MarkerRoi, "");
        context.FillColor(second.Stats[1].ColorRoi, false);
        context.SetMarker(later.Stats[0].MarkerRoi, "");
        context.SetMarker(later.Stats[1].MarkerRoi, "");
        context.FillColor(later.Stats[0].ColorRoi, false);
        context.FillColor(later.Stats[1].ColorRoi, false);

        var emitted = new List<(string Visible, string File)>();
        var action = new NaibanReportAction(
            (visible, file) => emitted.Add((visible, file)),
            () => 1000,
            _ => (630, 340));
        Check(action.Run(context, new RunArgs(parameters), new RunResults()), "正常内番报告应处理成功");
        Check(emitted.Count == 1, "一份报告只能产生一条聚合结果");
        var visibleText = emitted[0].Visible;
        var fileText = emitted[0].File;
        Check(visibleText.StartsWith("[内番结果] ", StringComparison.Ordinal), "实时消息前缀错误");
        Check(fileText == "[后勤] 内番结果 " + visibleText["[内番结果] ".Length..], "文件记录必须与实时结果同源");
        Check(visibleText.Contains($"{Sword} 防御+1，机动MAX", StringComparison.Ordinal), "增长和已满状态错误");
        Check(visibleText.Contains($"{Sword} 防御+1（MAX）", StringComparison.Ordinal), "增长后满值状态错误");
        Check(visibleText.Contains($"{Sword} 无增长", StringComparison.Ordinal), "明确无增长状态错误");
        Check(context.Clicks.SequenceEqual([(630, 340)]), "有效报告必须且只能点击一次");
    }

    private static void CheckMissingOcr(string parameters)
    {
        NaibanReportAction.ResetDedupForTests();
        using var context = new FakeContext();
        context.PrepareReadableReport(parameters);
        var rows = ReadRows(parameters);
        var first = rows[0];
        context.RemoveMarker(first.Stats[0].MarkerRoi);
        context.SetMarker(first.Stats[1].MarkerRoi, "+1");
        context.FillColor(first.Stats[1].ColorRoi, false);
        context.RemoveName(first.NameRoi);

        var emitted = new List<(string Visible, string File)>();
        var action = new NaibanReportAction(
            (visible, file) => emitted.Add((visible, file)),
            () => 2000,
            _ => (631, 341));
        Check(action.Run(context, new RunArgs(parameters), new RunResults()), "部分OCR缺失但报告页已确认时仍应关闭");
        Check(emitted.Count == 1 && context.Clicks.Count == 1, "部分OCR缺失不能产生额外通知或点击");
        var text = emitted[0].Visible;
        Check(text.Contains("第1行未识别刀剑 刀剑名未识别，防御未识别，机动+1", StringComparison.Ordinal),
            "刀名和属性读取失败必须列为缺失项");
        Check(!text.Contains("第1行未识别刀剑 无增长", StringComparison.Ordinal),
            "OCR读取失败不能记成无增长");
        Check(text.Contains($"{Sword} 无增长", StringComparison.Ordinal), "其他可读行必须保留");
    }

    private static void CheckInvalidInputs(string parameters)
    {
        NaibanReportAction.ResetDedupForTests();
        using var malformed = new FakeContext();
        malformed.PrepareReadableReport(parameters);
        var emitted = 0;
        var action = new NaibanReportAction((_, _) => emitted++, () => 3000, _ => (630, 340));
        var badClick = parameters.Replace("\"click\": [569, 322, 138, 31]", "\"click\": [569, 322, 0, 31]");
        Check(badClick != parameters, "回归用例未能替换关闭区域");
        Check(!action.Run(malformed, new RunArgs(badClick), new RunResults()), "无效关闭区域必须拒绝");
        Check(malformed.Clicks.Count == 0 && emitted == 0, "无效参数不得产生输入或通知");

        using var noImage = new FakeContext { ImageUnavailable = true };
        Check(!action.Run(noImage, new RunArgs(parameters), new RunResults()), "无截图必须拒绝");
        Check(noImage.Clicks.Count == 0 && emitted == 0, "无截图不得产生输入或通知");

        using var wrongSize = new FakeContext { ImageWidth = 1279 };
        wrongSize.PrepareReadableReport(parameters);
        Check(!action.Run(wrongSize, new RunArgs(parameters), new RunResults()), "错误截图尺寸必须拒绝");
        Check(wrongSize.Clicks.Count == 0 && emitted == 0, "错误截图不得产生输入或通知");

        using var changed = new FakeContext { PageVisible = false };
        changed.PrepareReadableReport(parameters);
        Check(!action.Run(changed, new RunArgs(parameters), new RunResults()), "画面已变化必须拒绝");
        Check(changed.Clicks.Count == 0 && emitted == 0, "非报告画面不得产生输入或通知");
    }

    private static void CheckStopping(string parameters)
    {
        NaibanReportAction.ResetDedupForTests();
        using var stopped = new FakeContext { Stopped = true };
        stopped.PrepareReadableReport(parameters);
        var emitted = 0;
        var action = new NaibanReportAction((_, _) => emitted++, () => 4000, _ => (630, 340));
        Check(!action.Run(stopped, new RunArgs(parameters), new RunResults()), "停止状态必须返回失败或停止语义");
        Check(stopped.Clicks.Count == 0 && emitted == 0, "停止状态不得点击或通知");

        using var during = new FakeContext();
        during.PrepareReadableReport(parameters);
        during.OnOcr = () => during.Stopped = true;
        Check(!action.Run(during, new RunArgs(parameters), new RunResults()), "识别期间停止不得继续完成");
        Check(during.Clicks.Count == 0 && emitted == 0, "识别期间停止后不得通知或点击");

        using var clickFailure = new FakeContext();
        clickFailure.PrepareReadableReport(parameters);
        clickFailure.ClickFailure = new InvalidOperationException("模拟输入失败");
        Check(!action.Run(clickFailure, new RunArgs(parameters), new RunResults()), "输入失败不得报告成功");
        Check(clickFailure.Clicks.Count == 0, "失败输入不能计入成功点击");
    }

    private static void CheckDedupAndSessionIsolation(string parameters)
    {
        NaibanReportAction.ResetDedupForTests();
        using var first = new FakeContext { TaskerValue = 11 };
        first.PrepareReadableReport(parameters);
        var emitted = 0;
        var now = 5000L;
        var action = new NaibanReportAction((_, _) => emitted++, () => now, _ => (630, 340));
        Check(action.Run(first, new RunArgs(parameters), new RunResults()), "首次相同报告应处理");
        now += 10_000;
        Check(action.Run(first, new RunArgs(parameters), new RunResults()), "去重窗口内仍须关闭页面");
        Check(emitted == 1 && first.Clicks.Count == 2, "十秒内相同摘要只能通知一次，但两次都应点击");
        now += 1;
        Check(action.Run(first, new RunArgs(parameters), new RunResults()), "超过去重窗口应重新处理");
        Check(emitted == 2 && first.Clicks.Count == 3, "超过十秒后应重新通知并再点击一次");

        using var second = new FakeContext { TaskerValue = 12 };
        second.PrepareReadableReport(parameters);
        Check(action.Run(second, new RunArgs(parameters), new RunResults()), "新运行会话应处理");
        Check(emitted == 3 && second.Clicks.Count == 1, "新运行会话不能继承旧摘要去重状态");

        using var failure = new FakeContext { TaskerValue = 13 };
        failure.PrepareReadableReport(parameters);
        failure.ClickFailure = new InvalidOperationException("模拟输入失败");
        Check(!action.Run(failure, new RunArgs(parameters), new RunResults()), "输入失败应返回失败");
        Check(emitted == 4, "同一次回调只产生一条聚合结果");
    }

    private static void CheckDropExclusions()
    {
        using var context = new FakeContext();
        using var image = context.GetImage()!;
        var calls = new List<MaaNode>();
        context.DropRecognition = node =>
        {
            calls.Add(node);
            return node.Recognition == "TemplateMatch" ? new MaaRecognitionDetail("{}") : null;
        };
        Check(Program.IsNonDropDialogue(context, image), "极化归来不应计为掉落");
        var template = calls.Single();
        Check(template.Template == "templates/Common/drop/极化归来.png" && template.GreenMask &&
            template.Threshold == 0.9 && template.Roi.SequenceEqual([60, 368, 121, 100]),
            "极化归来模板参数应与桌面一致");

        foreach (var pixels in new[] { 1728, 1727, 0 })
        {
            context.DropRecognition = node =>
            {
                if (node.Recognition == "TemplateMatch") return null;
                Check(node.Recognition == "ColorMatch" && node.Roi.SequenceEqual([53, 257, 54, 32]) &&
                    node.Lower!.SequenceEqual([245, 241, 227]) && node.Upper!.SequenceEqual([251, 247, 233]),
                    "内番背景校验范围应与桌面一致");
                return pixels >= node.Count ? new MaaRecognitionDetail("{}") : null;
            };
            Check(Program.IsNonDropDialogue(context, image) == (pixels == 1728),
                "仅背景全部像素命中时才排除内番对话");
        }

        context.DropRecognition = _ => null;
        foreach (var marker in new[] { "特", "特 化" })
        {
            context.SetMarker([131, 354, 136, 126], marker);
            Check(Program.IsNonDropDialogue(context, image), "特化动画不应计为掉落");
        }
        context.SetMarker([131, 354, 136, 126], "初");
        Check(!Program.IsNonDropDialogue(context, image), "初次掉落应继续识别刀名");
    }

    private static void CheckNaibanOutfitActions()
    {
        NaibanOutfitSelectionContext.SetTargets(Array.Empty<MFAAvalonia.Services.NaibanOutfitTarget>());
        using var filterContext = new FakeContext();
        var filter = new NaibanFilterClickAction();
        Check(filter.Run(filterContext, new RunArgs("""{"slot":1}"""), new RunResults()),
            "无优先目标时筛选动作应保留全部刀剑");
        Check(filterContext.Clicks.Count == 0, "无优先目标时不能点击刀种筛选");

        using var findContext = new FakeContext
        {
            ListReadings = [("三日月宗近", 200, 0.95), ("山姥切国広", 300, 0.92)],
        };
        findContext.UnselectableRows.Add(200);
        var find = new NaibanFindSwordAction();
        Check(find.Run(findContext, new RunArgs("""{"slot":1}"""), new RunResults()),
            "无优先目标时应选择首位可用刀剑");
        Check(findContext.Clicks.SequenceEqual([(1214, 300)]),
            "必须跳过灰色不可选行并点击首个可选行");

        var state = new NaibanOutfitRecognitionState();
        state.Begin();
        Check(state.TryRecord("三日月宗近") && !state.TryRecord("三日月宗近"), "同一刀剑不能重复记录");
        Check(state.TryRecord("山姥切国広") && !state.TryRecord("石切丸"), "单轮最多记录两把刀剑");
        state.NoteFailedReading("饲", "未知名条");
        Check(!state.TryFinishMissingOutfit(), "已识别内番服时不能报告缺失");
        Check(state.FailedReadings.Count == 1, "未能解析的名条必须保留排查文本");
        state.Begin();
        Check(state.TryFinishMissingOutfit() && !state.TryFinishMissingOutfit(),
            "缺失报告只结算一次");
    }

    private static string LoadActionParameters()
    {
        var root = FindRepositoryRoot();
        using var document = JsonDocument.Parse(
            File.ReadAllBytes(Path.Combine(root, "assets", "resource", "base", "pipeline", "Interruption.json")));
        return document.RootElement
            .GetProperty("IsInternalReport")
            .GetProperty("action")
            .GetProperty("custom_action_param")
            .GetRawText();
    }

    private static List<RowModel> ReadRows(string parameters)
    {
        using var document = JsonDocument.Parse(parameters);
        var result = new List<RowModel>();
        foreach (var section in document.RootElement.GetProperty("sections").EnumerateArray())
        {
            foreach (var row in section.GetProperty("rows").EnumerateArray())
            {
                var stats = row.GetProperty("stats").EnumerateArray()
                    .Select(stat => new StatModel(
                        ReadRoi(stat.GetProperty("color_roi")),
                        ReadRoi(stat.GetProperty("marker_roi"))))
                    .ToList();
                result.Add(new RowModel(ReadRoi(row.GetProperty("name_roi")), stats));
            }
        }

        return result;
    }

    private static int[] ReadRoi(JsonElement value) =>
        value.EnumerateArray().Select(item => item.GetInt32()).ToArray();

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            if (Directory.Exists(Path.Combine(directory.FullName, ".git")))
                return directory.FullName;
        }

        throw new DirectoryNotFoundException("找不到仓库根目录");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private sealed record RowModel(int[] NameRoi, List<StatModel> Stats);
    private sealed record StatModel(int[] ColorRoi, int[] MarkerRoi);
}

internal sealed unsafe class FakeContext : IMaaContext, IDisposable
{
    private readonly nint _pixels;
    private readonly Dictionary<(int X, int Y, int Width, int Height), string?> _ocr = new();
    private bool _onOcrInvoked;

    public FakeContext()
    {
        _pixels = Marshal.AllocHGlobal(NaibanReportAction.FrameWidth * NaibanReportAction.FrameHeight * 4);
        new Span<byte>((void*)_pixels, NaibanReportAction.FrameWidth * NaibanReportAction.FrameHeight * 4).Clear();
    }

    public nint TaskerValue { get; init; } = 1;
    public bool Stopped { get; set; }
    public bool PageVisible { get; set; } = true;
    public bool ImageUnavailable { get; set; }
    public int ImageWidth { get; init; } = NaibanReportAction.FrameWidth;
    public int ImageHeight { get; init; } = NaibanReportAction.FrameHeight;
    public Exception? ClickFailure { get; set; }
    public Action? OnOcr { get; set; }
    public List<(int X, int Y)> Clicks { get; } = [];
    public List<(string Text, int Y, double Score)> ListReadings { get; init; } = [];
    public HashSet<int> UnselectableRows { get; } = [];

    public nint TaskerId => TaskerValue;

    public void PrepareReadableReport(string parameters)
    {
        using var document = JsonDocument.Parse(parameters);
        foreach (var section in document.RootElement.GetProperty("sections").EnumerateArray())
        {
            foreach (var row in section.GetProperty("rows").EnumerateArray())
            {
                SetMarker(ReadRoi(row.GetProperty("name_roi")), "三日月宗近");
                foreach (var stat in row.GetProperty("stats").EnumerateArray())
                {
                    SetMarker(ReadRoi(stat.GetProperty("marker_roi")), "");
                    FillColor(ReadRoi(stat.GetProperty("color_roi")), false);
                }
            }
        }
    }

    public void RemoveName(int[] roi) => _ocr.Remove(Key(roi));
    public void RemoveMarker(int[] roi) => _ocr.Remove(Key(roi));
    public void SetMarker(int[] roi, string text) => _ocr[Key(roi)] = text;

    public void FillColor(int[] roi, bool golden)
    {
        for (var y = roi[1]; y < roi[1] + roi[3]; y++)
        {
            for (var x = roi[0]; x < roi[0] + roi[2]; x++)
            {
                var offset = (y * NaibanReportAction.FrameWidth + x) * 4;
                var pixel = (byte*)_pixels + offset;
                pixel[0] = golden ? (byte)186 : (byte)43;
                pixel[1] = golden ? (byte)238 : (byte)43;
                pixel[2] = golden ? (byte)253 : (byte)43;
                pixel[3] = 255;
            }
        }
    }

    public MaaImageBuffer? GetImage()
    {
        ThrowIfStopping();
        if (ImageUnavailable)
            return null;
        return new MaaImageBuffer(
            1,
            new Avalonia.Media.Imaging.Bitmap(ImageWidth, ImageHeight, 4, _pixels),
            () => { });
    }

    public string GetText(int x, int y, int width, int height, MaaImageBuffer image) =>
        _ocr.TryGetValue((x, y, width, height), out var text) ? text ?? string.Empty : string.Empty;

    public Func<MaaNode, MaaRecognitionDetail?>? DropRecognition { get; set; }

    public MaaRecognitionDetail? RunRecognition(MaaNode node, MaaImageBuffer image)
    {
        ThrowIfStopping();
        if (DropRecognition != null) return DropRecognition(node);
        if (node.Recognition == "TemplateMatch")
            return PageVisible ? new MaaRecognitionDetail("{}") : null;
        if (node.Recognition == "ColorMatch")
            return node.Roi.Count == 4 && node.Roi[0] == 1202 && UnselectableRows.Contains(node.Roi[1])
                ? new MaaRecognitionDetail("{}")
                : null;
        if (node.Recognition == "OCR" && node.Roi.SequenceEqual([168, 126, 165, 566]) &&
            _ocr.Count == 0 && ListReadings.Count > 0)
        {
            var entries = string.Join(",", ListReadings.Select(item =>
                "{\"text\":\"" + item.Text.Replace("\\", "\\\\").Replace("\"", "\\\"") +
                "\",\"box\":[100," + item.Y + ",120,30],\"score\":" +
                item.Score.ToString(CultureInfo.InvariantCulture) + "}"));
            return new MaaRecognitionDetail("{\"all\":[" + entries + "]}");
        }
        if (!_ocr.TryGetValue((node.Roi[0], node.Roi[1], node.Roi[2], node.Roi[3]), out var text) ||
            text == null)
            return null;
        if (!_onOcrInvoked)
        {
            _onOcrInvoked = true;
            OnOcr?.Invoke();
        }

        var escaped = text.Replace("\\", "\\\\").Replace("\"", "\\\"");
        return new MaaRecognitionDetail("{\"best\":{\"text\":\"" + escaped + "\"}}");
    }

    public void ClickWithProgress(int x, int y)
    {
        ThrowIfStopping();
        if (ClickFailure != null)
            throw ClickFailure;
        Clicks.Add((x, y));
    }

    public void ThrowIfStopping()
    {
        if (Stopped)
            throw new MaaStopException();
    }

    public void TouchDownWithProgress(int contact, int x, int y, int pressure) => ThrowIfStopping();
    public void TouchMoveWithProgress(int contact, int x, int y, int pressure) => ThrowIfStopping();
    public void TouchUpWithProgress(int contact) => ThrowIfStopping();

    public void Dispose()
    {
        Marshal.FreeHGlobal(_pixels);
    }

    private static (int X, int Y, int Width, int Height) Key(int[] roi) => (roi[0], roi[1], roi[2], roi[3]);

    private static int[] ReadRoi(JsonElement value) =>
        value.EnumerateArray().Select(item => item.GetInt32()).ToArray();
}
