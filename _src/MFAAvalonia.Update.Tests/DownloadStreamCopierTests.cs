using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MFAAvalonia.Helper;
using Xunit;

namespace MFAAvalonia.Update.Tests;

public class DownloadStreamCopierTests
{
    [Fact]
    public async Task 完整数据按预期长度复制并报告进度()
    {
        var payload = Encoding.UTF8.GetBytes(new string('甲', 20000));
        await using var source = new MemoryStream(payload);
        await using var destination = new MemoryStream();
        var reports = new List<long>();

        await DownloadStreamCopier.CopyAsync(
            source,
            destination,
            payload.Length,
            TimeSpan.FromSeconds(1),
            reports.Add);

        Assert.Equal(payload, destination.ToArray());
        Assert.NotEmpty(reports);
        Assert.Equal(payload.Length, reports[^1]);
    }

    [Fact]
    public async Task 实际长度小于响应长度时拒绝截断文件()
    {
        await using var source = new MemoryStream([1, 2, 3]);
        await using var destination = new MemoryStream();

        var error = await Assert.ThrowsAsync<IOException>(() =>
            DownloadStreamCopier.CopyAsync(source, destination, 5, TimeSpan.FromSeconds(1), _ => { }));

        Assert.Contains("下载文件不完整", error.Message);
    }

    [Fact]
    public async Task 空响应不得作为有效更新包()
    {
        await using var source = new MemoryStream();
        await using var destination = new MemoryStream();

        await Assert.ThrowsAsync<IOException>(() =>
            DownloadStreamCopier.CopyAsync(source, destination, null, TimeSpan.FromSeconds(1), _ => { }));
    }

    [Fact]
    public async Task 连续无数据超过空闲时间时报告超时()
    {
        await using var source = new StalledReadStream();
        await using var destination = new MemoryStream();

        await Assert.ThrowsAsync<TimeoutException>(() =>
            DownloadStreamCopier.CopyAsync(
                source,
                destination,
                null,
                TimeSpan.FromMilliseconds(80),
                _ => { }));
    }

    [Fact]
    public async Task 调用方取消时保留取消异常()
    {
        await using var source = new StalledReadStream();
        await using var destination = new MemoryStream();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            DownloadStreamCopier.CopyAsync(
                source,
                destination,
                null,
                TimeSpan.FromSeconds(1),
                _ => { },
                cancellation.Token));
    }

    private sealed class StalledReadStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return 0;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            throw new NotSupportedException();
        }

        public override void SetLength(long value)
        {
            throw new NotSupportedException();
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            throw new NotSupportedException();
        }
    }
}
