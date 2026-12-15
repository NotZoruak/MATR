using MaaFramework.Binding;
using MaaFramework.Binding.Custom;

namespace MFAAvalonia.Extensions.MaaFW.Custom;

/// <summary>仅在当前截图需要换队长或重新排序时命中。</summary>
public sealed class DragCaptainRecognition : IMaaCustomRecognition
{
    public string Name { get; set; } = nameof(DragCaptainRecognition);

    public bool Analyze<T>(T context, in AnalyzeArgs args, in AnalyzeResults results) where T : IMaaContext
    {
        ActionParamHelper.ThrowIfStopping(context);
        var skip = DragCaptainAction.ParseSkipPositions(args.RecognitionParam);
        var param = ActionParamHelper.Parse(args.RecognitionParam);
        var sort = bool.TryParse(param["sort_by_fatigue"]?.ToString(), out var enabled) && enabled;
        var state = DragCaptainAction.ReadFatigueState(context, skip, args.Image, sort);
        return DragCaptainAction.NeedsAdjustment(state.Positions, state.Values, skip.Contains(0) ? 1 : 0, sort);
    }
}
