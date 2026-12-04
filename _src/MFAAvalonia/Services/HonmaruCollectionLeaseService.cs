using System;
using System.Collections.Concurrent;
using System.Threading;

namespace MFAAvalonia.Services;

/// <summary>同一本丸同类采集只允许一个执行者。</summary>
public static class HonmaruCollectionLeaseService
{
    private static readonly ConcurrentDictionary<(string, string), byte> Active = new();

    private static readonly ConcurrentDictionary<string, byte> ActiveInstances = new();

    public static bool IsInstanceBusy(string instanceId) => ActiveInstances.ContainsKey(instanceId);

    /// <summary>插件读取期间也固定实例绑定，结束或异常时释放。</summary>
    public static IDisposable? TryAcquireInstance(string instanceId) =>
        ActiveInstances.TryAdd(instanceId, 0) ? new InstanceLease(instanceId) : null;

    private sealed class InstanceLease(string instanceId) : IDisposable
    {
        private int _disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                ActiveInstances.TryRemove(instanceId, out _);
        }
    }

    public static IDisposable? TryAcquire(string honmaruId, string kind)
    {
        var key = (honmaruId, kind);
        return Active.TryAdd(key, 0) ? new Lease(key) : null;
    }

    private sealed class Lease((string, string) key) : IDisposable
    {
        private int _disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                Active.TryRemove(key, out _);
        }
    }
}
