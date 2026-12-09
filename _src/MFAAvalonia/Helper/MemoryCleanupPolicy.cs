using System;

namespace MFAAvalonia.Helper;

/// <summary>
/// 内存清理强度。
/// </summary>
internal enum MemoryCleanupIntensity
{
    None,
    ManagedHeap,
    ManagedHeapAndFinalizers
}

/// <summary>
/// 内存压力等级。
/// </summary>
internal enum MemoryPressureLevel
{
    Normal,
    Elevated,
    High,
    Critical
}

/// <summary>
/// 一次内存采样。
/// </summary>
internal readonly record struct MemoryCleanupSample(
    long ManagedHeapBytes,
    long WorkingSetBytes,
    long PrivateMemoryBytes,
    int MemoryLoadPercentage,
    bool IsTaskRunning);

/// <summary>
/// 内存清理阈值。
/// </summary>
internal readonly record struct MemoryCleanupThresholds(
    long ElevatedManagedHeapBytes,
    long HighManagedHeapBytes,
    long CriticalManagedHeapBytes,
    long HighWorkingSetBytes,
    long HighPrivateMemoryBytes,
    long CriticalPrivateMemoryBytes,
    int HighMemoryLoadPercentage,
    int CriticalMemoryLoadPercentage)
{
    private const long MB = 1024 * 1024;

    public static MemoryCleanupThresholds Default { get; } = new(
        ElevatedManagedHeapBytes: 512 * MB,
        HighManagedHeapBytes: 768 * MB,
        CriticalManagedHeapBytes: 1280 * MB,
        HighWorkingSetBytes: 1024 * MB,
        HighPrivateMemoryBytes: 1280 * MB,
        CriticalPrivateMemoryBytes: 1536 * MB,
        HighMemoryLoadPercentage: 85,
        CriticalMemoryLoadPercentage: 92);
}

/// <summary>
/// 内存清理判定结果。
/// </summary>
internal readonly record struct MemoryCleanupDecision(
    MemoryPressureLevel Pressure,
    MemoryCleanupIntensity Intensity,
    string Reason,
    TimeSpan NextSampleDelay);

/// <summary>
/// 维护内存采样状态并决定是否需要执行主动清理。
/// </summary>
internal sealed class MemoryCleanupPolicy
{
    private static readonly TimeSpan MaxContinuousSampleGap = TimeSpan.FromSeconds(60);

    private readonly MemoryCleanupThresholds _thresholds;
    private int _elevatedSampleCount;
    private int _highSampleCount;
    private DateTimeOffset _cooldownUntil;
    private DateTimeOffset? _lastSampleAt;

    public MemoryCleanupPolicy(MemoryCleanupThresholds thresholds)
    {
        _thresholds = thresholds;
    }

    public MemoryCleanupDecision Observe(MemoryCleanupSample sample, DateTimeOffset now)
    {
        var pressure = ClassifyPressure(sample);

        if (now < _cooldownUntil)
        {
            _elevatedSampleCount = 0;
            _highSampleCount = 0;
            _lastSampleAt = now;
            return new MemoryCleanupDecision(
                pressure,
                MemoryCleanupIntensity.None,
                $"清理冷却中，剩余 {(int)Math.Ceiling((_cooldownUntil - now).TotalSeconds)} 秒",
                TimeSpan.FromSeconds(15));
        }

        if (_lastSampleAt is { } lastSampleAt
            && now - lastSampleAt > MaxContinuousSampleGap)
        {
            _elevatedSampleCount = 0;
            _highSampleCount = 0;
        }

        _lastSampleAt = now;

        if (pressure == MemoryPressureLevel.Critical)
        {
            _elevatedSampleCount = 0;
            _highSampleCount = 0;
            _cooldownUntil = now.AddMinutes(15);
            return new MemoryCleanupDecision(
                pressure,
                MemoryCleanupIntensity.ManagedHeapAndFinalizers,
                "内存进入临界区间",
                TimeSpan.FromSeconds(15));
        }

        if (pressure == MemoryPressureLevel.High)
        {
            _elevatedSampleCount = 0;
            _highSampleCount++;
            if (_highSampleCount >= 2)
            {
                _highSampleCount = 0;
                _cooldownUntil = now.AddMinutes(10);
                return new MemoryCleanupDecision(
                    pressure,
                    MemoryCleanupIntensity.ManagedHeap,
                    "高压连续两次确认",
                    TimeSpan.FromSeconds(15));
            }

            return new MemoryCleanupDecision(
                pressure,
                MemoryCleanupIntensity.None,
                "等待高压力连续采样确认",
                TimeSpan.FromSeconds(15));
        }

        if (pressure == MemoryPressureLevel.Elevated)
        {
            _highSampleCount = 0;
            _elevatedSampleCount++;
            if (_elevatedSampleCount >= 3)
            {
                if (sample.IsTaskRunning)
                {
                    return new MemoryCleanupDecision(
                        pressure,
                        MemoryCleanupIntensity.None,
                        "提升压力已确认，任务运行期间延后清理",
                        TimeSpan.FromSeconds(15));
                }

                _elevatedSampleCount = 0;
                _cooldownUntil = now.AddMinutes(5);
                return new MemoryCleanupDecision(
                    pressure,
                    MemoryCleanupIntensity.ManagedHeap,
                    "托管堆连续三次处于提升区间",
                    TimeSpan.FromSeconds(15));
            }
        }
        else
        {
            _elevatedSampleCount = 0;
            _highSampleCount = 0;
        }

        return new MemoryCleanupDecision(
            pressure,
            MemoryCleanupIntensity.None,
            pressure == MemoryPressureLevel.Elevated
                ? "等待提升压力连续采样确认"
                : "内存压力正常",
            pressure == MemoryPressureLevel.Elevated
                ? TimeSpan.FromSeconds(30)
                : TimeSpan.FromSeconds(15));
    }

    private MemoryPressureLevel ClassifyPressure(MemoryCleanupSample sample)
    {
        if (sample.ManagedHeapBytes >= _thresholds.CriticalManagedHeapBytes
            || sample.PrivateMemoryBytes >= _thresholds.CriticalPrivateMemoryBytes
            || sample.MemoryLoadPercentage >= _thresholds.CriticalMemoryLoadPercentage)
        {
            return MemoryPressureLevel.Critical;
        }

        if (sample.ManagedHeapBytes >= _thresholds.HighManagedHeapBytes
            || sample.WorkingSetBytes >= _thresholds.HighWorkingSetBytes
            || sample.PrivateMemoryBytes >= _thresholds.HighPrivateMemoryBytes
            || sample.MemoryLoadPercentage >= _thresholds.HighMemoryLoadPercentage)
        {
            return MemoryPressureLevel.High;
        }

        if (sample.ManagedHeapBytes >= _thresholds.ElevatedManagedHeapBytes)
        {
            return MemoryPressureLevel.Elevated;
        }

        return MemoryPressureLevel.Normal;
    }
}
