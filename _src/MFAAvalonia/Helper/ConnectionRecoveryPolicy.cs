using System;

namespace MFAAvalonia.Helper;

/// <summary>
/// 控制严格多开匹配的有限等待时间。
/// 等待窗口结束后允许回退到已保存设备，避免持续使用空 ADB 目标重试。
/// </summary>
internal sealed class StrictLaunchTargetGate
{
    private readonly TimeSpan _fallbackDelay;
    private DateTimeOffset? _firstMissAt;
    private bool _fallbackActivated;

    public bool FallbackActivated => _fallbackActivated;

    public StrictLaunchTargetGate(TimeSpan fallbackDelay)
    {
        if (fallbackDelay < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(fallbackDelay));
        }

        _fallbackDelay = fallbackDelay;
    }

    /// <summary>
    /// 返回是否应继续等待严格目标。
    /// 已匹配时立即复位；等待超时后保持回退状态，直到目标重新匹配或显式复位。
    /// </summary>
    public bool ShouldWaitForPreferredTarget(bool preferredTargetMatched, DateTimeOffset now)
    {
        if (preferredTargetMatched)
        {
            Reset();
            return false;
        }

        _firstMissAt ??= now;
        if (_fallbackActivated)
        {
            return false;
        }

        if (now - _firstMissAt.Value >= _fallbackDelay)
        {
            _fallbackActivated = true;
            return false;
        }

        return true;
    }

    public void Reset()
    {
        _firstMissAt = null;
        _fallbackActivated = false;
    }
}

/// <summary>
/// 在创建 ADB 控制器前校验必要目标信息。
/// </summary>
internal static class AdbControllerTargetValidator
{
    public static bool IsReady(string? adbPath, string? adbSerial, out string reason)
    {
        if (string.IsNullOrWhiteSpace(adbPath))
        {
            reason = "ADB 路径为空，无法创建控制器";
            return false;
        }

        if (string.IsNullOrWhiteSpace(adbSerial))
        {
            reason = "ADB 序列号为空，无法创建控制器";
            return false;
        }

        reason = string.Empty;
        return true;
    }
}
