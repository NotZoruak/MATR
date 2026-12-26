using System.Runtime.InteropServices;
using System.Text.Json;

internal static unsafe partial class Program
{
    private const string ClearanceSelectNode = "D_SelectAllowedSwords";

    private static bool RegisterDisassembleActions()
        => MaaAgentServerRegisterCustomAction("ForgeDisassembleSelectAction", &SelectDisassembleSwords, 0) != 0;

    [UnmanagedCallersOnly]
    private static byte SelectDisassembleSwords(nint context, long taskId, nint nodeName, nint name, nint parameters,
        long recognitionId, TargetBox* box, nint data)
    {
        try
        {
            if (Marshal.PtrToStringUTF8(nodeName) == "DT_ForgeSelectAllowedSwords")
                return ExecuteDesktopAction(new MFAAvalonia.Extensions.MaaFW.Custom.ForgeDisassembleSelectAction(), context, parameters);
            if (Marshal.PtrToStringUTF8(nodeName) != ClearanceSelectNode)
                return 0;

            using var runtime = new DisassembleRuntime(context);
            runtime.Route(null);
            RunDisassembleClearance(runtime);
            return 1;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[刀解清仓] 已停止选刀：{error.Message}");
            return 0;
        }
    }

    private static void RunDisassembleClearance(DisassembleRuntime runtime)
    {
        var allowedNames = runtime.ReadAllowedNames();
        var image = runtime.Capture();
        if (!ReadClearanceText(runtime, 572, 59, 144, 44).Contains("刀解选择", StringComparison.Ordinal))
            throw new InvalidOperationException("未确认刀解选择画面");

        if (!TryReadClearanceCount(runtime, out var initialCount))
            throw new InvalidOperationException("无法识别有效的刀解已选数量");
        if (initialCount > 0)
        {
            runtime.Click(1200, 378);
            VerifyClearanceSelection(runtime, 0, null);
            image = runtime.Capture();
        }

        // 沿用桌面以红色勾选标记判断保护刀剑是否仍在列表中的检查。
        if (ProtectedSwordsVisible(image))
        {
            runtime.Click(137, 141);
            image = runtime.Capture();
        }
        EnsureProtectedSwordsHidden(image);
        ResetDisassembleList(runtime, image);

        var expectedCount = 0;
        byte[]? beforeScroll = null;
        while (true)
        {
            image = runtime.Capture();
            EnsureProtectedSwordsHidden(image);
            if (!TryReadClearanceCount(runtime, out var count) || count != expectedCount)
                throw new InvalidOperationException("当前已选数量与本轮验证过的选择不一致");

            var border = ReadClearanceColumn(image, 78);
            var selection = ReadClearanceColumn(image, 80);
            var rows = FindClearanceRows(border, selection);
            var shortList = IsShortClearanceList(border, selection);
            if (rows.Count == 0 && !shortList)
                throw new InvalidOperationException("未识别到完整刀剑行");

            var atEnd = shortList || IsClearanceBottom(image);
            var scrollbar = ReadClearanceColumn(image, ClearanceScrollBarX);
            if (beforeScroll != null && beforeScroll.AsSpan().SequenceEqual(scrollbar) && !atEnd)
                throw new InvalidOperationException("刀剑列表未翻页，且未识别到列表末尾");

            if (expectedCount == 30)
            {
                runtime.Route("D_ClickDisassembleButton");
                return;
            }

            var target = FindAllowedClearanceRow(runtime, rows, allowedNames);
            if (target is { } match)
            {
                runtime.Click(1047, match.Row.CenterY);
                VerifyClearanceSelection(runtime, expectedCount + 1, match);
                expectedCount++;
                beforeScroll = null;
                continue;
            }

            if (atEnd)
            {
                if (expectedCount > 0)
                    runtime.Route("D_ClickDisassembleButton");
                else
                {
                    var capacity = ReadClearanceText(runtime, 962, 68, 120, 29);
                    if (!TryReadRatio(capacity, out var current, out var maximum))
                        throw new InvalidOperationException("无法读取所持刀剑容量");
                    runtime.Route(current < maximum ? "D_OpenMenuForMailbox" : "D_CompleteClearance");
                }
                return;
            }

            beforeScroll = scrollbar;
            runtime.ScrollList();
        }
    }

