using CommunityToolkit.Mvvm.ComponentModel;
using MaaFramework.Binding;
using MFAAvalonia.Extensions.MaaFW;
using MFAAvalonia.ViewModels.Pages;
using MFAAvalonia.Views.Windows;
using Avalonia.Media;
using MFAAvalonia.Helper;
using Serilog;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace MFAAvalonia.Helper.ValueType;

public partial class MFATask : ObservableObject
{
    public enum MFATaskType
    {
        MFA,
        MAAFW
    }

    public enum MFATaskStatus
    {
        NOT_STARTED,
        STOPPING,
        STOPPED,
        SUCCEEDED,
        FAILED
    }

    public readonly record struct RunResult(MFATaskStatus Status, bool ContinueQueue = false, string? ErrorMessage = null);

    [ObservableProperty] private string? _name = string.Empty;
    [ObservableProperty] private MFATaskType _type = MFATaskType.MFA;
    [ObservableProperty] private int _count = 1;
    [ObservableProperty] private Func<Task> _action;
    public Func<Task<MaaJobStatus>>? MaaAction { get; set; }
    // [ObservableProperty] private Dictionary<string, MaaNode> _tasks = new();
    [ObservableProperty] private bool _isUpdateRelated;

    public TaskQueueViewModel? OwnerViewModel { get; set; }
    public DragItemViewModel? SourceItem { get; set; }
    public long RunId { get; set; }
    internal volatile string? LastFailedNode;
    public bool ContinueOnError { get; set; }
    public bool IsOrdinaryTask { get; set; }
    public TaskEarlyCompletionRequest EarlyCompletionRequest { get; } = new();
    private int _finishAfterCurrentRoundRequested;

    public bool IsFinishAfterCurrentRoundRequested =>
        Volatile.Read(ref _finishAfterCurrentRoundRequested) != 0;

    public int? StopQueueAfterRoundCount { get; private set; }

    public bool RequestFinishAfterCurrentRound() =>
        Interlocked.CompareExchange(ref _finishAfterCurrentRoundRequested, 1, 0) == 0;

    /// <summary>
    /// 请求跳过当前队列项尚未执行的重复次数。
    /// </summary>
    public bool RequestEarlyCompletion(string? reason) => EarlyCompletionRequest.Request(reason);

