using System.Runtime.InteropServices;
using System.Text.Json;

internal static unsafe partial class Program
{
    private sealed class DisassembleRuntime : IDisposable
    {
        private readonly nint _context;
        private readonly nint _tasker;
        private readonly nint _controller;
        private readonly nint _image;

        public DisassembleRuntime(nint context)
        {
            _context = context;
            _tasker = MaaContextGetTasker(context);
            _controller = _tasker == 0 ? 0 : MaaTaskerGetController(_tasker);
            if (_controller == 0)
                throw new InvalidOperationException("刀解任务的 MaaFW 控制器不可用");
            _image = DisassembleImageCreate();
            if (_image == 0)
                throw new InvalidOperationException("无法分配刀解截图缓冲区");
        }

        public void Dispose() => DisassembleImageDestroy(_image);

        public HashSet<string> ReadAllowedNames()
        {
            using var settings = ReadNativeJson(buffer => MaaContextGetNodeData(_context, "MatrAndroidSettings", buffer));
            var options = settings.RootElement.GetProperty("attach");
            const string prefix = "allow_sword:";
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var field in options.EnumerateObject())
            {
                if (field.Value.ValueKind == JsonValueKind.True && field.Name.StartsWith(prefix, StringComparison.Ordinal))
                    names.Add(NormalizeClearanceName(field.Name[prefix.Length..]));
            }
            if (names.Count == 0)
                throw new InvalidOperationException("许可名单为空，停止当前操作");
            return names;
        }

        public nint Capture()
        {
            CheckStopping();
            Wait(DisassemblePostScreencap(_controller));
            if (DisassembleCachedImage(_controller, _image) == 0
                || DisassembleImageWidth(_image) != ClearanceWidth
                || DisassembleImageHeight(_image) != ClearanceHeight
                || DisassembleImageType(_image) is not (16 or 24))
                throw new InvalidOperationException("刀解需要 1280×720 的 8 位 BGR 或 BGRA 截图");
            return _image;
        }

        public JsonDocument Ocr(int x, int y, int width, int height)
        {
            CheckStopping();
            var roi = FormattableString.Invariant($"{{\"roi\":[{x},{y},{width},{height}]}}");
            var recognition = DisassembleRecognize(_context, "OCR", roi, _image);
            if (recognition == 0)
                throw new InvalidOperationException("刀解 OCR 未返回识别结果");
            return ReadNativeJson(buffer => DisassembleRecognitionDetail(_tasker, recognition, 0, 0, 0, 0, buffer, 0, 0));
        }

        public void Click(int x, int y)
        {
            CheckStopping();
            Wait(DisassemblePostClick(_controller, x, y));
        }

        public void SwipeToTop(int startY)
        {
            CheckStopping();
            Wait(DisassemblePostSwipe(_controller, ClearanceScrollBarX, startY,
                ClearanceScrollBarX, ClearanceListTop + 6, 500));
        }

        public void ScrollList()
        {
            const int startX = 486;
            const int startY = 650;
            const int endY = 258;
            CheckStopping();
            var touch = DisassemblePostTouchDown(_controller, 0, startX, startY, 1);
            try
            {
                Wait(touch);
                Thread.Sleep(20);
                // 保留桌面的 L 形拖动轨迹，抬手前只横移，避免纵向惯性造成漏扫。
                for (var step = 1; step <= 14; step++)
                    MoveTouch(startX, startY - (startY - endY) * step / 14);
                for (var step = 1; step <= 10; step++)
                    MoveTouch(startX + 200 * step / 10, endY);
            }
            finally
            {
                if (touch != 0)
                    Wait(DisassemblePostTouchUp(_controller, 0));
            }
        }

        public void Route(string? next)
        {
            CheckStopping();
            var list = DisassembleStringListCreate();
            if (list == 0)
                throw new InvalidOperationException("无法分配刀解分支缓冲区");
            try
            {
                if (next != null)
                {
                    var value = MaaStringBufferCreate();
                    if (value == 0)
                        throw new InvalidOperationException("无法分配刀解分支名称缓冲区");
                    try
                    {
                        if (DisassembleStringSet(value, next) == 0 || DisassembleStringListAppend(list, value) == 0)
                            throw new InvalidOperationException("无法写入刀解分支");
                    }
                    finally
                    {
                        MaaStringBufferDestroy(value);
                    }
                }
                if (DisassembleOverrideNext(_context, ClearanceSelectNode, list) == 0)
                    throw new InvalidOperationException("无法设置刀解后续分支");
            }
            finally
            {
                DisassembleStringListDestroy(list);
            }
        }