    private static string ReadClearanceText(DisassembleRuntime runtime, int x, int y, int width, int height)
    {
        using var query = runtime.Ocr(x, y, width, height);
        var best = query.RootElement.GetProperty("best");
        return best.ValueKind == JsonValueKind.Object ? best.GetProperty("text").GetString() ?? "" : "";
    }

    private static bool TryReadClearanceCount(DisassembleRuntime runtime, out int count)
        => TryReadRatio(ReadClearanceText(runtime, 1140, 313, 125, 29), out count, out var limit) && limit == 30;

    private static (ClearanceRow Row, string Name)? FindAllowedClearanceRow(DisassembleRuntime runtime,
        List<ClearanceRow> rows, HashSet<string> allowedNames)
    {
        if (rows.All(row => row.IsSelected))
            return null;

        using var query = runtime.Ocr(125, 155, 260, 535);
        var results = query.RootElement.GetProperty("all");
        foreach (var row in rows.Where(row => !row.IsSelected))
        {
            var name = ReadClearanceRowName(results, row);
            if (name == null)
                throw new InvalidOperationException("无法唯一确认完整刀剑行的刀名");
            if (allowedNames.Contains(name))
                return (row, name);
        }
        return null;
    }

    private static string? ReadClearanceRowName(JsonElement results, ClearanceRow row)
    {
        string? name = null;
        foreach (var result in results.EnumerateArray())
        {
            var box = result.GetProperty("box");
            var x = box[0].GetInt32();
            var y = box[1].GetInt32();
            if (!MFAAvalonia.Extensions.MaaFW.Custom.ForgeDisassembleSelectAction.IsClearanceSwordNameResult(x)
                || y < row.Bottom - 28 || y > row.Bottom || result.GetProperty("score").GetDouble() < 0.7)
                continue;
            var text = result.GetProperty("text").GetString();
            if (string.IsNullOrWhiteSpace(text))
                continue;
            var candidate = NormalizeClearanceName(text);
            if (name != null && name != candidate)
                return null;
            name = candidate;
        }
        return name;
    }

    private static void VerifyClearanceSelection(DisassembleRuntime runtime, int expected,
        (ClearanceRow Row, string Name)? target)
    {
        // 只观察点击结果，数量与行状态同时吻合后才继续。
        for (var observation = 0; observation < 12; observation++)
        {
            var image = runtime.Capture();
            if (target != null)
                EnsureProtectedSwordsHidden(image);
            if (TryReadClearanceCount(runtime, out var count) && count == expected)
            {
                var rows = FindClearanceRows(ReadClearanceColumn(image, 78), ReadClearanceColumn(image, 80));
                if (target == null && rows.All(row => !row.IsSelected))
                    return;
                if (target is { } match && rows.Any(row => row.Top == match.Row.Top && row.IsSelected))
                {
                    using var query = runtime.Ocr(125, 155, 260, 535);
                    if (ReadClearanceRowName(query.RootElement.GetProperty("all"), match.Row) == match.Name)
                        return;
                }
            }
            Thread.Sleep(100);
        }
        throw new InvalidOperationException("刀剑选择状态或数量未按预期变化");
    }

    private static void ResetDisassembleList(DisassembleRuntime runtime, nint image)
    {
        if (IsShortClearanceList(ReadClearanceColumn(image, 78), ReadClearanceColumn(image, 80)))
            return;
        var top = FindClearanceThumbTop(ReadClearanceColumn(image, ClearanceScrollBarX));
        if (top < 0)
            throw new InvalidOperationException("无法定位刀解列表滚动条");
        if (top <= 4)
            return;
        runtime.SwipeToTop(ClearanceListTop + top + 5);
        image = runtime.Capture();
        if (FindClearanceThumbTop(ReadClearanceColumn(image, ClearanceScrollBarX)) is < 0 or > 4)
            throw new InvalidOperationException("无法确认刀解列表已回到顶部");
    }

    private static void EnsureProtectedSwordsHidden(nint image)
    {
        if (ProtectedSwordsVisible(image))
            throw new InvalidOperationException("保护中的刀剑尚未隐藏");
    }
}
