// 适配桌面习合、修刀和刷花动作使用的接口；业务动作直接链接桌面源文件。
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Avalonia
{
    public readonly record struct PixelRect(int X, int Y, int Width, int Height);
    public readonly record struct PixelSize(int Width, int Height);
}

namespace Avalonia.Media.Imaging
{
    public sealed unsafe class Bitmap(int width, int height, int channels, nint pixels) : IDisposable
    {
        public Avalonia.PixelSize PixelSize => new(width, height);
        public void CopyPixels(Avalonia.PixelRect roi, nint destination, int size, int stride)
        {
            if (pixels == 0 || channels is not (3 or 4) || roi.X < 0 || roi.Y < 0 ||
                roi.X + roi.Width > width || roi.Y + roi.Height > height ||
                stride < roi.Width * 4 || size < (roi.Height - 1) * stride + roi.Width * 4)
                throw new ArgumentException("习合截图区域或像素缓冲区无效。");
            for (var y = 0; y < roi.Height; y++)
            {
                var source = (byte*)pixels + ((roi.Y + y) * width + roi.X) * channels;
                var target = (byte*)destination + y * stride;
                for (var x = 0; x < roi.Width; x++)
                {
                    target[x * 4] = source[x * channels];
                    target[x * 4 + 1] = source[x * channels + 1];
                    target[x * 4 + 2] = source[x * channels + 2];
                    target[x * 4 + 3] = channels == 4 ? source[x * channels + 3] : (byte)255;
                }
            }
        }
        // 像素生命周期由截图对象持有，此视图不重复释放。
        public void Dispose() { }
    }
}

namespace MaaFramework.Binding
{
    public sealed class MaaStopException : OperationCanceledException { }
    public sealed class MaaImageBuffer(nint nativeHandle, Avalonia.Media.Imaging.Bitmap bitmap, Action release) : IDisposable
    {
        public nint NativeHandle => nativeHandle;
        public Avalonia.Media.Imaging.Bitmap ToBitmap() => bitmap;
        public unsafe bool TryGetEncodedData(out Stream stream)
        {
            var size = bitmap.PixelSize;
            var pixels = new byte[size.Width * size.Height * 4];
            fixed (byte* destination = pixels)
                bitmap.CopyPixels(new(0, 0, size.Width, size.Height), (nint)destination, pixels.Length, size.Width * 4);
            var buffer = new MemoryStream();
            using (var writer = new BinaryWriter(buffer, System.Text.Encoding.UTF8, true))
            {
                writer.Write("MATRBGRA"u8);
                writer.Write(size.Width);
                writer.Write(size.Height);
                writer.Write(pixels);
            }
            buffer.Position = 0;
            stream = buffer;
            return true;
        }
        public void Dispose() => release();
    }
    public sealed class MaaNode
    {
        public string Name { get; init; } = "";
        public string Recognition { get; init; } = "OCR";
        public string? Template { get; init; }
        public double Threshold { get; init; }
        public List<int>? Upper { get; init; }
        public List<int>? Lower { get; init; }
        public int Count { get; init; }
        public bool OnlyRec { get; init; }
        public List<int> Roi { get; init; } = [];
        public List<string> Expected { get; init; } = [];
    }
    public sealed record MaaRecognitionDetail(string Detail);
    public interface IMaaContext
    {
        object Tasker => this;
        MaaImageBuffer? GetImage();
        string GetText(int x, int y, int width, int height, MaaImageBuffer image);
        MaaRecognitionDetail? RunRecognition(MaaNode node, MaaImageBuffer image);
        void ClickWithProgress(int x, int y);
        void TouchDownWithProgress(int contact, int x, int y, int pressure);
        void TouchMoveWithProgress(int contact, int x, int y, int pressure);
        void TouchUpWithProgress(int contact);
        void ThrowIfStopping();
    }
}

namespace MaaFramework.Binding.Custom
{
    public interface IMaaCustomAction
    {
        string Name { get; set; }
        bool Run<T>(T context, in RunArgs args, in RunResults results) where T : MaaFramework.Binding.IMaaContext;
    }
    public readonly record struct RunArgs(string ActionParam);
    public readonly record struct RunResults;
    public interface IMaaCustomRecognition
    {
        string Name { get; set; }
        bool Analyze<T>(T context, in AnalyzeArgs args, in AnalyzeResults results) where T : MaaFramework.Binding.IMaaContext;
    }
    public readonly record struct AnalyzeArgs(string RecognitionParam);
    public readonly record struct AnalyzeResults;
}

