namespace SkiaSharp;

// 共享剪影服务只需要无滤镜的位图裁剪缩放；解码由 MaaFW 提供，避免额外原生库。
public readonly record struct SKColor(byte Red, byte Green, byte Blue, byte Alpha = 255);
public readonly record struct SKRect(float Left, float Top, float Right, float Bottom);
public static class PortableImageCodec
{
    public static Func<byte[], SKBitmap?>? Decode { get; set; }
}
public sealed class SKBitmap(int width, int height) : IDisposable
{
    public int Width => width;
    public int Height => height;
    private readonly SKColor[] _pixels = new SKColor[checked(width * height)];
    public SKColor GetPixel(int x, int y) => _pixels[y * width + x];
    public void SetPixel(int x, int y, SKColor color) => _pixels[y * width + x] = color;
    public static SKBitmap? Decode(string path) => PortableImageCodec.Decode?.Invoke(File.ReadAllBytes(path));
    public static SKBitmap? Decode(Stream stream)
    {
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, true);
        if (!reader.ReadBytes(8).AsSpan().SequenceEqual("MATRBGRA"u8)) return null;
        var w = reader.ReadInt32();
        var h = reader.ReadInt32();
        if (w <= 0 || h <= 0 || w > 4096 || h > 4096) return null;
        var bitmap = new SKBitmap(w, h);
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var b = reader.ReadByte();
                var g = reader.ReadByte();
                var r = reader.ReadByte();
                var a = reader.ReadByte();
                bitmap.SetPixel(x, y, new(r, g, b, a));
            }
        return bitmap;
    }
    public void Dispose() { }
}
public sealed class SKCanvas(SKBitmap target) : IDisposable
{
    public void DrawBitmap(SKBitmap source, SKRect destination) => DrawBitmap(source, new(0, 0, source.Width, source.Height), destination);
    public void DrawBitmap(SKBitmap source, SKRect region, SKRect destination)
    {
        for (var y = Math.Max(0, (int)destination.Top); y < Math.Min(target.Height, (int)destination.Bottom); y++)
            for (var x = Math.Max(0, (int)destination.Left); x < Math.Min(target.Width, (int)destination.Right); x++)
            {
                var sx = (int)Math.Floor(region.Left + (x + 0.5 - destination.Left) * (region.Right - region.Left) / (destination.Right - destination.Left));
                var sy = (int)Math.Floor(region.Top + (y + 0.5 - destination.Top) * (region.Bottom - region.Top) / (destination.Bottom - destination.Top));
                if (sx >= 0 && sx < source.Width && sy >= 0 && sy < source.Height)
                    target.SetPixel(x, y, source.GetPixel(sx, sy));
            }
    }
    public void Dispose() { }
}
