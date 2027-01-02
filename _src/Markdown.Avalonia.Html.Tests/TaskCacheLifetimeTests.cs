using System.IO;
using System.Threading;
using System.Threading.Tasks;
using MaaFramework.Binding;
using MaaFramework.Binding.Buffers;
using MFAAvalonia.Extensions;
using MFAAvalonia.Extensions.MaaFW;
using SkiaSharp;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class TaskCacheLifetimeTests
{
    [Fact]
    public void 文字日志不取图且图片占位符按需读取()
    {
        var reads = 0;
        MaaImageBuffer? Read()
        {
            reads++;
            return null;
        }

        Assert.Equal("任务完成", FocusHandler.ReplacePlaceholders("任务完成", null, Read));
        Assert.Equal(0, reads);
        Assert.Equal("{image}", FocusHandler.ReplacePlaceholders("{image}", null, Read));
        Assert.Equal(1, reads);
    }

    [Fact]
    public async Task 位图转换不接管原图且释放原图后仍可使用位图()
    {
        await ExtensionUiTests.Session.Dispatch(() =>
        {
            using var source = new SKBitmap(8, 4);
            source.Erase(SKColors.Blue);
            using var png = source.Encode(SKEncodedImageFormat.Png, 100);
            using var image = new MaaImageBuffer();
            Assert.True(image.TrySetEncodedData(png.ToArray()));
            using var bitmap = image.ToBitmap();
            Assert.NotNull(bitmap);
            Assert.False(image.IsInvalid);
            image.Dispose();
            using var output = new MemoryStream();
            bitmap.Save(output);
            Assert.True(output.Length > 0);
        }, CancellationToken.None);
    }

    [Fact]
    public void 只清理最后完成的任务且后续仍可执行()
    {
        var path = Path.GetTempFileName();
        try
        {
            // 无需控制器和游戏输入，只执行空操作。
            File.WriteAllText(path, """{"CacheProbe":{"pre_delay":0,"post_delay":0}}""");
            using var resource = new MaaResource();
            Assert.Equal(MaaJobStatus.Succeeded, resource.AppendPipeline(path).Wait());
            using var tasker = new MaaTasker(MaaController.Null, resource, DisposeOptions.None);
            var first = tasker.AppendTask("CacheProbe");
            Assert.Equal(MaaJobStatus.Succeeded, first.Wait());
            var second = tasker.AppendTask("CacheProbe");
            Assert.Equal(MaaJobStatus.Succeeded, second.Wait());

            tasker.ClearCompletedTaskCache(first);
            Assert.True(tasker.GetTaskDetail(second.Id, out _, out _, out var status));
            Assert.Equal(MaaJobStatus.Succeeded, status);
            tasker.ClearCompletedTaskCache(second);
            Assert.False(tasker.GetTaskDetail(first.Id, out _, out _, out _));
            Assert.False(tasker.GetTaskDetail(second.Id, out _, out _, out _));
            Assert.Equal(MaaJobStatus.Succeeded, tasker.AppendTask("CacheProbe").Wait());
        }
        finally
        {
            File.Delete(path);
        }
    }
}
