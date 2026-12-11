using MaaFramework.Binding;
using MaaFramework.Binding.Buffers;
using MaaFramework.Binding.Custom;
using MFAAvalonia.Extensions.MaaFW;
using MFAAvalonia.Helper;
using System;
using System.Collections.Generic;
using System.Linq;

namespace MFAAvalonia.Extensions.MaaFW.Custom;

/// <summary>
/// 队内拖拽换队长，支持按疲劳值升序重排全队。
/// </summary>
public class DragCaptainAction : IMaaCustomAction
{
    public string Name { get; set; } = nameof(DragCaptainAction);

    /// <summary>六个位置的疲劳值 OCR ROI [x, y, w, h]</summary>
    private static readonly int[][] FatigueRois =
    [
        [340, 187, 80, 22], // 位置一（队长槽）
        [340, 282, 80, 22], // 位置二
        [340, 376, 80, 22], // 位置三
        [340, 471, 80, 22], // 位置四
        [340, 565, 80, 22], // 位置五
        [340, 660, 80, 22], // 位置六
    ];

    /// <summary>六个位置的拖拽点击坐标 [x, y]</summary>
    private static readonly int[][] DragPoints =
    [
        [477, 163], // 位置一（队长槽）
        [477, 258], // 位置二
        [477, 353], // 位置三
        [477, 447], // 位置四
        [477, 542], // 位置五
        [477, 637], // 位置六
    ];

    public bool Run<T>(T context, in RunArgs args, in RunResults results) where T : IMaaContext
    {
        try
        {
            ActionParamHelper.ThrowIfStopping(context);
            // 读取当前任务注入的跳过位置配置
            var skipPositions = ParseSkipPositions(args.ActionParam);
            var actionParam = ActionParamHelper.Parse(args.ActionParam ?? string.Empty);
            var sortByFatigue = bool.TryParse(actionParam["sort_by_fatigue"]?.ToString(), out var enabled) && enabled;

            if (sortByFatigue)
            {
                var sorted = SortTeamByFatigue(context, skipPositions);
                if (!sorted)
                    StopAfterSortFailure(context);
                return sorted;
            }

            // OCR 六个位置的疲劳值，空槽位标记为不可用
            var fatigueValues = new int?[6];
            using var image = context.GetImage();
            for (int i = 0; i < 6; i++)
            {
                if (skipPositions.Contains(i)) continue; // 跳过位置不 OCR
                var roi = FatigueRois[i];
                var text = image != null ? context.GetText(roi[0], roi[1], roi[2], roi[3], image) : null;
                LoggerHelper.Info($"[DragCaptain] 位置{i+1} OCR原始: '{text}'");
                if (text != null)
                {
                    fatigueValues[i] = FatigueRecognitionHelper.ParseFatigueValue(text);
                }
                // 空槽位或 OCR 失败保持 null，不参与比较
            }

            // 找可用位置中疲劳值最低的
            int bestPos = -1;
            int bestVal = int.MaxValue;
            for (int i = 0; i < 6; i++)
            {
                if (!fatigueValues[i].HasValue) continue;
                if (fatigueValues[i].Value < bestVal)
                {
                    bestVal = fatigueValues[i].Value;
                    bestPos = i;
                }
            }

            if (bestPos < 0)
            {
                LoggerHelper.Warning("[DragCaptain] 无可用位置（空槽位或 OCR 失败），跳过拖拽");
                return true;
            }

            LoggerHelper.Info($"[DragCaptain] 疲劳值: [{string.Join(",", fatigueValues)}], 最低位置: {bestPos + 1} (值={bestVal})");

            // 跳过位置一时自动跳过位置二，位置二成为新的"队长槽"
            if (skipPositions.Contains(0)) skipPositions.Add(1);
            if (bestPos == 0 || (bestPos == 1 && skipPositions.Contains(1)))
            {
                LoggerHelper.Info($"[DragCaptain] 最低疲劳在位置{bestPos + 1}，跳过拖拽");
                return true;
            }

            // 跳过位置一时自动跳过位置二，位置二成为新的"队长槽"
            if (skipPositions.Contains(0)) skipPositions.Add(1);
            int targetPos = skipPositions.Contains(0) ? 1 : 0;
            int srcX = DragPoints[bestPos][0];
            int srcY = DragPoints[bestPos][1];
            int dstX = DragPoints[targetPos][0];
            int dstY = DragPoints[targetPos][1];

            LoggerHelper.Info($"[DragCaptain] 拖拽: 位置{bestPos + 1}({srcX},{srcY}) → 位置{targetPos + 1}({dstX},{dstY})");

            // 长按 1s
            DragSword(context, srcX, srcY, dstX, dstY);

            return true;
        }
        catch (MaaStopException)
        {
            LoggerHelper.Info("[DragCaptain] 检测到手动停止");
            return false;
        }
        catch (Exception e)
        {
            LoggerHelper.Error($"[DragCaptain] 错误: {e.Message}");
            StopAfterSortFailure(context);
            return false;
        }
    }