        private static JsonDocument ReadNativeJson(Func<nint, byte> read)
        {
            var buffer = MaaStringBufferCreate();
            if (buffer == 0)
                throw new InvalidOperationException("无法分配 MaaFW 字符串缓冲区");
            try
            {
                if (read(buffer) == 0)
                    throw new InvalidOperationException("无法读取 MaaFW 的刀解设置或识别结果");
                return JsonDocument.Parse(Marshal.PtrToStringUTF8(MaaStringBufferGet(buffer))
                    ?? throw new InvalidOperationException("MaaFW 返回了空字符串指针"));
            }
            finally
            {
                MaaStringBufferDestroy(buffer);
            }
        }

        private void MoveTouch(int x, int y)
        {
            CheckStopping();
            Wait(DisassemblePostTouchMove(_controller, 0, x, y, 1));
            Thread.Sleep(40);
        }

        private void CheckStopping()
        {
            if (DisassembleTaskerStopping(_tasker) != 0)
                throw new OperationCanceledException("刀解任务正在停止");
        }

        private void Wait(long command)
        {
            if (command == 0 || MaaControllerWait(_controller, command) != MaaStatusSucceeded)
                throw new InvalidOperationException("刀解截图或输入未成功");
        }
    }

    [LibraryImport(AgentLibrary, EntryPoint = "MaaImageBufferCreate")]
    private static partial nint DisassembleImageCreate();

    [LibraryImport(AgentLibrary, EntryPoint = "MaaImageBufferDestroy")]
    private static partial void DisassembleImageDestroy(nint image);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaImageBufferWidth")]
    private static partial int DisassembleImageWidth(nint image);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaImageBufferHeight")]
    private static partial int DisassembleImageHeight(nint image);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaImageBufferType")]
    private static partial int DisassembleImageType(nint image);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaImageBufferChannels")]
    private static partial int DisassembleImageChannels(nint image);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaImageBufferGetRawData")]
    private static partial nint DisassembleImageRawData(nint image);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaTaskerStopping")]
    private static partial byte DisassembleTaskerStopping(nint tasker);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaControllerPostScreencap")]
    private static partial long DisassemblePostScreencap(nint controller);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaControllerCachedImage")]
    private static partial byte DisassembleCachedImage(nint controller, nint image);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaControllerPostClick")]
    private static partial long DisassemblePostClick(nint controller, int x, int y);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaControllerPostSwipe")]
    private static partial long DisassemblePostSwipe(nint controller, int x1, int y1, int x2, int y2, int duration);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaControllerPostTouchDown")]
    private static partial long DisassemblePostTouchDown(nint controller, int contact, int x, int y, int pressure);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaControllerPostTouchMove")]
    private static partial long DisassemblePostTouchMove(nint controller, int contact, int x, int y, int pressure);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaControllerPostTouchUp")]
    private static partial long DisassemblePostTouchUp(nint controller, int contact);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaContextRunRecognitionDirect", StringMarshalling = StringMarshalling.Utf8)]
    private static partial long DisassembleRecognize(nint context, string type, string parameters, nint image);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaTaskerGetRecognitionDetail")]
    private static partial byte DisassembleRecognitionDetail(nint tasker, long recognition, nint node, nint algorithm,
        nint hit, nint box, nint detail, nint raw, nint draws);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaStringListBufferCreate")]
    private static partial nint DisassembleStringListCreate();

    [LibraryImport(AgentLibrary, EntryPoint = "MaaStringListBufferDestroy")]
    private static partial void DisassembleStringListDestroy(nint list);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaStringListBufferAppend")]
    private static partial byte DisassembleStringListAppend(nint list, nint value);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaStringBufferSet", StringMarshalling = StringMarshalling.Utf8)]
    private static partial byte DisassembleStringSet(nint buffer, string value);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaContextOverrideNext", StringMarshalling = StringMarshalling.Utf8)]
    private static partial byte DisassembleOverrideNext(nint context, string node, nint list);
}
