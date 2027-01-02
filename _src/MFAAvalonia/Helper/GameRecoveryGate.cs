using System;
using System.Threading;

namespace MFAAvalonia.Helper;

/// <summary>每个实例独立仲裁恢复请求，探测期间发生过恢复的截图结果一律作废。</summary>
internal sealed class GameRecoveryGate
{
    // 奇数表示正在恢复，偶数表示空闲。释放后不复用原来的版本。
    private long _version;
    internal long Version => Interlocked.Read(ref _version);
    internal bool IsRunning => (Version & 1) != 0;

    internal IDisposable? TryEnter(long observedVersion)
    {
        if ((observedVersion & 1) != 0 ||
            Interlocked.CompareExchange(ref _version, observedVersion + 1, observedVersion) != observedVersion)
            return null;
        return new Lease(this, observedVersion + 1);
    }

    private sealed class Lease(GameRecoveryGate gate, long version) : IDisposable
    {
        public void Dispose() => Interlocked.CompareExchange(ref gate._version, version + 1, version);
    }
}
