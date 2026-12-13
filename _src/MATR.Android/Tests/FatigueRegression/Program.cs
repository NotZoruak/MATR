using System.Runtime.InteropServices;
using System.Text.Json;

internal static unsafe partial class Program
{
    private static string[] _texts = [];
    private static int _position;
    private static nint _detail;
    private static int Main()
    {
        Check("null", ["88/100"], true);
        Check("{}", ["88"], true);
        Check("{\"threshold\":91}", ["88"], true);
        Check("{\"threshold\":85}", ["88"], false);
        Check("{\"threshold\":91}", ["91"], false);
        Check("{\"threshold\":95}", ["91"], true);
        Check("{\"threshold\":91}", ["100", "100", "88", "100"], true);
        Check("{\"threshold\":91}", ["100", "100", "100"], false);
        Check("{\"threshold\":null}", ["88"], true);
        Check("{\"mode\":\"check_sortie_first\",\"threshold\":30}", ["31"], false);
        Check("{\"mode\":\"check_sortie_first\",\"threshold\":30}", ["31", "10"], false);
        Check("{\"mode\":\"check_sortie_first\",\"threshold\":30}", ["29"], true);
        foreach (var value in new string?[] { null, "", " ", "null", "{}" })
        {
            var p = value == null ? 0 : Marshal.StringToCoTaskMemUTF8(value);
            try
            {
                using var d = ReadCallbackOptions(p);
                if (d.RootElement.ValueKind != JsonValueKind.Object) throw new Exception("空参数未归一化。");
            }
            finally { if (p != 0) Marshal.FreeCoTaskMem(p); }
        }
        Console.WriteLine("疲劳回归通过：空参数、88/91拦截、配置阈值变化、阈值边界、后排成员、空OCR及作战模式。");
        return 0;
    }

    private static void Check(string options, string[] texts, bool expected)
    {
        _texts = texts;
        _position = 0;
        var p = Marshal.StringToCoTaskMemUTF8(options);
        try
        {
            delegate* unmanaged<nint, long, nint, nint, nint, nint, TargetBox*, nint, TargetBox*, nint, byte> callback = &FatigueCheck;
            TargetBox box = default;
            var actual = callback(1, 1, 0, 0, p, 1, null, 0, &box, 0) != 0;
            if (actual != expected) throw new Exception($"疲劳判断错误：{options}，预期{expected}，实际{actual}");
        }
        finally { Marshal.FreeCoTaskMem(p); }
    }

    private struct TargetBox { public int X, Y, Width, Height; }
    private static byte LogisticsRegisterRecognition(string name,
        delegate* unmanaged<nint, long, nint, nint, nint, nint, TargetBox*, nint, TargetBox*, nint, byte> callback, nint data) => 1;
    private static JsonDocument LogisticsReadOptions(nint pointer) => ReadCallbackOptions(pointer);
    private static nint LogisticsGetTasker(nint context) => 1;
    private static nint LogisticsCreateString() => 1;
    private static long LogisticsRunRecognition(nint context, string name, string query, nint image)
    {
        using var p = JsonDocument.Parse(query);
        if (!p.RootElement.GetProperty("only_rec").GetBoolean()) throw new Exception("疲劳识别必须使用 only_rec。");
        return ++_position;
    }
    private static byte LogisticsGetRecognitionDetail(nint tasker, long recognition, nint node, nint algorithm,
        byte* hit, TargetBox* box, nint detail, nint draw, nint raw)
    {
        if (_detail != 0) Marshal.FreeCoTaskMem(_detail);
        var text = recognition <= _texts.Length ? _texts[recognition - 1] : null;
        var json = text == null ? "{\"best\":null}" : "{\"best\":{\"text\":\"" + JsonEncodedText.Encode(text) + "\"}}";
        _detail = Marshal.StringToCoTaskMemUTF8(json);
        *hit = 1;
        return 1;
    }
    private static nint LogisticsGetString(nint buffer) => _detail;
    private static void LogisticsDestroyString(nint buffer)
    {
        if (_detail != 0) Marshal.FreeCoTaskMem(_detail);
        _detail = 0;
    }
    private static byte LogisticsSetString(nint buffer, string value) => 1;
}
