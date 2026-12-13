using System.Text.RegularExpressions;

internal static unsafe partial class Program
{
    private const int ClearanceWidth = 1280;
    private const int ClearanceHeight = 720;
    private const int ClearanceListTop = 156;
    private const int ClearanceListHeight = 536;
    private const int ClearanceScrollBarX = 1115;

    // 复用桌面清仓的真实视觉坐标及颜色。安卓从 MaaFW 截图读取 BGR，列数据按 BGRA 展开。
    private static byte[] ReadClearanceColumn(nint image, int x)
    {
        var channels = DisassembleImageChannels(image);
        var pixels = (byte*)DisassembleImageRawData(image);
        if (pixels == null || channels is not (3 or 4))
            throw new InvalidOperationException("无法读取刀解截图的像素");

        var column = new byte[ClearanceListHeight * 4];
        for (var row = 0; row < ClearanceListHeight; row++)
        {
            var offset = ((ClearanceListTop + row) * ClearanceWidth + x) * channels;
            new ReadOnlySpan<byte>(pixels + offset, 3).CopyTo(column.AsSpan(row * 4, 3));
        }
        return column;
    }

    private static bool IsClearanceBottom(nint image)
    {
        var pixels = (byte*)DisassembleImageRawData(image);
        var channels = DisassembleImageChannels(image);
        if (pixels == null || channels is not (3 or 4))
            throw new InvalidOperationException("无法读取刀解列表底部标记");

        var pixel = pixels + (692 * ClearanceWidth + ClearanceScrollBarX) * channels;
        return Math.Abs(pixel[2] - 114) <= 1
            && Math.Abs(pixel[1] - 113) <= 1
            && Math.Abs(pixel[0] - 113) <= 1;
    }

    // 刀解只接受完整刀名，沿用桌面同字异体映射。
    private static readonly Dictionary<char, char> GlyphMap = new()
    {
        // 日文汉字字形 / 繁体 → 简体（刀名刀装用字）
        ['長'] = '长', ['後'] = '后', ['國'] = '国', ['広'] = '广', ['廣'] = '广',
        ['義'] = '义', ['貫'] = '贯', ['亀'] = '龟', ['貞'] = '贞', ['愛'] = '爱',
        ['徹'] = '彻', ['薬'] = '药', ['竜'] = '龙', ['鶴'] = '鹤', ['蛍'] = '萤',
        ['極'] = '极', ['伝'] = '传', ['撃'] = '击', ['鈴'] = '铃', ['児'] = '儿',
        ['歳'] = '岁', ['剣'] = '剑', ['巻'] = '卷', ['飾'] = '饰', ['雑'] = '杂',
        ['沢'] = '泽', ['瀬'] = '濑', ['岡'] = '冈', ['島'] = '岛', ['軽'] = '轻',
        ['歩'] = '步', ['騎'] = '骑', ['鋭'] = '锐', ['鐵'] = '铁', ['鉄'] = '铁',
        ['曽'] = '曾', ['倶'] = '俱', ['鳴'] = '鸣', ['壓'] = '压', ['鐘'] = '钟',
        ['雲'] = '云', ['黒'] = '黑', ['豊'] = '丰',
        ['銃'] = '铳', ['槍'] = '枪',
    };

    private static string NormalizeClearanceName(string name)
        => new(name.Where(c => !char.IsWhiteSpace(c))
            .Select(c => GlyphMap.GetValueOrDefault(c, c)).ToArray());

    private static int FindClearanceThumbTop(byte[] column)
    {
        for (var y = 0; y < column.Length / 4 - 8; y++)
            if (Enumerable.Range(y, 8).All(index => IsClearanceColor(column, index, 243, 243, 242)))
                return y;
        return -1;
    }

    private readonly record struct ClearanceRow(int Top, int Bottom, bool IsSelected)
    {
        public int CenterY => (Top + Bottom) / 2;
    }

    /// <summary>以左侧固定外边框定位行，从左侧绿色标记读取选中状态，避开右侧资源闪光。</summary>
    private static List<ClearanceRow> FindClearanceRows(byte[] column, byte[] selection)
    {
        var rows = new List<ClearanceRow>();
        if (column.Length != ClearanceListHeight * 4 || selection.Length != column.Length)
            return rows;
        var start = -1;
        for (var y = 0; y <= ClearanceListHeight; y++)
        {
            var isBorder = y < ClearanceListHeight && IsClearanceColor(column, y, 175, 172, 162);
            if (isBorder)
            {
                if (start < 0)
                    start = y;
                continue;
            }
            // 完整外边框为87像素，实际刀剑行从外边框上方4像素开始。
            if (start >= 4 && y < ClearanceListHeight && y - start is >= 86 and <= 88)
            {
                var top = ClearanceListTop + start - 4;
                var bottom = ClearanceListTop + y - 2;
                rows.Add(new ClearanceRow(top, bottom,
                    IsClearanceColor(selection, (top + bottom) / 2 - ClearanceListTop, 145, 255, 67)));
            }
            start = -1;
        }
        return rows;
    }

    /// <summary>不足一页或空列表时，列表末端必须有连续空白；未知色带不能当作空列表。</summary>
    private static bool IsShortClearanceList(byte[] column, byte[] selection)
    {
        if (column.Length != ClearanceListHeight * 4)
            return false;
        var rows = FindClearanceRows(column, selection);
        var last = rows.Count == 0 ? -1 : rows[^1].Bottom - ClearanceListTop;
        if (last >= ClearanceListHeight - 40)
            return false;
        for (var y = last < 0 ? 0 : last + 6; y < ClearanceListHeight; y++)
            if (!IsClearanceColor(column, y, 248, 244, 230))
                return false;
        return true;
    }

    private static bool IsClearanceColor(byte[] column, int y, int red, int green, int blue)
        => Math.Abs(column[y * 4 + 2] - red) <= 1
            && Math.Abs(column[y * 4 + 1] - green) <= 1
            && Math.Abs(column[y * 4] - blue) <= 1;

    private static bool TryReadRatio(string? text, out int current, out int maximum)
    {
        current = maximum = 0;
        var match = Regex.Match(text ?? string.Empty, @"(?<current>\d+)\s*/\s*(?<maximum>\d+)");
        return match.Success && int.TryParse(match.Groups["current"].Value, out current)
            && int.TryParse(match.Groups["maximum"].Value, out maximum)
            && maximum > 0 && current <= maximum;
    }

    private static bool ProtectedSwordsVisible(nint image)
    {
        var pixels = (byte*)DisassembleImageRawData(image);
        var channels = DisassembleImageChannels(image);
        if (pixels == null || channels is not (3 or 4))
            throw new InvalidOperationException("无法读取保护刀剑的勾选标记");

        // 与桌面相同的 4×4 区域和颜色范围，至少一个像素命中即视为已勾选。
        for (var y = 141; y < 145; y++)
        {
            for (var x = 137; x < 141; x++)
            {
                var pixel = pixels + (y * ClearanceWidth + x) * channels;
                if (pixel[2] is >= 172 and <= 178 && pixel[1] is >= 21 and <= 27 && pixel[0] is >= 21 and <= 27)
                    return true;
            }
        }
        return false;
    }
}