namespace MFAAvalonia.Helper
{
    public static class LoggerHelper
    {
        public static void Info(string message) => Console.Error.WriteLine(message);
        public static void Warning(string message) => Console.Error.WriteLine(message);
        public static void Error(string message) => Console.Error.WriteLine(message);
    }
    public static class ActionParamHelper
    {
        public static Newtonsoft.Json.Linq.JObject Parse(string? json) => new(json);
        public static MFAAvalonia.Extensions.MaaFW.PortableActivityProcessor? ResolveOwnerProcessor(MaaFramework.Binding.IMaaContext context)
            => MFAAvalonia.Extensions.MaaFW.MaaProcessor.ResolveByTasker(context.Tasker);
        public static void ThrowIfStopping(MaaFramework.Binding.IMaaContext context) => context.ThrowIfStopping();
        public static void SleepWithStopCheck(MaaFramework.Binding.IMaaContext context, int milliseconds)
        {
            var until = Environment.TickCount64 + milliseconds;
            while (true)
            {
                context.ThrowIfStopping();
                var remaining = until - Environment.TickCount64;
                if (remaining <= 0) return;
                Thread.Sleep((int)Math.Min(remaining, 50));
            }
        }
    }
}

namespace MFAAvalonia.Extensions
{
    public static class MaaExtensions
    {
        public sealed record RecognitionResult(string Text, List<int> Box);
        public sealed class RecognitionQuery
        {
            public List<RecognitionResult> All { get; } = [];
            public RecognitionText? Best { get; init; }
            public List<RecognitionText>? Filtered { get; init; }
        }
        public sealed class RecognitionText { public string Text { get; init; } = ""; }
    }
}

namespace Newtonsoft.Json
{
    // 桌面动作只在稀有度刀名回退时反序列化此结构，使用手动字段映射以兼容 NativeAOT。
    public static class JsonConvert
    {
        public static T? DeserializeObject<T>(string json) where T : class
        {
            if (typeof(T) == typeof(List<string>))
            {
                using var names = JsonDocument.Parse(json);
                if (names.RootElement.ValueKind != JsonValueKind.Array) throw new JsonException("刀剑名单必须为字符串数组。");
                return (T)(object)names.RootElement.EnumerateArray().Select(value => value.GetString() ?? "").ToList();
            }
            if (typeof(T) != typeof(MFAAvalonia.Extensions.MaaExtensions.RecognitionQuery))
                throw new NotSupportedException("安卓习合仅支持识别结果字段映射。");
            using var document = JsonDocument.Parse(json);
            var text = document.RootElement.TryGetProperty("best", out var best) && best.ValueKind == JsonValueKind.Object &&
                best.TryGetProperty("text", out var value) ? value.GetString() ?? "" : "";
            return (T)(object)new MFAAvalonia.Extensions.MaaExtensions.RecognitionQuery
            {
                Best = new() { Text = text },
                Filtered = document.RootElement.TryGetProperty("filtered", out var filtered) && filtered.ValueKind == JsonValueKind.Array
                    ? filtered.EnumerateArray().Select(item => new MFAAvalonia.Extensions.MaaExtensions.RecognitionText
                    { Text = item.TryGetProperty("text", out var value) ? value.GetString() ?? "" : "" }).ToList() : null
            };
        }
        public static string SerializeObject(IEnumerable<string> values)
            => "[" + string.Join(",", values.Select(value => "\"" + JsonEncodedText.Encode(value) + "\"")) + "]";
    }
    public class JsonException(string message) : Exception(message);
}

namespace MFAAvalonia.Extensions.MaaFW.Custom
{
    public static class ListOcrScan
    {
        public static MaaExtensions.RecognitionQuery? OcrAll<T>(T context, MaaFramework.Binding.MaaImageBuffer image,
            int[] roi) where T : MaaFramework.Binding.IMaaContext
        {
            var result = context.RunRecognition(new() { Roi = [.. roi] }, image);
            if (result == null) return null;
            using var json = JsonDocument.Parse(result.Detail);
            if (!json.RootElement.TryGetProperty("all", out var all) || all.ValueKind != JsonValueKind.Array)
                return null;
            var query = new MaaExtensions.RecognitionQuery();
            foreach (var item in all.EnumerateArray())
            {
                if (item.TryGetProperty("text", out var text) && item.TryGetProperty("box", out var box) &&
                    box.ValueKind == JsonValueKind.Array && box.GetArrayLength() == 4)
                    query.All.Add(new(text.GetString() ?? "", box.EnumerateArray().Select(x => x.GetInt32()).ToList()));
            }
            return query;
        }

        public const int ScrollSettleMilliseconds = 150;
        // 沿用桌面列表的竖直上滑和横向消除惯性轨迹。
        public static void ScrollUp<T>(T context, int[] scroll) where T : MaaFramework.Binding.IMaaContext
        {
            context.TouchDownWithProgress(0, scroll[0], scroll[1], 1);
            try
            {
                MFAAvalonia.Helper.ActionParamHelper.SleepWithStopCheck(context, 20);
                for (var i = 1; i <= 14; i++)
                {
                    context.TouchMoveWithProgress(0, scroll[0], scroll[1] - (scroll[1] - scroll[3]) * i / 14, 1);
                    MFAAvalonia.Helper.ActionParamHelper.SleepWithStopCheck(context, 40);
                }
                for (var i = 1; i <= 10; i++)
                {
                    context.TouchMoveWithProgress(0, scroll[0] + 200 * i / 10, scroll[3], 1);
                    MFAAvalonia.Helper.ActionParamHelper.SleepWithStopCheck(context, 40);
                }
            }
            finally { context.TouchUpWithProgress(0); }
        }
    }
}
