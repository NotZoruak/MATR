using System.Runtime.InteropServices;
using System.Text.Json;

internal static unsafe partial class Program
{
    private sealed class FlowerBrushScreen : IDisposable
    {
        private const int Width = 1280;
        private const int Height = 720;
        private readonly nint _context;
        private readonly nint _tasker;
        private readonly nint _controller;
        private readonly nint _image;
        private int _channels;

        public FlowerBrushScreen(nint context)
        {
            _context = context;
            _tasker = MaaContextGetTasker(context);
            _controller = _tasker == 0 ? 0 : MaaTaskerGetController(_tasker);
            if (_controller == 0)
                throw new InvalidOperationException("MaaFW 控制器不可用");

            _image = FlowerBrushImageCreate();
            if (_image == 0)
                throw new InvalidOperationException("无法分配截图缓冲区");
        }

        public void Dispose() => FlowerBrushImageDestroy(_image);

        public void Capture()
        {
            CheckStopping();
            Wait(FlowerBrushPostScreencap(_controller));
            if (FlowerBrushCachedImage(_controller, _image) == 0 ||
                FlowerBrushImageWidth(_image) != Width || FlowerBrushImageHeight(_image) != Height)
                throw new InvalidOperationException("刷花选刀需要 1280×720 截图");

            _channels = FlowerBrushImageType(_image) switch
            {
                16 => 3,
                24 => 4,
                _ => throw new InvalidOperationException("截图格式须为 8 位 BGR 或 BGRA")
            };
        }

        public bool HasDamageWarning() =>
            MatchesNode("MatrAndroidFlowerBrushPreDamage") || MatchesNode("MatrAndroidFlowerBrushMarchingDamage");

        public bool MatchesNode(string node)
        {
            CheckStopping();
            return ReadHit(FlowerBrushRecognize(_context, node, "{}", _image));
        }

        public bool MatchesText(string roi, string expected, bool onlyRec = false)
        {
            CheckStopping();
            var options = $$"""{"roi":{{roi}},"expected":["{{JsonEncodedText.Encode(expected)}}"],"only_rec":{{(onlyRec ? "true" : "false")}}}""";
            return ReadHit(FlowerBrushRecognizeDirect(_context, "OCR", options, _image));
        }

        private bool ReadHit(long id)
        {
            byte hit = 0;
            if (id <= 0 || FlowerBrushRecognitionDetail(_tasker, id, 0, 0, &hit, 0, 0, 0, 0) == 0)
                throw new InvalidOperationException("无法读取识别结果");
            return hit != 0;
        }

        public int? FindTopLockedSelectableSword()
        {
            var pixels = (byte*)FlowerBrushRawImage(_image);
            if (pixels == null)
                throw new InvalidOperationException("无法读取截图像素");

            var rowStart = -1;
            for (var y = 126; y < 689; y++)
            {
                var marker = pixels + (y * Width + 59) * _channels;
                if (marker[2] == 227 && marker[1] == 202 && marker[0] == 109)
                {
                    if (rowStart < 0)
                        rowStart = y;
                    continue;
                }

                if (rowStart >= 0 && IsSelectable(rowStart))
                    return rowStart;
                rowStart = -1;
            }

            return rowStart >= 0 && IsSelectable(rowStart) ? rowStart : null;

            bool IsSelectable(int y)
            {
                var button = pixels + (y * Width + 1191) * _channels;
                return button[2] != 190 || button[1] != 190 || button[0] != 190;
            }
        }

        public void Click(int x, int y)
        {
            CheckStopping();
            Wait(FlowerBrushPostClick(_controller, x, y));
        }

        public void ScrollList()
        {
            CheckStopping();
            var touch = FlowerBrushTouchDown(_controller, 0, 596, 624, 100);
            try
            {
                Wait(touch);
                Thread.Sleep(20);
                MoveSegment(596, 624, 596, 128, 14);
                MoveSegment(596, 128, 873, 128, 10);
            }
            finally
            {
                // 即使任务停止或移动失败，也释放已按下的触点。
                if (touch != 0)
                    Wait(FlowerBrushTouchUp(_controller, 0));
            }

            Thread.Sleep(150);
        }

        private void MoveSegment(int startX, int startY, int endX, int endY, int steps)
        {
            for (var step = 1; step <= steps; step++)
            {
                CheckStopping();
                var x = startX + (endX - startX) * step / steps;
                var y = startY + (endY - startY) * step / steps;
                Wait(FlowerBrushTouchMove(_controller, 0, x, y, 100));
                Thread.Sleep(40);
            }
        }

        private void CheckStopping()
        {
            if (FlowerBrushTaskerStopping(_tasker) != 0)
                throw new OperationCanceledException();
        }

        private void Wait(long command)
        {
            if (command == 0 || MaaControllerWait(_controller, command) != MaaStatusSucceeded)
                throw new InvalidOperationException("MaaFW 截图或输入失败");
        }
    }

    [LibraryImport(AgentLibrary, EntryPoint = "MaaImageBufferCreate")]
    private static partial nint FlowerBrushImageCreate();

    [LibraryImport(AgentLibrary, EntryPoint = "MaaImageBufferDestroy")]
    private static partial void FlowerBrushImageDestroy(nint image);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaImageBufferWidth")]
    private static partial int FlowerBrushImageWidth(nint image);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaImageBufferHeight")]
    private static partial int FlowerBrushImageHeight(nint image);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaImageBufferType")]
    private static partial int FlowerBrushImageType(nint image);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaImageBufferGetRawData")]
    private static partial nint FlowerBrushRawImage(nint image);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaTaskerStopping")]
    private static partial byte FlowerBrushTaskerStopping(nint tasker);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaControllerPostScreencap")]
    private static partial long FlowerBrushPostScreencap(nint controller);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaControllerCachedImage")]
    private static partial byte FlowerBrushCachedImage(nint controller, nint image);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaControllerPostClick")]
    private static partial long FlowerBrushPostClick(nint controller, int x, int y);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaControllerPostTouchDown")]
    private static partial long FlowerBrushTouchDown(nint controller, int contact, int x, int y, int pressure);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaControllerPostTouchMove")]
    private static partial long FlowerBrushTouchMove(nint controller, int contact, int x, int y, int pressure);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaControllerPostTouchUp")]
    private static partial long FlowerBrushTouchUp(nint controller, int contact);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaContextRunRecognition", StringMarshalling = StringMarshalling.Utf8)]
    private static partial long FlowerBrushRecognize(nint context, string node, string overrides, nint image);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaContextRunRecognitionDirect", StringMarshalling = StringMarshalling.Utf8)]
    private static partial long FlowerBrushRecognizeDirect(nint context, string type, string parameters, nint image);

    [LibraryImport(AgentLibrary, EntryPoint = "MaaTaskerGetRecognitionDetail")]
    private static partial byte FlowerBrushRecognitionDetail(nint tasker, long recognition, nint node,
        nint algorithm, byte* hit, nint box, nint detail, nint raw, nint draws);
}
