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
        public bool GreenMask { get; init; }
        public string? Template { get; init; }
        public double Threshold { get; init; }
        public List<int>? Upper { get; init; }
        public List<int>? Lower { get; init; }
        public int Count { get; init; }
        public bool OnlyRec { get; init; }
        public List<int> Roi { get; init; } = [];
        public List<string> Expected { get; init; } = [];
    }
    public sealed record MaaRecognitionDetail(string Detail) : IDisposable
    {
        public bool IsHit() => true;

        // 与桌面共享动作的 using 兼容。安卓端返回前已释放原生缓冲区，这里仅保留托管字符串。
        public void Dispose() { }
    }
    public interface IMaaContext
    {
        object Tasker => this;
        nint TaskerId => throw new NotSupportedException();
        bool OverridePipeline(string patch) => throw new NotSupportedException();
        IReadOnlyCollection<string> AllowedSwords() => throw new NotSupportedException();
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
        public sealed record RecognitionResult(string Text, List<int> Box, double Score = 0);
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
            var query = new MFAAvalonia.Extensions.MaaExtensions.RecognitionQuery
            {
                Best = new() { Text = text },
                Filtered = document.RootElement.TryGetProperty("filtered", out var filtered) && filtered.ValueKind == JsonValueKind.Array
                    ? filtered.EnumerateArray().Select(item => new MFAAvalonia.Extensions.MaaExtensions.RecognitionText
                    { Text = item.TryGetProperty("text", out var value) ? value.GetString() ?? "" : "" }).ToList() : null
            };
            if (document.RootElement.TryGetProperty("all", out var all) && all.ValueKind == JsonValueKind.Array)
                foreach (var item in all.EnumerateArray())
                    if (item.TryGetProperty("text", out var label) && item.TryGetProperty("box", out var box) &&
                        box.ValueKind == JsonValueKind.Array && box.GetArrayLength() == 4)
                        query.All.Add(new(label.GetString() ?? "", box.EnumerateArray().Select(x => x.GetInt32()).ToList(),
                            item.TryGetProperty("score", out var score) ? score.GetDouble() : 0));
            return (T)(object)query;
        }
        public static string SerializeObject(IEnumerable<string> values)
            => "[" + string.Join(",", values.Select(value => "\"" + JsonEncodedText.Encode(value) + "\"")) + "]";
    }
    public class JsonException(string message) : Exception(message);
}
