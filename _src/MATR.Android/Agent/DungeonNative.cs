using System.Runtime.InteropServices;
using System.Text.Json;

internal static unsafe partial class Program
{
    private const int DungeonWidth = 1280;
    private const int DungeonHeight = 720;

    private sealed class DungeonSession : IDisposable
    {
        private readonly nint _context;
        private readonly nint _tasker;
        private readonly nint _controller;
        private readonly nint _image;
        private readonly nint _detail;

        public DungeonSession(nint context)
        {
            _context = context;
            _tasker = context == 0 ? 0 : DungeonGetTasker(context);
            _controller = _tasker == 0 ? 0 : DungeonGetController(_tasker);
            if (_controller == 0)
                throw new InvalidOperationException("地下城控制器不可用");

            CheckStopping();
            _image = DungeonCreateImage();
            _detail = DungeonCreateString();
            if (_image == 0 || _detail == 0)
            {
                Dispose();
                throw new InvalidOperationException("无法创建地下城识别缓冲区");
            }
        }

        public int ReadStableFloor(DungeonRegion region, int? expected = null)
        {
            const int requiredReads = 3;
            const int maxReads = 15;
            var roi = FormattableString.Invariant($"{{\"roi\":[{region.X},{region.Y},{region.Width},{region.Height}]}}");
            int? previous = null;
            var consecutive = 0;
            for (var attempt = 0; attempt < maxReads; attempt++)
            {
                if (attempt > 0)
                    Pause(200);

                var current = ReadFloor(roi);
                if (!current.HasValue || (expected.HasValue && current != expected))
                {
                    previous = null;
                    consecutive = 0;
                    continue;
                }

                consecutive = current == previous ? consecutive + 1 : 1;
                previous = current;
                if (consecutive == requiredReads)
                    return current.Value;
            }

            throw new InvalidOperationException(expected.HasValue
                ? $"点击后无法连续确认 {expected.Value} 层"
                : "无法连续确认当前层数");
        }

        private int? ReadFloor(string roi)
        {
            CheckStopping();
            WaitForCommand(DungeonPostScreencap(_controller), "截图");
            if (DungeonCachedImage(_controller, _image) == 0)
                return null;
            if (DungeonImageWidth(_image) != DungeonWidth || DungeonImageHeight(_image) != DungeonHeight)
                throw new InvalidOperationException("地下城选层需要 1280×720 截图");

            CheckStopping();
            var id = DungeonRecognize(_context, "OCR", roi, _image);
            CheckStopping();
            byte hit = 0;
            if (id <= 0 || DungeonRecognitionDetail(_tasker, id, 0, 0, &hit, null, _detail, 0, 0) == 0 || hit == 0)
                return null;
            using var result = JsonDocument.Parse(Marshal.PtrToStringUTF8(DungeonGetString(_detail)) ?? "{}");
            if (result.RootElement.TryGetProperty("best", out var best) && best.ValueKind == JsonValueKind.Object &&
                best.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
                return DungeonParseFloor(text.GetString());
            return null;
        }

        public void Click(DungeonRegion button)
        {
            CheckStopping();
            WaitForCommand(DungeonPostClick(_controller, button.X + button.Width / 2, button.Y + button.Height / 2), "点击");
        }

        public void CheckStopping()
        {
            if (DungeonStopping(_tasker) != 0)
                throw new OperationCanceledException();
        }

        private void WaitForCommand(long id, string operation)
        {
            if (id <= 0)
                throw new InvalidOperationException($"地下城{operation}未提交");

            var deadline = Environment.TickCount64 + 10_000;
            while (Environment.TickCount64 < deadline)
            {
                CheckStopping();
                var status = DungeonControllerStatus(_controller, id);
                if (status == MaaStatusSucceeded)
                    return;
                // MaaFW 状态 1000 和 2000 分别表示排队中和执行中。
                if (status is not (1000 or 2000))
                    throw new InvalidOperationException($"地下城{operation}失败，状态 {status}");
                Thread.Sleep(50);
            }

            throw new TimeoutException($"地下城{operation}超时");
        }

        private void Pause(int milliseconds)
        {
            for (var remaining = milliseconds; remaining > 0; remaining -= 50)
            {
                CheckStopping();
                Thread.Sleep(Math.Min(remaining, 50));
            }
        }

        public void Dispose()
        {
            if (_detail != 0)
                DungeonDestroyString(_detail);
            if (_image != 0)
                DungeonDestroyImage(_image);
        }
    }

    [LibraryImport(AgentLibrary, EntryPoint = "MaaAgentServerRegisterCustomAction", StringMarshalling = StringMarshalling.Utf8)]
    private static partial byte DungeonRegisterAction(string name,
        delegate* unmanaged<nint, long, nint, nint, nint, long, TargetBox*, nint, byte> callback, nint data);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaContextGetTasker")]
    private static partial nint DungeonGetTasker(nint context);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaTaskerGetController")]
    private static partial nint DungeonGetController(nint tasker);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaTaskerStopping")]
    private static partial byte DungeonStopping(nint tasker);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaControllerPostScreencap")]
    private static partial long DungeonPostScreencap(nint controller);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaControllerPostClick")]
    private static partial long DungeonPostClick(nint controller, int x, int y);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaControllerStatus")]
    private static partial int DungeonControllerStatus(nint controller, long actionId);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaControllerCachedImage")]
    private static partial byte DungeonCachedImage(nint controller, nint image);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaImageBufferCreate")]
    private static partial nint DungeonCreateImage();

    [LibraryImport(AgentLibrary, EntryPoint = "MaaImageBufferDestroy")]
    private static partial void DungeonDestroyImage(nint image);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaImageBufferWidth")]
    private static partial int DungeonImageWidth(nint image);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaImageBufferHeight")]
    private static partial int DungeonImageHeight(nint image);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaStringBufferCreate")]
    private static partial nint DungeonCreateString();

    [LibraryImport(AgentLibrary, EntryPoint = "MaaStringBufferDestroy")]
    private static partial void DungeonDestroyString(nint buffer);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaStringBufferGet")]
    private static partial nint DungeonGetString(nint buffer);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaContextRunRecognitionDirect", StringMarshalling = StringMarshalling.Utf8)]
    private static partial long DungeonRecognize(nint context, string type, string parameters, nint image);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaTaskerGetRecognitionDetail")]
    private static partial byte DungeonRecognitionDetail(nint tasker, long id, nint nodeName,
        nint algorithm, byte* hit, TargetBox* box, nint detail, nint raw, nint draws);
}
