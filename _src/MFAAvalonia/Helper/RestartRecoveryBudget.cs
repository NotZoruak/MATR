using System;

namespace MFAAvalonia.Helper;

/// <summary>记录当前任务队列项内连续自动恢复的次数。</summary>
public sealed class RestartRecoveryBudget
{
    /// <summary>默认允许的连续自动恢复次数。</summary>
    public const int DefaultLimit = 3;

    private readonly object _gate = new();
    private readonly int _limit;
    private int _used;

    /// <summary>创建指定上限的恢复预算。</summary>
    public RestartRecoveryBudget(int limit)
    {
        if (limit <= 0)
            throw new ArgumentOutOfRangeException(nameof(limit), "自动恢复上限必须大于零。");

        _limit = limit;
    }

    /// <summary>当前预算上限。</summary>
    public int Limit => _limit;

    /// <summary>是否已经用完预算。</summary>
    public bool IsExhausted
    {
        get
        {
            lock (_gate)
                return _used >= _limit;
        }
    }

    /// <summary>尝试占用一次恢复预算；成功时返回累计次数，失败时返回已使用次数。</summary>
    public bool TryConsume(out int attempt)
    {
        lock (_gate)
        {
            attempt = _used;
            if (_used >= _limit)
                return false;

            attempt = ++_used;
            return true;
        }
    }

    /// <summary>任务取得有效推进后清零连续恢复次数。</summary>
    public void Reset()
    {
        lock (_gate)
            _used = 0;
    }
}
