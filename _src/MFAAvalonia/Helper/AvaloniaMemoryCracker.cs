using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MFAAvalonia.Extensions.MaaFW;

namespace MFAAvalonia.Helper;

/// <summary>
/// 定期采集进程内存指标，并按分段压力策略执行低频主动回收。
/// 正常状态下不主动调用 GC，任务状态只用于延后普通压力清理。
/// </summary>
public class AvaloniaMemoryCracker : IDisposable
{
    private const int MaxPostCleanupValleyCount = 6;
    private static readonly TimeSpan DiagnosticLogInterval = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan LeakWarningInterval = TimeSpan.FromMinutes(30);

    private readonly CancellationTokenSource _cts = new();
    private readonly MemoryCleanupPolicy _policy;
    private readonly Queue<long> _postCleanupValleys = new();
    private readonly ConcurrentDictionary<string, WeakReference<IDisposable>> _registeredDisposables = new();

    private bool _disposed;
    private Task? _monitorTask;
    private DateTimeOffset _lastDiagnosticLogAt = DateTimeOffset.MinValue;
    private DateTimeOffset _lastLeakWarningAt = DateTimeOffset.MinValue;

    public AvaloniaMemoryCracker()
        : this(MemoryCleanupThresholds.Default)
    {
    }

    internal AvaloniaMemoryCracker(MemoryCleanupThresholds thresholds)
    {
        _policy = new MemoryCleanupPolicy(thresholds);
    }

