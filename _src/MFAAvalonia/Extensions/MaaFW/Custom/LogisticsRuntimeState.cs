namespace MFAAvalonia.Extensions.MaaFW.Custom;

/// <summary>每个实例每次运行独立持有的后勤状态；替换对象后旧动作只能访问旧状态。</summary>
public sealed class LogisticsRuntimeState
{
    public ExpeditionTimerRecognition Timer { get; } = new();
    public ExpeditionReturnTracker Returns { get; } = new();
    public SmartWaitTracker Wait { get; } = new();
    public ExpeditionBatchState Batch { get; } = new();
    public int ConsecutiveUnrecognized { get; set; }
}