    private static void StopAfterSortFailure(IMaaContext context)
    {
        // 仅返回失败会沿 pipeline 的错误分支再次进入重排；异步请求停止，避免阻塞动作回调。
        ActionParamHelper.ResolveOwnerProcessor(context)?.Stop(MFAAvalonia.Helper.ValueType.MFATask.MFATaskStatus.STOPPED);
        context.Tasker.Stop();
    }

    private static bool SortTeamByFatigue<T>(T context, HashSet<int> skipPositions) where T : IMaaContext
    {
        for (var attempt = 0; ; attempt++)
        {
            var state = ReadFatigueState(context, skipPositions);
            if (state == null)
            {
                LoggerHelper.Warning("[DragCaptain] 无法获取编队截图，跳过疲劳排序");
                return true;
            }

            var occupiedSlots = state.Value.Positions;
            var currentValues = state.Value.Values;

            if (occupiedSlots.Count < 2)
            {
                LoggerHelper.Info("[DragCaptain] 可排序刀剑不足两把，跳过重排");
                return true;
            }

            var swaps = FindMinimumSwaps(currentValues);
            foreach (var (leftIndex, rightIndex) in swaps)
            {
                ActionParamHelper.ThrowIfStopping(context);
                var leftPosition = occupiedSlots[leftIndex];
                var rightPosition = occupiedSlots[rightIndex];
                var leftPoint = DragPoints[leftPosition];
                var rightPoint = DragPoints[rightPosition];
                LoggerHelper.Info($"[DragCaptain] 疲劳升序交换：位置{leftPosition + 1} ↔ 位置{rightPosition + 1}");
                DragSword(context, leftPoint[0], leftPoint[1], rightPoint[0], rightPoint[1]);
                (currentValues[leftIndex], currentValues[rightIndex]) = (currentValues[rightIndex], currentValues[leftIndex]);
            }

            if (swaps.Count == 0)
                return true;

            ActionParamHelper.SleepWithStopCheck(context, 500);
            var verifiedValues = ReadFatigueValues(context, occupiedSlots);
            if (verifiedValues != null && verifiedValues.SequenceEqual(currentValues))
                return true;

            LoggerHelper.Warning($"[DragCaptain] 疲劳升序重排结果未确认，第{attempt + 1}次实际=[{(verifiedValues == null ? "无法识别" : string.Join(",", verifiedValues))}]");
            if (!SortRetryPolicy.ShouldRetry(attempt))
            {
                LoggerHelper.Warning("[DragCaptain] 疲劳升序重排重试后仍未确认，停止继续出阵");
                return false;
            }

            LoggerHelper.Info("[DragCaptain] 将重新读取当前队伍并重试疲劳升序重排");
        }
    }

    private static (List<int> Positions, List<int> Values)? ReadFatigueState<T>(T context, HashSet<int> skipPositions) where T : IMaaContext
    {
        var occupiedSlots = new List<int>();
        var fatigueValues = new List<int>();
        using var image = context.GetImage();
        if (image == null)
            return null;

        for (int i = 0; i < 6; i++)
        {
            if (skipPositions.Contains(i)) continue;

            var fatigueRoi = FatigueRois[i];
            var text = context.GetText(fatigueRoi[0], fatigueRoi[1], fatigueRoi[2], fatigueRoi[3], image);
            var normalizedText = text?.Trim().Replace(" ", string.Empty)
                .Replace('O', '0').Replace('I', '1').Replace('l', '1');
            var parsedFatigue = FatigueRecognitionHelper.ParseFatigueValue(text);
            if (parsedFatigue == null && normalizedText?.Contains("100", StringComparison.Ordinal) != true)
            {
                LoggerHelper.Info($"[DragCaptain] 位置{i + 1}未识别到疲劳上限，按空位排除");
                continue;
            }

            occupiedSlots.Add(i);
            fatigueValues.Add(parsedFatigue ?? 0);
            LoggerHelper.Info($"[DragCaptain] 位置{i + 1} 疲劳文本='{text}'，排序值={parsedFatigue ?? 0}");
        }

        return (occupiedSlots, fatigueValues);
    }

    private static List<int>? ReadFatigueValues<T>(T context, IReadOnlyList<int> positions) where T : IMaaContext
    {
        using var image = context.GetImage();
        if (image == null)
            return null;

        var values = new List<int>(positions.Count);
        foreach (var position in positions)
        {
            var roi = FatigueRois[position];
            var text = context.GetText(roi[0], roi[1], roi[2], roi[3], image);
            var value = FatigueRecognitionHelper.ParseFatigueValue(text);
            if (value == null)
                return null;
            values.Add(value.Value);
        }

        return values;
    }

