using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MFAAvalonia.Helper;

/// <summary>后台清理框架历史日志和调试截图，活动文件始终保留。</summary>
public static class DebugLogMaintenance
{
    public sealed record CleanupResult(int DeletedFiles, long ReleasedBytes, long RemainingBytes, int FailedFiles);
    public static SemaphoreSlim FileGate { get; } = new(1, 1);
    private static readonly SemaphoreSlim Requests = new(0, 1);
    private static CancellationTokenSource? _cancellation;
    private static Task? _worker;

    public static void Start()
    {
        if (_worker is { IsCompleted: false }) return;
        var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;
        _worker = Task.Run(async () =>
        {
            try
            {
                while (!cancellation.IsCancellationRequested)
                {
                    if (FileGate.Wait(0))
                    {
                        try
                        {
                            var result = Cleanup(Path.Combine(AppPaths.InstallRoot, "debug"), cancellationToken: cancellation.Token, logWarning: message => LoggerHelper.Warning(message));
                            if (result.DeletedFiles > 0 || result.FailedFiles > 0 || result.RemainingBytes > 200L * 1024 * 1024)
                                LoggerHelper.Info($"调试文件维护：删除 {result.DeletedFiles} 个，释放 {result.ReleasedBytes} 字节，剩余 {result.RemainingBytes} 字节，失败 {result.FailedFiles} 个。");
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            LoggerHelper.Warning($"调试文件维护失败：{ex.Message}");
                        }
                        finally { FileGate.Release(); }
                    }
                    await Requests.WaitAsync(TimeSpan.FromMinutes(5), cancellation.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
            finally { cancellation.Dispose(); }
        });
    }

    public static void RequestCleanup()
    {
        try { Requests.Release(); }
        catch (SemaphoreFullException) { /* 合并重复请求。 */ }
    }

    public static void Stop()
    {
        try
        {
            _cancellation?.Cancel();
            _worker?.GetAwaiter().GetResult();
        }
        catch (ObjectDisposedException) { /* 后台任务已完成退出。 */ }
    }

    public static CleanupResult Cleanup(string debugPath, int retainDays = 3,
        long highWatermark = 200L * 1024 * 1024, long lowWatermark = 150L * 1024 * 1024,
        CancellationToken cancellationToken = default, Action<string>? logWarning = null)
    {
        if (retainDays < 0 || lowWatermark < 0 || highWatermark < lowWatermark)
            throw new ArgumentOutOfRangeException(nameof(retainDays));
        if (!Directory.Exists(debugPath)) return new(0, 0, 0, 0);
        if ((File.GetAttributes(debugPath) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("调试目录不能为链接。");
        // 跳过目录链接，避免递归扫描到安装目录以外。
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
        var candidates = new List<FileInfo>();
        long total = 0, released = 0;
        int deleted = 0, failed = 0;
        foreach (var path in Directory.EnumerateFiles(debugPath, "*", options))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var file = new FileInfo(path);
                total += file.Length;
                var relative = Path.GetRelativePath(debugPath, path);
                var first = relative.Split(Path.DirectorySeparatorChar)[0];
                var image = new[] { ".png", ".jpg", ".jpeg" }.Contains(file.Extension, StringComparer.OrdinalIgnoreCase);
                if (file.DirectoryName == Path.GetFullPath(debugPath) && file.Name.StartsWith("maafw.bak.", StringComparison.Ordinal) && file.Extension == ".log"
                    || image && (first is "on_error" or "vision" or "sword_drop" || relative == file.Name))
                    candidates.Add(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed++;
                logWarning?.Invoke($"调试文件处理失败：{path}，原因={ex.Message}");
            }
        }
        var cutoff = DateTime.UtcNow.AddDays(-retainDays);
        var ordered = candidates.OrderBy(file => file.LastWriteTimeUtc).ThenBy(file => file.FullName, StringComparer.Ordinal).ToArray();
        var capacityCleanup = total > highWatermark;
        foreach (var file in ordered)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (file.LastWriteTimeUtc >= cutoff && (!capacityCleanup || total <= lowWatermark)) continue;
            try
            {
                var length = file.Length;
                File.Delete(file.FullName);
                total -= length;
                released += length;
                deleted++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed++;
                logWarning?.Invoke($"清理调试文件失败：{file.FullName}，原因={ex.Message}");
            }
        }
        return new(deleted, released, total, failed);
    }
}