    public async Task<RunResult> Run(CancellationToken token)
    {
        var instanceId = OwnerViewModel?.Processor.InstanceId;
        if (instanceId != null)
            TelemetryService.StartTask(instanceId, this);

        RunResult Complete(MFATaskStatus status, bool continueQueue = false, string? errorMessage = null)
        {
            if (instanceId != null)
                TelemetryService.FinishTask(instanceId, this, status, status == MFATaskStatus.FAILED);
            return new RunResult(status, continueQueue, errorMessage);
        }

        void MarkFailed(string? detail = null)
        {
            var taskName = LanguageHelper.GetLocalizedString(Name);
            if (Type == MFATaskType.MAAFW && !string.IsNullOrWhiteSpace(detail))
                OwnerViewModel?.Processor.LogWorkFailure(taskName, detail);
            OwnerViewModel?.AddLogByKey(
                LangKeys.TaskFailedWithName,
                Brushes.OrangeRed,
                changeColor: false,
                transformKey: true,
                taskName);
            OwnerViewModel?.MarkTaskFailed(SourceItem, RunId, detail);
        }

        try
        {
            var infinite = Count < 0;
            if (Count < 0)
                Count = int.MaxValue;
            OwnerViewModel?.MarkTaskRunning(SourceItem, RunId);
            var hasFailed = false;
            string? failureMessage = null;
            for (int i = 0; i < Count; i++)
            {
                token.ThrowIfCancellationRequested();
                if (Type == MFATaskType.MAAFW)
                {
                    OwnerViewModel?.AddLogByKey(LangKeys.TaskStart, (Avalonia.Media.IBrush?)null, true, true, LanguageHelper.GetLocalizedString(Name));
                    OwnerViewModel?.SetCurrentTaskName(LanguageHelper.GetLocalizedString(Name));
                }
                var roundSucceeded = true;
                if (MaaAction != null)
                {
                    LastFailedNode = null;
                    var jobStatus = await MaaAction();
                    token.ThrowIfCancellationRequested();
                    if (jobStatus != MaaJobStatus.Succeeded)
                    {
                        roundSucceeded = false;
                        Interlocked.Exchange(ref _finishAfterCurrentRoundRequested, 0);
                        hasFailed = true;
                        failureMessage = LastFailedNode is { Length: > 0 } node
                            ? $"框架返回 {jobStatus}，最近失败的 node 为 {node}"
                            : $"框架返回 {jobStatus}，未提供详细原因";
                        if (!ContinueOnError)
                        {
                            MarkFailed(failureMessage);
                            return Complete(MFATaskStatus.FAILED, errorMessage: failureMessage);
                        }
                    }
                }
                else
                {
                    await Action();
                    token.ThrowIfCancellationRequested();
                }
                var iterationDecision = TaskIterationDecision.Resolve(EarlyCompletionRequest);
                if (!iterationDecision.ShouldContinueRepeating)
                {
                    var taskName = string.IsNullOrWhiteSpace(SourceItem?.Name)
                        ? LanguageHelper.GetLocalizedString(Name)
                        : SourceItem.Name;
                    OwnerViewModel?.Processor.RecordExternalNotificationEvent(
                        "特殊情况",
                        $"{taskName}：{iterationDecision.Reason ?? "提前结束"}");
                    OwnerViewModel?.AddLog(
                        $"[{taskName}] 任务结束 原因：{iterationDecision.Reason}",
                        recordAsWarning: true);
                    break;
                }

                if (iterationDecision.ShouldCountIteration)
                    OwnerViewModel?.MarkTaskIterationCompleted(SourceItem, RunId);
                // 多次或无限重复任务每轮成功后输出进度；无限任务以无穷符号表示总轮数。
                if (Type == MFATaskType.MAAFW && (infinite || Count > 1))
                {
                    OwnerViewModel?.AddLogByKey(
                        LangKeys.TaskRoundComplete,
                        (Avalonia.Media.IBrush?)null,
                        true,
                        true,
                        LanguageHelper.GetLocalizedString(Name),
                        (i + 1).ToString(),
                        infinite ? "∞" : Count.ToString());
                }

                if (roundSucceeded && IsFinishAfterCurrentRoundRequested)
                {
                    StopQueueAfterRoundCount = i + 1;
                    break;
                }
            }
            if (hasFailed)
            {
                MarkFailed(failureMessage);
                return Complete(MFATaskStatus.FAILED, ContinueOnError, failureMessage);
            }
            else
            {
                OwnerViewModel?.MarkTaskSucceeded(SourceItem, RunId);
                if (Type == MFATaskType.MAAFW)
                {
                    OwnerViewModel?.AddLogByKey(
                        LangKeys.TaskNamedCompleted,
                        (Avalonia.Media.IBrush?)null,
                        true,
                        true,
                        LanguageHelper.GetLocalizedString(Name));
                }
            }
            return Complete(MFATaskStatus.SUCCEEDED);
        }
        catch (Exception) when (token.IsCancellationRequested)
        {
            OwnerViewModel?.MarkTaskStopped(SourceItem, RunId);
            return Complete(MFATaskStatus.STOPPED);
        }
        catch (MaaJobStatusException ex)
        {
            MarkFailed(ex.Message);
            LoggerHelper.Error($"任务执行失败：{LanguageHelper.GetLocalizedString(Name)}");
            return Complete(MFATaskStatus.FAILED, ContinueOnError, ex.Message);
        }
        catch (OperationCanceledException)
        {
            OwnerViewModel?.MarkTaskStopped(SourceItem, RunId);
            return Complete(MFATaskStatus.STOPPED);
        }
        catch (InvalidOperationException ex) when (
            string.Equals(ex.Message, MaaProcessor.ConnectionFailedAfterAllRetriesMessage, StringComparison.Ordinal))
        {
            MarkFailed(ex.Message);
            LoggerHelper.Warning($"连接任务已在重试耗尽后结束：任务={LanguageHelper.GetLocalizedString(Name)}");
            return Complete(MFATaskStatus.FAILED, ContinueOnError, ex.Message);
        }
        catch (Exception ex)
        {
            MarkFailed(ex.Message);
            LoggerHelper.Error($"任务执行异常：任务={LanguageHelper.GetLocalizedString(Name)}，原因={ex.Message}", ex);
            return Complete(MFATaskStatus.FAILED, ContinueOnError, ex.Message);
        }
    }
}