    private static List<(int Left, int Right)> FindMinimumSwaps(IReadOnlyList<int> currentValues)
    {
        var start = string.Join(',', currentValues);
        var goal = string.Join(',', currentValues.OrderBy(value => value));
        var previous = new Dictionary<string, (string? State, int Left, int Right)>
        {
            [start] = (null, -1, -1)
        };
        var pending = new Queue<string>();
        pending.Enqueue(start);

        while (pending.Count > 0)
        {
            var state = pending.Dequeue();
            if (state == goal) break;

            var values = state.Split(',').Select(int.Parse).ToArray();
            for (int left = 0; left < values.Length - 1; left++)
            {
                for (int right = left + 1; right < values.Length; right++)
                {
                    if (values[left] == values[right]) continue;

                    (values[left], values[right]) = (values[right], values[left]);
                    var next = string.Join(',', values);
                    if (!previous.ContainsKey(next))
                    {
                        previous[next] = (state, left, right);
                        pending.Enqueue(next);
                    }
                    (values[left], values[right]) = (values[right], values[left]);
                }
            }
        }

        var swaps = new List<(int Left, int Right)>();
        var cursor = goal;
        while (cursor != start)
        {
            var step = previous[cursor];
            swaps.Add((step.Left, step.Right));
            cursor = step.State!;
        }
        swaps.Reverse();
        return swaps;
    }

    private static void DragSword<T>(T context, int sourceX, int sourceY, int targetX, int targetY) where T : IMaaContext
    {
        var pressed = false;
        try
        {
            foreach (var gestureEvent in DragGesture.Build(sourceX, sourceY, targetX, targetY))
            {
                ActionParamHelper.ThrowIfStopping(context);
                switch (gestureEvent.Type)
                {
                    case DragGestureEventType.TouchDown:
                        pressed = true;
                        context.TouchDownWithProgress(0, gestureEvent.X, gestureEvent.Y, 1);
                        ActionParamHelper.SleepWithStopCheck(context, 1000);
                        break;
                    case DragGestureEventType.TouchMove:
                        context.TouchMoveWithProgress(0, gestureEvent.X, gestureEvent.Y, 1);
                        ActionParamHelper.SleepWithStopCheck(context, DragGesture.MoveIntervalMilliseconds);
                        break;
                    case DragGestureEventType.TouchUp:
                        context.TouchUpWithProgress(0);
                        pressed = false;
                        break;
                }
            }
        }
        finally
        {
            if (pressed)
            {
                // 停止时常规扩展会跳过输入，必须释放已经按下的触点。
                context.Tasker.Controller.TouchUp(0).Wait();
                ActionParamHelper.ResolveOwnerProcessor(context)?.RecordCustomActionActivity();
            }
        }

        // 抬手只代表输入完成，交换动画结束前不能开始下一次长按。
        using var box = new MaaRectBuffer();
        if (!context.WaitFreezes(400, box,
                "{\"target\":[70,125,850,560],\"threshold\":0.99,\"timeout\":5000}"))
            throw new InvalidOperationException("拖拽后队伍画面未稳定，停止后续交换");
        ActionParamHelper.ThrowIfStopping(context);
    }

    /// <summary>从任务 action 参数读取跳过位置配置，返回零基索引集合。</summary>
    public static HashSet<int> ParseSkipPositions(string? actionParam)
    {
        var actionParamJson = ActionParamHelper.Parse(actionParam ?? string.Empty);
        return CaptainSettingsDecision.ParseSkipPositions(actionParamJson["skip_positions"]?.Values<string>());
    }
}

public enum DragGestureEventType
{
    TouchDown,
    TouchMove,
    TouchUp,
}

public readonly record struct DragGestureEvent(DragGestureEventType Type, int X, int Y);

public static class DragGesture
{
    public const int MoveIntervalMilliseconds = 25;

    public static IReadOnlyList<DragGestureEvent> Build(int sourceX, int sourceY, int targetX, int targetY)
    {
        const int steps = 20;
        var events = new List<DragGestureEvent> { new(DragGestureEventType.TouchDown, sourceX, sourceY) };
        for (var step = 1; step <= steps; step++)
        {
            events.Add(new(DragGestureEventType.TouchMove,
                sourceX + (int)Math.Round((targetX - sourceX) * (double)step / steps),
                sourceY + (int)Math.Round((targetY - sourceY) * (double)step / steps)));
        }
        events.Add(new(DragGestureEventType.TouchUp, 0, 0));
        return events;
    }
}

public static class SortRetryPolicy
{
    public static bool ShouldRetry(int attempt) => attempt < 1;
}
