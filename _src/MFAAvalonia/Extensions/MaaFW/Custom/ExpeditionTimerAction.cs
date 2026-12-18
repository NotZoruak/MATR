using MaaFramework.Binding;
using MaaFramework.Binding.Custom;
using MFAAvalonia.Extensions.MaaFW;
using MFAAvalonia.Helper;
using System;

namespace MFAAvalonia.Extensions.MaaFW.Custom;

/// <summary>
/// 后勤后台计时器动作：记录倒计时起点，供 ExpeditionTimerRecognition 检查。
/// 使用 OCR 读取远征和已启用内番的最早完成时间。
/// </summary>
public class ExpeditionTimerAction : IMaaCustomAction
{
    public string Name { get; set; } = nameof(ExpeditionTimerAction);

    public bool Run<T>(T context, in RunArgs args, in RunResults results) where T : IMaaContext
    {
        try
        {
            ActionParamHelper.ThrowIfStopping(context);

            var state = MaaProcessor.ResolveByTasker(context.Tasker)?.LogisticsState;
            if (state == null)
                LoggerHelper.Warning("[后勤计时] 无法定位执行实例，跳过计时状态读写");
            var json = ActionParamHelper.Parse(args.ActionParam);
            int configuredInterval = (int?)json["interval"] ?? 600;
            int intervalSeconds = configuredInterval;

            try
            {
                var scan = ExpeditionTimeTracker.ScanAndStoreResult(context, state);
                if (scan.EarliestSeconds.HasValue || scan.IsRecognized)
                {
                    if (state != null)
                        state.ConsecutiveUnrecognized = 0;
                }
                var earliest = scan.EarliestSeconds;
                if (earliest.HasValue)
                {
                    intervalSeconds = GetEffectiveIntervalSeconds(earliest, configuredInterval);
                    if (earliest.Value == 0)
                    {
                        state?.Returns.Reset();
                        LoggerHelper.Info($"[后勤计时] 最早目标已到期，按刷新间隔等待 {intervalSeconds}s");
                    }
                    else
                    {
                        LoggerHelper.Info($"[后勤计时] 最早目标完成 {earliest.Value}s, 实际等待 {intervalSeconds}s");
                    }
                }
                else if (scan.IsRecognized)
                {
                    intervalSeconds = configuredInterval;
                    LoggerHelper.Info($"[后勤计时] 已识别全部后勤状态且无进行中目标，按刷新间隔等待 {intervalSeconds}s");
                }
                else if (state == null || ++state.ConsecutiveUnrecognized >= 3)
                {
                    // 连续复查仍识别不到时回退刷新间隔，
                    // 避免 10 秒复查死循环卡住任务。
                    intervalSeconds = configuredInterval;
                    LoggerHelper.Info($"[后勤计时] 连续 {state?.ConsecutiveUnrecognized ?? 0} 次未识别到有效完成时间，按刷新间隔等待 {intervalSeconds}s");
                }
                else
                {
                    intervalSeconds = 10;
                    LoggerHelper.Info("[后勤计时] 未识别到有效完成时间，10秒后复查");
                }
            }
            catch (Exception ex)
            {
                LoggerHelper.Warning($"[后勤计时] 智能 OCR 失败，回退固定间隔 {configuredInterval}秒: {ex.Message}");
            }

            // 完成扫描后关闭队伍状态面板，再返回出阵任务。
            try { context.ClickWithProgress(ExpeditionTimeTracker.ClosePanelX, ExpeditionTimeTracker.ClosePanelY); }
            catch (Exception ex) { LoggerHelper.Warning($"[后勤计时] 关闭面板失败: {ex.Message}"); }

            state?.Timer.StartTimer(intervalSeconds);
            var display = intervalSeconds >= 60
                ? $"{intervalSeconds / 60}分{intervalSeconds % 60}s"
                : $"{intervalSeconds}s";
            var fileMessage = $"[后勤计时] 倒计时开始：{display}";
            var guiMessage = $"[后勤计时] {display}";
            // 文件日志保留词表格式，供工作记录解析器识别。
            LoggerHelper.Info(fileMessage);
            try { ActionParamHelper.ResolveOwnerProcessor(context)?.AddLog(guiMessage); } catch { }

            return true;
        }
        catch (MaaStopException)
        {
            return false;
        }
        catch (Exception e)
        {
            LoggerHelper.Error($"[后勤计时] 错误: {e.Message}");
            return false;
        }
    }

    /// <summary>计算调度等待间隔；已到期或无目标时回退到配置间隔，避免零秒空转。</summary>
    public static int GetEffectiveIntervalSeconds(int? earliestSeconds, int configuredInterval)
        => earliestSeconds is > 0 ? Math.Min(earliestSeconds.Value, configuredInterval) : configuredInterval;
}
