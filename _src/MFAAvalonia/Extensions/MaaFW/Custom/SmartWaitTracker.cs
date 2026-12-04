using System;

namespace MFAAvalonia.Extensions.MaaFW.Custom;

/// <summary>
/// 智能等待窗口追踪器：SmartWaitAction 记录等待窗口，供 MATR 层无响应检测排除合法静默。
/// </summary>
public sealed class SmartWaitTracker
{
    private readonly object _stateLock = new();

    private DateTime? _waitEndsAt;

    /// <summary>设置等待窗口（等待开始）</summary>
    public void BeginWait(DateTime endTime)
    {
        lock (_stateLock)
        {
            _waitEndsAt = endTime;
        }
    }

    /// <summary>清除等待窗口（等待结束/任务停止）</summary>
    public void Clear()
    {
        lock (_stateLock)
        {
            _waitEndsAt = null;
        }
    }

    /// <summary>是否正处于智能等待窗口内</summary>
    public bool IsInWaitWindow()
    {
        lock (_stateLock)
        {
            return _waitEndsAt != null && DateTime.Now < _waitEndsAt.Value;
        }
    }
}
