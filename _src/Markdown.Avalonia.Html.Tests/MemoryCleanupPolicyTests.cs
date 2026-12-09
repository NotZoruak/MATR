using System;
using MFAAvalonia.Helper;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public sealed class MemoryCleanupPolicyTests
{
    private const long MB = 1024 * 1024;

    [Fact]
    public void 正常内存压力不触发主动清理()
    {
        var policy = new MemoryCleanupPolicy(MemoryCleanupThresholds.Default);
        var now = new DateTimeOffset(2026, 12, 9, 19, 0, 0, TimeSpan.Zero);

        var decision = policy.Observe(
            new MemoryCleanupSample(
                ManagedHeapBytes: 200 * MB,
                WorkingSetBytes: 320 * MB,
                PrivateMemoryBytes: 380 * MB,
                MemoryLoadPercentage: 35,
                IsTaskRunning: false),
            now);

        Assert.Equal(MemoryPressureLevel.Normal, decision.Pressure);
        Assert.Equal(MemoryCleanupIntensity.None, decision.Intensity);
    }

    [Fact]
    public void 提升压力需要连续三次采样才触发托管堆清理()
    {
        var policy = new MemoryCleanupPolicy(MemoryCleanupThresholds.Default);
        var now = new DateTimeOffset(2026, 12, 9, 19, 0, 0, TimeSpan.Zero);
        var sample = new MemoryCleanupSample(
            ManagedHeapBytes: 560 * MB,
            WorkingSetBytes: 620 * MB,
            PrivateMemoryBytes: 700 * MB,
            MemoryLoadPercentage: 50,
            IsTaskRunning: false);

        var first = policy.Observe(sample, now);
        var second = policy.Observe(sample, now.AddSeconds(15));
        var third = policy.Observe(sample, now.AddSeconds(30));

        Assert.Equal(MemoryCleanupIntensity.None, first.Intensity);
        Assert.Equal(MemoryCleanupIntensity.None, second.Intensity);
        Assert.Equal(MemoryPressureLevel.Elevated, third.Pressure);
        Assert.Equal(MemoryCleanupIntensity.ManagedHeap, third.Intensity);
    }

    [Fact]
    public void 任务运行期间延后提升压力清理并在空闲后执行()
    {
        var policy = new MemoryCleanupPolicy(MemoryCleanupThresholds.Default);
        var now = new DateTimeOffset(2026, 12, 9, 19, 0, 0, TimeSpan.Zero);
        var runningSample = new MemoryCleanupSample(
            ManagedHeapBytes: 560 * MB,
            WorkingSetBytes: 620 * MB,
            PrivateMemoryBytes: 700 * MB,
            MemoryLoadPercentage: 50,
            IsTaskRunning: true);

        var first = policy.Observe(runningSample, now);
        var second = policy.Observe(runningSample, now.AddSeconds(15));
        var third = policy.Observe(runningSample, now.AddSeconds(30));
        var idle = policy.Observe(runningSample with { IsTaskRunning = false }, now.AddSeconds(45));

        Assert.Equal(MemoryCleanupIntensity.None, first.Intensity);
        Assert.Equal(MemoryCleanupIntensity.None, second.Intensity);
        Assert.Equal(MemoryCleanupIntensity.None, third.Intensity);
        Assert.Equal(MemoryCleanupIntensity.ManagedHeap, idle.Intensity);
    }

    [Fact]
    public void 高压力连续两次后即使任务运行也执行托管堆清理()
    {
        var policy = new MemoryCleanupPolicy(MemoryCleanupThresholds.Default);
        var now = new DateTimeOffset(2026, 12, 9, 19, 0, 0, TimeSpan.Zero);
        var sample = new MemoryCleanupSample(
            ManagedHeapBytes: 800 * MB,
            WorkingSetBytes: 900 * MB,
            PrivateMemoryBytes: 1000 * MB,
            MemoryLoadPercentage: 60,
            IsTaskRunning: true);

        var first = policy.Observe(sample, now);
        var second = policy.Observe(sample, now.AddSeconds(15));

        Assert.Equal(MemoryPressureLevel.High, first.Pressure);
        Assert.Equal(MemoryCleanupIntensity.None, first.Intensity);
        Assert.Equal(MemoryPressureLevel.High, second.Pressure);
        Assert.Equal(MemoryCleanupIntensity.ManagedHeap, second.Intensity);
    }

    [Fact]
    public void 清理后冷却期内不重复清理且冷却结束后重新布防()
    {
        var policy = new MemoryCleanupPolicy(MemoryCleanupThresholds.Default);
        var start = new DateTimeOffset(2026, 12, 9, 19, 0, 0, TimeSpan.Zero);
        var sample = new MemoryCleanupSample(
            ManagedHeapBytes: 800 * MB,
            WorkingSetBytes: 900 * MB,
            PrivateMemoryBytes: 1000 * MB,
            MemoryLoadPercentage: 60,
            IsTaskRunning: true);

        policy.Observe(sample, start);
        var triggered = policy.Observe(sample, start.AddSeconds(15));
        var duringCooldown = policy.Observe(sample, start.AddMinutes(2));
        var afterCooldownFirst = policy.Observe(sample, start.AddMinutes(11));
        var afterCooldownSecond = policy.Observe(sample, start.AddMinutes(11).AddSeconds(15));

        Assert.Equal(MemoryCleanupIntensity.ManagedHeap, triggered.Intensity);
        Assert.Equal(MemoryCleanupIntensity.None, duringCooldown.Intensity);
        Assert.Equal(MemoryCleanupIntensity.None, afterCooldownFirst.Intensity);
        Assert.Equal(MemoryCleanupIntensity.ManagedHeap, afterCooldownSecond.Intensity);
    }

    [Fact]
    public void 采样间隔中断时重新计算连续提升压力()
    {
        var policy = new MemoryCleanupPolicy(MemoryCleanupThresholds.Default);
        var now = new DateTimeOffset(2026, 12, 9, 19, 0, 0, TimeSpan.Zero);
        var elevatedSample = new MemoryCleanupSample(
            ManagedHeapBytes: 560 * MB,
            WorkingSetBytes: 620 * MB,
            PrivateMemoryBytes: 1000 * MB,
            MemoryLoadPercentage: 50,
            IsTaskRunning: false);

        var first = policy.Observe(elevatedSample, now);
        var afterGap = policy.Observe(elevatedSample, now.AddMinutes(10));
        var secondConsecutive = policy.Observe(elevatedSample, now.AddMinutes(10).AddSeconds(15));
        var thirdConsecutive = policy.Observe(elevatedSample, now.AddMinutes(10).AddSeconds(30));

        Assert.Equal(MemoryCleanupIntensity.None, first.Intensity);
        Assert.Equal(MemoryCleanupIntensity.None, afterGap.Intensity);
        Assert.Equal(MemoryCleanupIntensity.None, secondConsecutive.Intensity);
        Assert.Equal(MemoryCleanupIntensity.ManagedHeap, thirdConsecutive.Intensity);
    }

    [Fact]
    public void 临界压力立即执行包含终结器等待的清理()
    {
        var policy = new MemoryCleanupPolicy(MemoryCleanupThresholds.Default);
        var now = new DateTimeOffset(2026, 12, 9, 19, 0, 0, TimeSpan.Zero);
        var sample = new MemoryCleanupSample(
            ManagedHeapBytes: 1300 * MB,
            WorkingSetBytes: 1500 * MB,
            PrivateMemoryBytes: 1700 * MB,
            MemoryLoadPercentage: 80,
            IsTaskRunning: true);

        var decision = policy.Observe(sample, now);

        Assert.Equal(MemoryPressureLevel.Critical, decision.Pressure);
        Assert.Equal(MemoryCleanupIntensity.ManagedHeapAndFinalizers, decision.Intensity);
    }
}
