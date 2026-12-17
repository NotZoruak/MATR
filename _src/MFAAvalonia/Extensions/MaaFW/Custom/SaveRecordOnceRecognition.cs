using MaaFramework.Binding;
using MaaFramework.Binding.Custom;
using MFAAvalonia.Helper;
using System;

namespace MFAAvalonia.Extensions.MaaFW.Custom;

/// <summary>
/// 保存编队闸门：十分钟内只允许保存一次。
/// 保存后流程若绕回部队选择入口，不再重复保存，避免保存—绕回循环；
/// 同一轮刷花内编队不变，跳过重复保存不影响恢复。
/// </summary>
public sealed class SaveRecordOnceRecognition : IMaaCustomRecognition
{
    private static DateTime _lastSaveUtc = DateTime.MinValue;
    private static readonly object Lock = new();

    public string Name { get; set; } = nameof(SaveRecordOnceRecognition);

    public bool Analyze<T>(T context, in AnalyzeArgs args, in AnalyzeResults results) where T : IMaaContext
    {
        lock (Lock)
        {
            if (DateTime.UtcNow - _lastSaveUtc < TimeSpan.FromMinutes(10))
            {
                LoggerHelper.Info("[保存编队] 本轮已保存过，跳过重复保存");
                return false;
            }
            _lastSaveUtc = DateTime.UtcNow;
            return true;
        }
    }
}