    /// <summary>
    /// 启动内存监控。
    /// </summary>
    /// <param name="intervalSeconds">基础采样间隔，压力策略可以缩短或延长该间隔。</param>
    public void Cracker(int intervalSeconds = 15)
    {
        if (_monitorTask is { IsCompleted: false })
        {
            return;
        }

        var baseInterval = TimeSpan.FromSeconds(Math.Max(5, intervalSeconds));
        _monitorTask = Task.Run(async () =>
        {
            while (!_cts.IsCancellationRequested)
            {
                try
                {
                    var now = DateTimeOffset.UtcNow;
                    var snapshot = CaptureMemorySnapshot();
                    var isTaskRunning = IsMaaTaskRunning();
                    var decision = _policy.Observe(
                        new MemoryCleanupSample(
                            snapshot.ManagedHeapBytes,
                            snapshot.WorkingSetBytes,
                            snapshot.PrivateMemoryBytes,
                            snapshot.MemoryLoadPercentage,
                            isTaskRunning),
                        now);

                    if (now - _lastDiagnosticLogAt >= DiagnosticLogInterval)
                    {
                        _lastDiagnosticLogAt = now;
                        LogSnapshot(snapshot, isTaskRunning, decision);
                    }

                    if (decision.Intensity != MemoryCleanupIntensity.None)
                    {
                        await ExecuteCleanupAsync(snapshot, isTaskRunning, decision).ConfigureAwait(false);
                    }

                    var delay = decision.NextSampleDelay > baseInterval
                        ? decision.NextSampleDelay
                        : baseInterval;
                    await Task.Delay(delay, _cts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (_cts.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    LoggerHelper.Warning($"[内存管理]内存监控异常：{ex.Message}");
                    try
                    {
                        await Task.Delay(TimeSpan.FromSeconds(30), _cts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            }
        }, _cts.Token);
    }

    private async Task ExecuteCleanupAsync(
        MemorySnapshot before,
        bool isTaskRunning,
        MemoryCleanupDecision decision)
    {
        var beforeGcCounters = CaptureGcCounters();
        var stopwatch = Stopwatch.StartNew();

        LoggerHelper.Info(
            $"[内存管理]开始清理 等级={GetPressureLabel(decision.Pressure)} " +
            $"强度={GetIntensityLabel(decision.Intensity)} 原因={decision.Reason} " +
            $"任务={(isTaskRunning ? "运行" : "空闲")} " +
            $"托管={ToMb(before.ManagedHeapBytes):F1}MB " +
            $"工作集={ToMb(before.WorkingSetBytes):F1}MB " +
            $"私有={ToMb(before.PrivateMemoryBytes):F1}MB " +
            $"GC负载={before.MemoryLoadPercentage}% {beforeGcCounters.Format()}");

        try
        {
            await Task.Run(
                () => ExecuteManagedHeapCollection(decision.Intensity),
                CancellationToken.None).ConfigureAwait(false);

            CleanupDeadReferences();

            stopwatch.Stop();
            var after = CaptureMemorySnapshot();
            var afterGcCounters = CaptureGcCounters();
            RecordPostCleanupValley(after);

            LoggerHelper.Info(
                $"[内存管理]清理完成 耗时={stopwatch.ElapsedMilliseconds}ms " +
                $"托管变化={ToSignedMb(before.ManagedHeapBytes, after.ManagedHeapBytes):F1}MB " +
                $"工作集变化={ToSignedMb(before.WorkingSetBytes, after.WorkingSetBytes):F1}MB " +
                $"私有变化={ToSignedMb(before.PrivateMemoryBytes, after.PrivateMemoryBytes):F1}MB " +
                $"GC增量={beforeGcCounters.DeltaTo(afterGcCounters)}");
        }
        catch (Exception ex)
        {
            stopwatch.Stop();
            LoggerHelper.Warning($"[内存管理]清理失败 耗时={stopwatch.ElapsedMilliseconds}ms：{ex.Message}");
        }
    }

    private static void ExecuteManagedHeapCollection(MemoryCleanupIntensity intensity)
    {
        GC.Collect(
            GC.MaxGeneration,
            GCCollectionMode.Forced,
            blocking: true,
            compacting: false);

        if (intensity < MemoryCleanupIntensity.ManagedHeapAndFinalizers)
        {
            return;
        }

        GC.WaitForPendingFinalizers();
        GC.Collect(
            GC.MaxGeneration,
            GCCollectionMode.Forced,
            blocking: true,
            compacting: false);
    }

    private void LogSnapshot(
        MemorySnapshot snapshot,
        bool isTaskRunning,
        MemoryCleanupDecision decision)
    {
        LoggerHelper.Info(
            $"[内存管理]采样 等级={GetPressureLabel(decision.Pressure)} " +
            $"趋势={decision.Reason} 任务={(isTaskRunning ? "运行" : "空闲")} " +
            $"托管={ToMb(snapshot.ManagedHeapBytes):F1}MB " +
            $"堆={ToMb(snapshot.HeapSizeBytes):F1}MB " +
            $"碎片={ToMb(snapshot.FragmentedBytes):F1}MB " +
            $"工作集={ToMb(snapshot.WorkingSetBytes):F1}MB " +
            $"私有={ToMb(snapshot.PrivateMemoryBytes):F1}MB " +
            $"GC负载={snapshot.MemoryLoadPercentage}% " +
            $"负载量={ToMb(snapshot.MemoryLoadBytes):F1}MB " +
            $"负载阈值={ToMb(snapshot.HighMemoryLoadThresholdBytes):F1}MB " +
            $"GC已提交={ToMb(snapshot.CommittedBytes):F1}MB " +
            (snapshot.HandleCount is { } count ? $"句柄={count} " : string.Empty) +
            $"固定对象={snapshot.PinnedObjectsCount} " +
            $"{snapshot.GcCounters.Format()}");
    }

    private void RecordPostCleanupValley(MemorySnapshot after)
    {
        _postCleanupValleys.Enqueue(after.ManagedHeapBytes);
        while (_postCleanupValleys.Count > MaxPostCleanupValleyCount)
        {
            _postCleanupValleys.Dequeue();
        }

        if (_postCleanupValleys.Count < 4)
        {
            return;
        }

        var first = _postCleanupValleys.First();
        var last = _postCleanupValleys.Last();
        var growthThreshold = first + Math.Max(64L * 1024 * 1024, first / 10);
        var now = DateTimeOffset.UtcNow;
        if (last <= growthThreshold || now - _lastLeakWarningAt < LeakWarningInterval)
        {
            return;
        }

        _lastLeakWarningAt = now;
        LoggerHelper.Warning(
            $"[内存管理]完整清理后的托管堆谷值持续抬升：" +
            $"{ToMb(first):F1}MB -> {ToMb(last):F1}MB。" +
            "请检查截图、Bitmap、MaaImageBuffer 或长生命周期引用。");
    }

    private static MemorySnapshot CaptureMemorySnapshot()
    {
        var gcMemoryInfo = GC.GetGCMemoryInfo();
        var managedHeapBytes = GC.GetTotalMemory(forceFullCollection: false);
        var memoryLoadPercentage = gcMemoryInfo.HighMemoryLoadThresholdBytes > 0
            ? (int)Math.Clamp(
                gcMemoryInfo.MemoryLoadBytes * 100.0 / gcMemoryInfo.HighMemoryLoadThresholdBytes,
                0,
                100)
            : 0;

        using var process = Process.GetCurrentProcess();
        return new MemorySnapshot(
            ManagedHeapBytes: managedHeapBytes,
            HeapSizeBytes: gcMemoryInfo.HeapSizeBytes,
            FragmentedBytes: gcMemoryInfo.FragmentedBytes,
            WorkingSetBytes: process.WorkingSet64,
            PrivateMemoryBytes: process.PrivateMemorySize64,
            MemoryLoadBytes: gcMemoryInfo.MemoryLoadBytes,
            HighMemoryLoadThresholdBytes: gcMemoryInfo.HighMemoryLoadThresholdBytes,
            MemoryLoadPercentage: memoryLoadPercentage,
            CommittedBytes: gcMemoryInfo.TotalCommittedBytes,
            HandleCount: OperatingSystem.IsWindows() ? process.HandleCount : null,
            PinnedObjectsCount: gcMemoryInfo.PinnedObjectsCount,
            GcCounters: CaptureGcCounters());
    }

    private static GcCounters CaptureGcCounters()
    {
        return new GcCounters(
            Generation0: GC.CollectionCount(0),
            Generation1: GC.CollectionCount(1),
            Generation2: GC.CollectionCount(2));
    }

    private static bool IsMaaTaskRunning()
    {
        try
        {
            return MaaProcessor.Processors.Any(processor => processor.IsTaskRunActive);
        }
        catch
        {
            // 无法确认任务状态时按运行中处理，避免普通压力清理打断任务。
            return true;
        }
    }

    private static string GetPressureLabel(MemoryPressureLevel pressure)
    {
        return pressure switch
        {
            MemoryPressureLevel.Elevated => "提升",
            MemoryPressureLevel.High => "高压",
            MemoryPressureLevel.Critical => "临界",
            _ => "正常"
        };
    }

    private static string GetIntensityLabel(MemoryCleanupIntensity intensity)
    {
        return intensity switch
        {
            MemoryCleanupIntensity.ManagedHeap => "托管堆",
            MemoryCleanupIntensity.ManagedHeapAndFinalizers => "托管堆并等待终结器",
            _ => "无"
        };
    }

    private static double ToMb(long bytes)
    {
        return bytes / 1024.0 / 1024.0;
    }

    private static double ToSignedMb(long before, long after)
    {
        return (after - before) / 1024.0 / 1024.0;
    }

    /// <summary>
    /// 注册一个可释放资源，在清理时检查并移除已失效的弱引用。
    /// </summary>
    public void RegisterDisposable(string key, IDisposable disposable)
    {
        if (string.IsNullOrEmpty(key) || disposable == null)
        {
            return;
        }

        _registeredDisposables[key] = new WeakReference<IDisposable>(disposable);
    }

    /// <summary>
    /// 取消注册一个可释放的资源。
    /// </summary>
    public void UnregisterDisposable(string key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return;
        }

        _registeredDisposables.TryRemove(key, out _);
    }

    /// <summary>
    /// 强制释放指定的已注册资源。
    /// </summary>
    public bool ForceDisposeResource(string key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return false;
        }

        if (_registeredDisposables.TryRemove(key, out var weakRef)
            && weakRef.TryGetTarget(out var disposable))
        {
            try
            {
                disposable.Dispose();
                LoggerHelper.Info($"[内存管理]已强制释放资源：{key}");
                return true;
            }
            catch (Exception ex)
            {
                LoggerHelper.Warning($"[内存管理]释放资源 {key} 时发生异常：{ex.Message}");
            }
        }

        return false;
    }

    /// <summary>
    /// 强制释放所有已注册的资源。
    /// </summary>
    public void ForceDisposeAllResources()
    {
        var keys = _registeredDisposables.Keys.ToArray();
        var disposedCount = 0;
        var failedCount = 0;

        foreach (var key in keys)
        {
            if (!_registeredDisposables.TryRemove(key, out var weakRef)
                || !weakRef.TryGetTarget(out var disposable))
            {
                continue;
            }

            try
            {
                disposable.Dispose();
                disposedCount++;
            }
            catch (Exception ex)
            {
                failedCount++;
                LoggerHelper.Warning($"[内存管理]释放资源 {key} 时发生异常：{ex.Message}");
            }
        }

        if (disposedCount > 0 || failedCount > 0)
        {
            LoggerHelper.Info(
                $"[内存管理]强制释放资源完成：成功 {disposedCount} 个，失败 {failedCount} 个");
        }
    }

    private void CleanupDeadReferences()
    {
        var deadKeys = new List<string>();
        foreach (var item in _registeredDisposables)
        {
            if (!item.Value.TryGetTarget(out _))
            {
                deadKeys.Add(item.Key);
            }
        }

        foreach (var key in deadKeys)
        {
            _registeredDisposables.TryRemove(key, out _);
        }
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (!disposing)
        {
            return;
        }

        _cts.Cancel();
        try
        {
            _monitorTask?.Wait(TimeSpan.FromSeconds(2));
        }
        catch
        {
            // 退出阶段只等待有限时间，剩余任务由进程回收。
        }

        ForceDisposeAllResources();
        _cts.Dispose();
    }

    ~AvaloniaMemoryCracker()
    {
        Dispose(false);
    }

    private readonly record struct GcCounters(int Generation0, int Generation1, int Generation2)
    {
        public string Format()
        {
            return $"GC={Generation0}/{Generation1}/{Generation2}";
        }

        public string DeltaTo(GcCounters other)
        {
            return $"{other.Generation0 - Generation0}/" +
                   $"{other.Generation1 - Generation1}/" +
                   $"{other.Generation2 - Generation2}";
        }
    }

    private readonly record struct MemorySnapshot(
        long ManagedHeapBytes,
        long HeapSizeBytes,
        long FragmentedBytes,
        long WorkingSetBytes,
        long PrivateMemoryBytes,
        long MemoryLoadBytes,
        long HighMemoryLoadThresholdBytes,
        int MemoryLoadPercentage,
        long CommittedBytes,
        int? HandleCount,
        long PinnedObjectsCount,
        GcCounters GcCounters);
}
