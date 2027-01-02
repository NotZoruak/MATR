using Avalonia.Controls;
using Avalonia.Controls.Notifications;
using Avalonia.Media;
using MaaFramework.Binding;
using MaaFramework.Binding.Buffers;
using MaaFramework.Binding.Notification;
using MaaFramework.Binding.Custom;
using MFAAvalonia.Configuration;
using MFAAvalonia.Helper;
using MFAAvalonia.Helper.ValueType;
using MFAAvalonia.Helper.Converters;
using MFAAvalonia.Services;
using MFAAvalonia.Models;
using MFAAvalonia.ViewModels.Other;
using MFAAvalonia.ViewModels.Pages;
using MFAAvalonia.Views.Windows;
using Microsoft.WindowsAPICodePack.Taskbar;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SukiUI.Dialogs;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Bitmap = Avalonia.Media.Imaging.Bitmap;
using Brushes = Avalonia.Media.Brushes;
using MaaController = MaaFramework.Binding.MaaController;
using MaaGlobal = MaaFramework.Binding.MaaGlobal;
using MaaResource = MaaFramework.Binding.MaaResource;
using MaaTasker = MaaFramework.Binding.MaaTasker;
using MaaToolkit = MaaFramework.Binding.MaaToolkit;

namespace MFAAvalonia.Extensions.MaaFW;
#pragma warning  disable CS4014 // 由于此调用不会等待，因此在此调用完成之前将会继续执行当前方法.
#pragma warning  disable CS1998 // 此异步方法缺少 "await" 运算符，将以同步方式运行。
#pragma warning disable CA1416 //  可在 'linux', 'macOS/OSX', 'windows' 上访问此调用站点。
public class MaaProcessor
{
    #region 属性

    public const string ConnectionFailedAfterAllRetriesMessage = "Connection failed after all retries";

    private static readonly Random Random = new();
    private int _taskQueueTotal;
    private static readonly int[][] FormationTeamClickCoords =
    [
        [154, 93], [282, 94], [398, 91], [519, 89], [635, 91],
    ];
    private static readonly int[][] FormationEquipTeamClickCoords =
    [
        [348, 387, 59, 29], [526, 388, 59, 29], [701, 390, 59, 29], [875, 387, 59, 29], [351, 458, 60, 30],
    ];
    private static readonly int[][] FormationTeamVerifyRois =
    [
        [89, 109, 1, 1], [210, 109, 1, 1], [332, 109, 1, 1], [453, 109, 1, 1], [576, 109, 1, 1],
    ];
    private static readonly int[][] FormationRecordSlotClickCoords =
    [
        [1210, 144, 29, 70], [1211, 255, 30, 71], [1212, 361, 30, 71], [1211, 470, 30, 71], [1210, 577, 30, 71],
    ];
    private const string SortieInitialFormationOption = "S_首次出阵前执行自定编队";
    private const string ActivityInitialFormationOption = "A_首次出阵前执行自定编队";
    private const string FormationPresetOption = "FC_选择预设";
    private int _isTaskRunActive;
    private int _isStopInProgress;
    private readonly BlockingCollection<Func<Task>> _commandQueue = new();
    private readonly object _commandThreadLock = new();
    private readonly CancellationTokenSource _commandThreadCts = new();
    private Thread? _commandThread;
    public static string Resource => AppPaths.ResourceDirectory;
    public static string ResourceBase => Path.Combine(Resource, "base");
    public static ObservableCollection<MaaProcessor> Processors { get; } = new();
    // Android processes start with "/" as Environment.CurrentDirectory. Passing the
    // application data root explicitly prevents MaaToolkit from probing /config/maa_option.json,
    // which throws an uncaught native std::filesystem exception and aborts the process.
    public static MaaToolkit Toolkit { get; } = new(true, AppPaths.DataRoot);
    public static MaaGlobal Global { get; } = new();
    public string InstanceId { get; }
    public InstanceConfiguration InstanceConfiguration { get; }

    private Custom.LogisticsRuntimeState _logisticsState = new();
    public Custom.LogisticsRuntimeState LogisticsState => Volatile.Read(ref _logisticsState);

    // 每次运行替换对象；旧动作的迟到写入与清理不会触及新运行。
    private void ResetLogisticsState()
        => Interlocked.Exchange(ref _logisticsState, new Custom.LogisticsRuntimeState());
    public MaaFWConfiguration Config { get; } = new();
    public TaskQueueViewModel? ViewModel => MaaProcessorManager.Instance.GetViewModel(InstanceId);

    // public Dictionary<string, MaaNode> BaseNodes = new();
    //
    // public Dictionary<string, MaaNode> NodeDictionary = new();
    public ObservableQueue<MFATask> TaskQueue { get; } = new();
    public bool IsV3 = false;

    private const int MaxLogCount = 150;
    private const int LogCleanupBatchSize = 30;
    public DisposableObservableCollection<LogItemViewModel> LogItemViewModels { get; } = new();

    public const string INFO = "info:";
    public static readonly string[] ERROR = ["err:", "error:"];
    public static readonly string[] WARNING = ["warn:", "warning:"];
    public const string TRACE = "trace:";
    public const string DEBUG = "debug:";
    public const string CRITICAL = "critical:";
    public const string SUCCESS = "success:";

    public void ClearLogs()
    {
        LogItemViewModels.Clear();
        PlatformRunProgress.ClearLogs?.Invoke(InstanceId);
    }

    private void PublishPlatformLog(LogItemViewModel log)
    {
        static uint ToArgb(IBrush? brush, uint fallback)
        {
            if (brush is not ISolidColorBrush solid)
                return fallback;
            var color = solid.Color;
            return ((uint)color.A << 24) | ((uint)color.R << 16) | ((uint)color.G << 8) | color.B;
        }

        PlatformRunProgress.Log?.Invoke(new RunLogEntry(
            InstanceId,
            log.Time,
            log.Content,
            log.UseMarkdown,
            log.ShowTime,
            ToArgb(log.Color, 0xffffffff),
            ToArgb(log.BackgroundColor, 0x00000000)));
    }

    // 每次运行固定本丸，避免回调线程受页面选择和后续实例设置影响。
    private string? _runHonmaruId;

    private IDisposable BeginInstanceLogScope(string operation, string source = "Runtime")
    {
        var honmaruId = Volatile.Read(ref _runHonmaruId)
            ?? HonmaruProfileService.GetBoundHonmaruId(InstanceId);
        var logScope = LoggerHelper.PushContext(
            source: source,
            operation: operation,
            instanceId: InstanceId,
            instanceName: MaaProcessorManager.Instance.GetInstanceName(InstanceId),
            honmaruId: honmaruId);
        try
        {
            return new InstanceContextScope(logScope, HonmaruProfileService.PushScope(honmaruId));
        }
        catch
        {
            logScope.Dispose();
            throw;
        }
    }

    private sealed class InstanceContextScope(IDisposable logScope, IDisposable dataScope) : IDisposable
    {
        public void Dispose()
        {
            try { dataScope.Dispose(); }
            finally { logScope.Dispose(); }
        }
    }

    private void TrimExcessLogs()
    {
        if (LogItemViewModels.Count <= MaxLogCount) return;

        var removeCount = Math.Min(LogCleanupBatchSize, LogItemViewModels.Count - MaxLogCount + LogCleanupBatchSize);
        LogItemViewModels.RemoveRange(0, removeCount);

        try
        {
            FontService.Instance.ClearFontCache();
            LoggerHelper.Info("[内存优化] 已清理字体缓存");
        }
        catch (Exception ex)
        {
            LoggerHelper.Warning($"清理字体缓存失败: {ex.Message}");
        }
    }

    public static string FormatFileSize(long size)
    {
        string unit;
        double value;
        if (size >= 1024L * 1024 * 1024 * 1024)
        {
            value = (double)size / (1024L * 1024 * 1024 * 1024);
            unit = "TB";
        }
        else if (size >= 1024 * 1024 * 1024)
        {
            value = (double)size / (1024 * 1024 * 1024);
            unit = "GB";
        }
        else if (size >= 1024 * 1024)
        {
            value = (double)size / (1024 * 1024);
            unit = "MB";
        }
        else if (size >= 1024)
        {
            value = (double)size / 1024;
            unit = "KB";
        }
        else
        {
            value = size;
            unit = "B";
        }

        return $"{value:F} {unit}";
    }

    public static string FormatDownloadSpeed(double speed)
    {
        string unit;
        double value = speed;
        if (value >= 1024L * 1024 * 1024 * 1024)
        {
            value /= 1024L * 1024 * 1024 * 1024;
            unit = "TB/s";
        }
        else if (value >= 1024L * 1024 * 1024)
        {
            value /= 1024L * 1024 * 1024;
            unit = "GB/s";
        }
        else if (value >= 1024 * 1024)
        {
            value /= 1024 * 1024;
            unit = "MB/s";
        }
        else if (value >= 1024)
        {
            value /= 1024;
            unit = "KB/s";
        }
        else
        {
            unit = "B/s";
        }

        return $"{value:F} {unit}";
    }

    public void OutputDownloadProgress(long value = 0, long maximum = 1, int len = 0, double ts = 1)
    {
        string sizeValueStr = FormatFileSize(value);
        string maxSizeValueStr = FormatFileSize(maximum);
        string speedValueStr = FormatDownloadSpeed(len / ts);

        string progressInfo = $"[{sizeValueStr}/{maxSizeValueStr}({100 * value / maximum}%) {speedValueStr}]";
        OutputDownloadProgress(progressInfo);
    }

    public void ClearDownloadProgress()
    {
        DispatcherHelper.RunOnMainThread(() =>
        {
            if (LogItemViewModels.Count > 0 && LogItemViewModels[0].IsDownloading)
            {
                LogItemViewModels.RemoveAt(0);
            }
        });
    }

    public void OutputDownloadProgress(string output, bool downloading = true)
    {
        // DispatcherHelper.RunOnMainThread(() =>
        // {
        //     var log = new LogItemViewModel(downloading ? LangKeys.NewVersionFoundDescDownloading.ToLocalization() + "\n" + output : output, Instances.RootView.FindResource("SukiAccentColor") as IBrush,
        //         dateFormat: "HH':'mm':'ss")
        //     {
        //         IsDownloading = true,
        //     };
        //     if (LogItemViewModels.Count > 0 && LogItemViewModels[0].IsDownloading)
        //     {
        //         if (!string.IsNullOrEmpty(output))
        //         {
        //             LogItemViewModels[0] = log;
        //         }
        //         else
        //         {
        //             LogItemViewModels.RemoveAt(0);
        //         }
        //     }
        //     else if (!string.IsNullOrEmpty(output))
        //     {
        //         LogItemViewModels.Insert(0, log);
        //     }
        // });
    }

    public static bool CheckShouldLog(string content)
    {
        const StringComparison comparison = StringComparison.Ordinal;

        if (content.StartsWith(TRACE, comparison))
        {
            return true;
        }

        if (content.StartsWith(DEBUG, comparison))
        {
            return true;
        }

        if (content.StartsWith(SUCCESS, comparison))
        {
            return true;
        }

        if (content.StartsWith(INFO, comparison))
        {
            return true;
        }

        var warnPrefix = WARNING.FirstOrDefault(prefix =>
            !string.IsNullOrEmpty(prefix) && content.StartsWith(prefix, comparison)
        );
        if (warnPrefix != null)
        {
            return true;
        }

        var errorPrefix = ERROR.FirstOrDefault(prefix =>
            !string.IsNullOrEmpty(prefix) && content.StartsWith(prefix, comparison)
        );

        if (errorPrefix != null)
        {
            return true;
        }

        if (content.StartsWith(CRITICAL, comparison))
        {
            return true;
        }
        return false;
    }

    public void AddLog(string content,
        IBrush? brush,
        string weight = "Regular",
        bool changeColor = true,
        bool showTime = true,
        bool useMarkdown = false,
        bool recordAsWarning = false,
        bool writeToFileLog = true)
    {
        brush ??= Brushes.Black;

        var backGroundBrush = Brushes.Transparent;
        const StringComparison comparison = StringComparison.Ordinal;

        if (content.StartsWith(TRACE, comparison))
        {
            brush = Brushes.MediumAquamarine;
            content = content.Substring(TRACE.Length).TrimStart();
            changeColor = false;
        }

        if (content.StartsWith(DEBUG, comparison))
        {
            brush = Brushes.DeepSkyBlue;
            content = content.Substring(DEBUG.Length).TrimStart();
            changeColor = false;
        }

        if (content.StartsWith(SUCCESS, comparison))
        {
            brush = Brushes.LimeGreen;
            content = content.Substring(SUCCESS.Length).TrimStart();
            changeColor = false;
        }

        if (content.StartsWith(INFO, comparison))
        {
            content = content.Substring(INFO.Length).TrimStart();
        }

        var warnPrefix = WARNING.FirstOrDefault(prefix =>
            !string.IsNullOrEmpty(prefix) && content.StartsWith(prefix, comparison)
        );
        if (warnPrefix != null)
        {
            brush = Brushes.Orange;
            content = content.Substring(warnPrefix.Length).TrimStart();
            changeColor = false;
        }

        var errorPrefix = ERROR.FirstOrDefault(prefix =>
            !string.IsNullOrEmpty(prefix) && content.StartsWith(prefix, comparison)
        );

        if (errorPrefix != null)
        {
            brush = Brushes.OrangeRed;
            content = content.Substring(errorPrefix.Length).TrimStart();
            changeColor = false;
        }

        if (content.StartsWith(CRITICAL, comparison))
        {
            var color = DispatcherHelper.RunOnMainThread(() => MFAExtensions.FindSukiUiResource<Color>(
                "SukiLightBorderBrush"
            ));
            if (color != null)
                brush = DispatcherHelper.RunOnMainThread(() => new SolidColorBrush(color.Value));
            else
                brush = Brushes.White;
            backGroundBrush = Brushes.OrangeRed;
            content = content.Substring(CRITICAL.Length).TrimStart();
        }

        DispatcherHelper.PostOnMainThread(() =>
        {
            var log = new LogItemViewModel(content, brush, weight, "HH':'mm':'ss",
                showTime: showTime, changeColor: changeColor)
            {
                BackgroundColor = backGroundBrush,
                UseMarkdown = useMarkdown
            };
            LogItemViewModels.Add(log);
            PublishPlatformLog(log);
            if (writeToFileLog)
            {
                using var logScope = BeginInstanceLogScope("MonitorLog", "Monitor");
                if (recordAsWarning)
                    LoggerHelper.Warning($"[Record] {content}");
                else
                    LoggerHelper.Info($"[Record] {content}");
            }

            TrimExcessLogs();
        });
    }

    public void AddLog(string content,
        string color = "",
        string weight = "Regular",
        bool changeColor = true,
        bool showTime = true,
        bool useMarkdown = false,
        bool recordAsWarning = false,
        bool writeToFileLog = true)
    {
        var brush = BrushHelper.ConvertToBrush(color, Brushes.Black);
        AddLog(content, brush, weight, changeColor, showTime, useMarkdown, recordAsWarning, writeToFileLog);
    }

    /// <summary>记录卡死恢复事件，同时写入文件日志和实时日志面板。</summary>
    public void LogAutoRecovery(string reason)
        => LogRestartEvent("重启游戏", $"检测到游戏疑似卡死：{TaskRecoveryMonitor.GetDisplayReason(reason)}", true);

    public void RecordCustomActionActivity()
    {
        _recoveryMonitor.RecordActivity(_recoveryClock.Elapsed);
    }

    /// <summary>尝试占用当前队列项的一次连续自动恢复预算。</summary>
    public bool TryConsumeRestartRecoveryBudget(out int attempt) =>
        _restartRecoveryBudget.TryConsume(out attempt);

    /// <summary>当前队列项的连续自动恢复上限。</summary>
    public int RestartRecoveryLimit => _restartRecoveryBudget.Limit;

    /// <summary>任务取得有效推进后清零连续自动恢复次数。</summary>
    public void ResetRestartRecoveryBudget() => _restartRecoveryBudget.Reset();

    /// <summary>记录连续自动恢复达到上限的停止事件。</summary>
    public void LogRestartRecoveryLimitReached() =>
        LogRestartEvent("自动恢复",
            $"连续自动恢复已达上限 {_restartRecoveryBudget.Limit}，停止任务队列", true);

    /// <summary>记录自定义动作中的重复点击，供卡死循环监控识别。</summary>
    public void RecordCustomActionClick(string actionName, int x, int y)
    {
        var now = _recoveryClock.Elapsed;
        _recoveryMonitor.FeedAction(actionName, "Click", x, y, now);
        _recoveryMonitor.RecordActivity(now);
    }

    /// <summary>记录重启阶段事件，同时写入文件日志和实时日志面板。</summary>
    public void LogRestartEvent(string category, string message, bool isWarning)
    {
        var content = $"[{category}] {message}";
        using (BeginInstanceLogScope("AutoRecovery", "Monitor"))
        {
            if (isWarning)
                LoggerHelper.Warning(content);
            else
                LoggerHelper.Info(content);
        }

        DispatcherHelper.PostOnMainThread(() =>
        {
            LogItemViewModels.Add(new LogItemViewModel(content, isWarning ? Brushes.Orange : Brushes.Black,
                "Regular", "HH':'mm':'ss", showTime: true, changeColor: !isWarning));
            TrimExcessLogs();
        });
    }

    // 与任务开始和结束日志使用同一调度队列，避免并发实例或连续同名任务串行归属错误。
    internal void LogWorkFailure(string taskName, string detail)
    {
        DispatcherHelper.PostOnMainThread(() =>
        {
            using var scope = BeginInstanceLogScope("MonitorLog", "Monitor");
            LoggerHelper.Info($"[WorkFailure] {System.Text.Json.JsonSerializer.Serialize(new[] { taskName, detail })}");
        });
    }

    public void AddLogByKey(string key, IBrush? brush = null, bool changeColor = true, bool transformKey = true, params string[] formatArgsKeys)
    {
        brush ??= Brushes.Black;
        // 直接投递到 GUI 线程：外层 Task.Run 会让相邻两条日志经线程池乱序到达，
        // 出现「任务完成（上一轮）」与「开始任务（下一轮）」倒序显示。上游升级时不得恢复该写法。
        DispatcherHelper.PostOnMainThread(() =>
        {
            var log = new LogItemViewModel(key, brush, "Regular", true, "HH':'mm':'ss", changeColor: changeColor, showTime: true, transformKey: transformKey, formatArgsKeys);
            LogItemViewModels.Add(log);
            PublishPlatformLog(log);
            using var logScope = BeginInstanceLogScope("MonitorLog", "Monitor");
            LoggerHelper.Info(log.Content);
            TrimExcessLogs();
        });
    }

    public void AddLogByKey(string key, string color = "", bool changeColor = true, bool transformKey = true, params string[] formatArgsKeys)
    {
        var brush = BrushHelper.ConvertToBrush(color, Brushes.Black);
        AddLogByKey(key, brush, changeColor, transformKey, formatArgsKeys);
    }

    public void AddMarkdown(string key, IBrush? brush = null, bool changeColor = true, bool transformKey = true,
        bool recordAsSpecial = false, params string[] formatArgsKeys)
    {
        brush ??= Brushes.Black;
        // 与 AddLogByKey 一致：直接投递，避免线程池乱序导致 GUI 日志顺序错乱。
        DispatcherHelper.PostOnMainThread(() =>
        {
            var log = new LogItemViewModel(key, brush, "Regular", true, "HH':'mm':'ss", changeColor: changeColor, showTime: true, transformKey: transformKey, formatArgsKeys)
            {
                UseMarkdown = true
            };
            LogItemViewModels.Add(log);
            PublishPlatformLog(log);
            using var logScope = BeginInstanceLogScope("MonitorMarkdown", "Monitor");
            LoggerHelper.Info(recordAsSpecial ? $"[Record][Special] {log.Content}" : log.Content);
            TrimExcessLogs();
        });
    }

    /// <summary>
    /// 只把 focus 日志写入日志文件，不进入 GUI 日志面板，也不发布平台日志。
    /// 用于「出阵」这类每轮都会产生、只给工作记录解析用的打点。
    /// </summary>
    public void AddMarkdownToFile(string content, bool recordAsSpecial = false)
    {
        // 与 AddMarkdown 一样投递到主线程，保持与其它日志相同的写入顺序
        DispatcherHelper.PostOnMainThread(() =>
        {
            using var logScope = BeginInstanceLogScope("MonitorMarkdown", "Monitor");
            LoggerHelper.Info(recordAsSpecial ? $"[Record][Special] {content}" : content);
        });
    }

    /// <summary>
    /// JSON 加载设置，忽略注释（支持 JSONC 格式）
    /// </summary>
    private static readonly JsonLoadSettings JsoncLoadSettings = new()
    {
        CommentHandling = CommentHandling.Ignore
    };

    private static Dictionary<string, JToken> DeserializePipelineOverrideJsonc(string json)
    {
        var token = JToken.Parse(json, JsoncLoadSettings);
        return token.ToObject<Dictionary<string, JToken>>() ?? new Dictionary<string, JToken>();
    }

    /// <summary>
    /// {PROJECT_DIR} 占位符的标准替换值：interface 文件所在目录。
    /// </summary>
    public static string ProjectDir =>
        Path.GetDirectoryName(GetInterfaceFilePath() ?? AppPaths.InterfaceJsonPath) ?? AppPaths.DataRoot;

    /// <summary>
    /// 获取 interface 文件路径，优先返回 .jsonc，其次 .json
    /// </summary>
    public static string? GetInterfaceFilePath()
    {
        var jsoncPath = AppPaths.InterfaceJsoncPath;
        if (File.Exists(jsoncPath))
            return jsoncPath;

        var jsonPath = AppPaths.InterfaceJsonPath;
        if (File.Exists(jsonPath))
            return jsonPath;

        return null;
    }

    private static readonly object InterfacePreloadLock = new();
    private static Task<MaaInterface>? _interfacePreloadTask;

    public MaaProcessor(string instanceId)
    {
        InstanceId = instanceId;
        InstanceConfiguration = new InstanceConfiguration(instanceId);
        DispatcherHelper.RunOnMainThread(() => Processors.Add(this));

        TaskQueue.CountChanged += (_, args) =>
        {
            DispatcherHelper.PostOnMainThread(() =>
            {
                Instances.RootViewModel.IsRunning = Processors.Any(p => p.TaskQueue.Count > 0 || p.IsTaskRunActive);
            });

            if (_taskQueueTotal <= 0)
            {
                ClearTaskbarProgress();
                return;
            }

            var completed = _taskQueueTotal - args.NewValue;
            SetTaskbarProgress(completed, _taskQueueTotal);

            if (args.NewValue <= 0)
            {
                ClearTaskbarProgress();
                _taskQueueTotal = 0;
            }
        };

        // 这里只读取预加载数据的协议版本，不应用 Interface。
        // MaaProcessorManager 的 Lazy 构造完成后，LoadInstanceConfig 才会在主线程应用完整数据。
        IsV3 = GetPreloadedInterfaceVersion() >= 3;
    }
    private bool _isClosed = false;
    public bool IsClosed => _isClosed;

    /// <summary>
    /// modal 弹窗等待标志：FocusHandler 触发 modal 时设为 true，用户确认后设为 false
    /// </summary>
    private volatile bool _isWaitingForModal = false;

    /// <summary>
    /// 设置 modal 等待状态（由 FocusHandler 调用）
    /// </summary>
    public void SetWaitingForModal(bool waiting) => _isWaitingForModal = waiting;

    public void Dispose()
    {
        _isClosed = true;
        ResetLogisticsState();
        DisposeAuxRecognitionTasker();
        DetachScreenshotTasker(requireStopped: true);
        _detachedScreenshotCleanupCancellationTokenSource?.Cancel();
        _detachedScreenshotCleanupCancellationTokenSource?.Dispose();
        lock (_detachedScreenshotTaskersLock)
        {
            _detachedScreenshotTaskers.Clear();
        }
        DispatcherHelper.RunOnMainThread(() => Processors.Remove(this));
        StopCommandThread();
    }

    public static MaaInterface? Interface
    {
        get => field;
        private set
        {
            // 释放旧 Preset 的事件订阅，防止 LanguageChanged 泄漏
            field?.Preset?.ForEach(p => p.Dispose());
            field = value;

            foreach (var customResource in value?.Resource ?? Enumerable.Empty<MaaInterface.MaaInterfaceResource>())
            {
                var nameKey = customResource.Name?.Trim() ?? string.Empty;
                var paths = MaaInterface.ReplacePlaceholder(customResource.Path ?? new(), ProjectDir);
                customResource.ResolvedPath = paths;
                value!.Resources[nameKey] = customResource;
            }

            // 为 Option 字典中的每个项设置 Name（因为 Name 是 JsonIgnore 的）
            if (value?.Option != null)
            {
                foreach (var kvp in value.Option)
                {
                    kvp.Value.Name = kvp.Key;
                }
            }

            // 为 Advanced 字典中的每个项设置 Name（因为 Name 是 JsonIgnore 的）
            if (value?.Advanced != null)
            {
                foreach (var kvp in value.Advanced)
                {
                    kvp.Value.Name = kvp.Key;
                }
            }

            if (value != null)
            {
                if (Instances.IsResolved<SettingsViewModel>())
                {
                    Instances.SettingsViewModel.ApplyInterfaceMetadata(value);
                }

                // 加载多语言配置
                if (value.Languages is { Count: > 0 })
                {
                    LanguageHelper.LoadLanguagesFromInterface(value.Languages, AppPaths.DataRoot);
                }

                if (MaaProcessorManager.IsInstanceCreated)
                {
                    DispatcherHelper.PostOnMainThread(() =>
                    {
                        foreach (var processor in Processors)
                        {
                            processor.ViewModel?.InitializeControllerOptions();
                            processor.ViewModel?.RefreshPresets();
                        }
                        Instances.InstanceTabBarViewModel.RefreshInstancePresets();
                    });
                }

                // 异步加载 Contact 和 Description 内容
                _ = LoadContactAndDescriptionAsync(value);
            }

        }
    }

    /// <summary>
    /// 异步加载 Contact 和 Description 内容
    /// </summary>
    async private static Task LoadContactAndDescriptionAsync(MaaInterface maaInterface)
    {
        var projectDir = AppPaths.DataRoot;

        if (!Instances.IsResolved<SettingsViewModel>())
        {
            return;
        }

        var settingsViewModel = Instances.SettingsViewModel;

        // 加载 Description
        if (!string.IsNullOrWhiteSpace(maaInterface.Description))
        {
            var description = await maaInterface.Description.ResolveContentAsync(projectDir);
            settingsViewModel.ResourceDescription = description;
            settingsViewModel.HasResourceDescription = !string.IsNullOrWhiteSpace(description);
        }
        else
        {
            settingsViewModel.ResourceDescription = string.Empty;
            settingsViewModel.HasResourceDescription = false;
        }

        // 加载 Contact
        if (!string.IsNullOrWhiteSpace(maaInterface.Contact))
        {
            var contact = await maaInterface.Contact.ResolveContentAsync(projectDir);
            settingsViewModel.ResourceContact = contact;
            settingsViewModel.HasResourceContact = !string.IsNullOrWhiteSpace(contact);
        }
        else
        {
            settingsViewModel.ResourceContact = string.Empty;
            settingsViewModel.HasResourceContact = false;
        }

        // 加载 License
        if (!string.IsNullOrWhiteSpace(maaInterface.License))
        {
            var license = await maaInterface.License.ResolveContentAsync(projectDir);
            settingsViewModel.ResourceLicense = license;
            settingsViewModel.HasResourceLicense = !string.IsNullOrWhiteSpace(license);
        }
        else
        {
            settingsViewModel.ResourceLicense = string.Empty;
            settingsViewModel.HasResourceLicense = false;
        }
    }

    public MaaTasker? MaaTasker { get; set; }
    private MaaTasker? _screenshotTasker;
    private Task<MaaTasker?>? _screenshotTaskerInitTask;
    private long _screenshotTaskerGeneration;
    private long _screenshotTaskerInitGeneration;
    private readonly Lock _screenshotTaskerInitLock = new();

    private sealed class DetachedScreenshotTaskerRecord
    {
        public MaaTasker Tasker { get; init; } = null!;
        public DateTime DetachedAtUtc { get; set; } = DateTime.UtcNow;
        public DateTime NextCleanupAttemptUtc { get; set; } = DateTime.UtcNow.AddSeconds(15);
        public int Attempts { get; set; }
    }

    private readonly List<DetachedScreenshotTaskerRecord> _detachedScreenshotTaskers = [];
    private readonly Lock _detachedScreenshotTaskersLock = new();
    private CancellationTokenSource? _detachedScreenshotCleanupCancellationTokenSource;
    private Task? _detachedScreenshotCleanupTask;
    public MaaTasker? ScreenshotTasker => _screenshotTasker;

    private readonly Lock _auxRecognitionTaskerLock = new();
    private MaaTasker? _auxRecognitionTasker;
    private MaaTasker? _auxRecognitionTaskerOwner;

    /// <summary>
    /// 获取界面侧一次性识别使用的独立任务执行器。
    /// 主 tasker 正在执行流水线时，投递给它的识别任务要等整轮运行结束才会被执行，
    /// 界面功能直接等待就会阻塞；该执行器拥有独立的运行线程，可在任务运行期间立即完成识别。
    /// 资源与主 tasker 共享，避免重复加载识别模型；控制器由它自己持有并随实例释放。
    /// 无法创建时返回 null，由调用方回退到主 tasker。
    /// </summary>
    public MaaTasker? AcquireAuxRecognitionTasker()
    {
        if (_isClosed)
            return null;

        lock (_auxRecognitionTaskerLock)
        {
            var mainTasker = MaaTasker;
            if (mainTasker?.Resource == null)
                return null;

            if (_auxRecognitionTasker != null && ReferenceEquals(_auxRecognitionTaskerOwner, mainTasker))
                return _auxRecognitionTasker;

            ReleaseAuxRecognitionTasker();

            try
            {
                var controller = InitializeController(ViewModel?.CurrentController ?? MaaControllerTypes.Adb, logConfig: false);
                var tasker = new MaaTasker
                {
                    Controller = controller,
                    Resource = mainTasker.Resource,
                    Toolkit = Toolkit,
                    Global = Global,
                    DisposeOptions = DisposeOptions.Controller,
                };

                var linkStatus = tasker.Controller?.LinkStart().Wait();
                if (linkStatus != MaaJobStatus.Succeeded)
                {
                    tasker.Dispose();
                    LoggerHelper.Warning($"独立识别执行器连接失败：{linkStatus}");
                    return null;
                }

                _auxRecognitionTasker = tasker;
                _auxRecognitionTaskerOwner = mainTasker;
                LoggerHelper.Info("已创建独立识别执行器，界面侧识别不再排队等待主任务。");
                return tasker;
            }
            catch (Exception ex)
            {
                LoggerHelper.Warning($"独立识别执行器初始化失败：{ex.Message}");
                return null;
            }
        }
    }

    /// <summary>
    /// 释放界面侧独立识别执行器。主连接变更或实例关闭时必须调用，避免残留设备连接。
    /// </summary>
    public void DisposeAuxRecognitionTasker()
    {
        lock (_auxRecognitionTaskerLock)
        {
            ReleaseAuxRecognitionTasker();
        }
    }

    private void ReleaseAuxRecognitionTasker()
    {
        var tasker = _auxRecognitionTasker;
        _auxRecognitionTasker = null;
        _auxRecognitionTaskerOwner = null;
        if (tasker == null)
            return;

        try
        {
            if (tasker.IsRunning && !tasker.IsStopping)
            {
                var stopTask = Task.Run(() => tasker.Stop().Wait());
                if (!stopTask.Wait(TimeSpan.FromSeconds(3)))
                    LoggerHelper.Warning("停止独立识别执行器超时：已等待 3 秒。");
            }
        }
        catch (Exception ex)
        {
            LoggerHelper.Warning($"停止独立识别执行器失败：{ex.Message}");
        }

        try
        {
            tasker.Dispose();
        }
        catch (Exception ex)
        {
            LoggerHelper.Warning($"释放独立识别执行器失败：{ex.Message}");
        }
    }

    public void SetTasker(MaaTasker? maaTasker = null, bool requireAllStopped = false)
    {
        ResetActionFailedCount();
        if (maaTasker == null)
        {
            var oldTasker = MaaTasker;
            MaaTasker = null; // 先设置为 null，防止重复释放
            var taskerStopped = true;

            if (oldTasker != null)
            {
                try
                {
                    // 使用超时机制避免无限等待，最多等待 5 秒
                    var stopTask = Task.Run(() => oldTasker.Stop().Wait());
                    if (!stopTask.Wait(TimeSpan.FromSeconds(5)))
                    {
                        taskerStopped = false;
                        LoggerHelper.Warning("停止 MaaTasker 超时：已等待 5 秒。");
                    }
                    else if (stopTask.IsFaulted)
                    {
                        taskerStopped = false;
                        LoggerHelper.Warning($"停止 MaaTasker 内部任务失败：{stopTask.Exception?.GetBaseException().Message}");
                    }
                }
                catch (Exception e)
                {
                    taskerStopped = false;
                    LoggerHelper.Warning($"停止 MaaTasker 失败：{e.Message}");
                }
            }

            ViewModel?.SetConnected(false);
            var screenshotTaskerStopped = DetachScreenshotTasker(requireAllStopped);
            DisposeAuxRecognitionTasker();

            if (requireAllStopped && (!taskerStopped || !screenshotTaskerStopped))
                throw new InvalidOperationException("更新前未能停止所有 MaaTasker 或截图 Tasker。");
        }
        else if (maaTasker != null)
        {
            MaaTasker = maaTasker;
            DetachScreenshotTasker();
            DisposeAuxRecognitionTasker();
            ResetScreencapFailureLogFlags();
        }
    }

    private bool DetachScreenshotTasker(bool requireStopped = false)
    {
        MaaTasker? screenshotTasker;
        Task<MaaTasker?>? initTask;
        lock (_screenshotTaskerInitLock)
        {
            _screenshotTaskerGeneration++;
            screenshotTasker = _screenshotTasker;
            _screenshotTasker = null;
            initTask = _screenshotTaskerInitTask;
            _screenshotTaskerInitTask = null;
        }

        if (!requireStopped)
        {
            QueueDetachedScreenshotTasker(screenshotTasker);
            return true;
        }

        var taskersToStop = new List<MaaTasker>();
        AddUniqueScreenshotTasker(taskersToStop, screenshotTasker);

        List<DetachedScreenshotTaskerRecord> detachedSnapshot;
        lock (_detachedScreenshotTaskersLock)
        {
            detachedSnapshot = _detachedScreenshotTaskers.ToList();
            _detachedScreenshotTaskers.Clear();
        }
        foreach (var record in detachedSnapshot)
            AddUniqueScreenshotTasker(taskersToStop, record.Tasker);

        var allStopped = true;
        if (initTask != null)
        {
            try
            {
                if (!initTask.Wait(TimeSpan.FromSeconds(5)))
                {
                    allStopped = false;
                    LoggerHelper.Warning("等待截图 Tasker 初始化结束超时：已等待 5 秒。");
                }
                else if (initTask.Status == TaskStatus.RanToCompletion)
                {
                    AddUniqueScreenshotTasker(taskersToStop, initTask.Result);
                }
                else if (initTask.IsFaulted)
                {
                    LoggerHelper.Warning($"截图 Tasker 初始化失败：{initTask.Exception?.GetBaseException().Message}");
                }
            }
            catch (Exception ex)
            {
                allStopped = false;
                LoggerHelper.Warning($"等待截图 Tasker 初始化结束失败：{ex.Message}");
            }
        }

        foreach (var tasker in taskersToStop)
        {
            if (StopAndDisposeScreenshotTasker(tasker)) continue;
            allStopped = false;
            QueueDetachedScreenshotTasker(tasker);
        }

        return allStopped;
    }

    private static void AddUniqueScreenshotTasker(List<MaaTasker> taskers, MaaTasker? tasker)
    {
        if (tasker != null && taskers.All(existing => !ReferenceEquals(existing, tasker)))
            taskers.Add(tasker);
    }

    private void QueueDetachedScreenshotTasker(MaaTasker? screenshotTasker)
    {
        if (screenshotTasker == null)
            return;

        lock (_detachedScreenshotTaskersLock)
        {
            if (_detachedScreenshotTaskers.Any(record => ReferenceEquals(record.Tasker, screenshotTasker)))
                return;
            _detachedScreenshotTaskers.Add(new DetachedScreenshotTaskerRecord
            {
                Tasker = screenshotTasker
            });
        }
        EnsureDetachedScreenshotTaskerCleanupLoop();
        LoggerHelper.Warning("主连接上下文已变化，旧截图任务执行器已脱钩，等待按新连接重建。");
    }

    private bool StopAndDisposeScreenshotTasker(MaaTasker screenshotTasker)
    {
        try
        {
            var stopTask = Task.Run(() =>
            {
                if (screenshotTasker.IsStopping)
                    throw new InvalidOperationException("截图 Tasker 仍处于停止过程中。");
                if (screenshotTasker.IsRunning && !screenshotTasker.IsStopping)
                    screenshotTasker.Stop().Wait();
            });
            if (!stopTask.Wait(TimeSpan.FromSeconds(5)))
            {
                LoggerHelper.Warning("停止截图 Tasker 超时：已等待 5 秒。");
                return false;
            }
            if (stopTask.IsFaulted)
            {
                LoggerHelper.Warning($"停止截图 Tasker 失败：{stopTask.Exception?.GetBaseException().Message}");
                return false;
            }

            screenshotTasker.Dispose();
            return true;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
        catch (Exception ex)
        {
            LoggerHelper.Warning($"停止或释放截图 Tasker 失败：{ex.Message}");
            return false;
        }
    }

    private void EnsureDetachedScreenshotTaskerCleanupLoop()
    {
        lock (_detachedScreenshotTaskersLock)
        {
            if (_detachedScreenshotCleanupTask is { IsCompleted: false })
                return;

            _detachedScreenshotCleanupCancellationTokenSource?.Cancel();
            _detachedScreenshotCleanupCancellationTokenSource?.Dispose();
            _detachedScreenshotCleanupCancellationTokenSource = new CancellationTokenSource();
            var token = _detachedScreenshotCleanupCancellationTokenSource.Token;
            _detachedScreenshotCleanupTask = Task.Run(() => CleanupDetachedScreenshotTaskersLoopAsync(token), token);
        }
    }

    private async Task CleanupDetachedScreenshotTaskersLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            List<DetachedScreenshotTaskerRecord> snapshot;
            lock (_detachedScreenshotTaskersLock)
            {
                snapshot = _detachedScreenshotTaskers.ToList();
            }

            if (snapshot.Count == 0)
                return;

            var nowUtc = DateTime.UtcNow;
            foreach (var record in snapshot)
            {
                token.ThrowIfCancellationRequested();
                if (record.NextCleanupAttemptUtc > nowUtc)
                    continue;

                if (TryDisposeDetachedScreenshotTasker(record))
                {
                    lock (_detachedScreenshotTaskersLock)
                    {
                        _detachedScreenshotTaskers.Remove(record);
                    }
                }
                else
                {
                    record.Attempts++;
                    var delaySeconds = Math.Min(60, 15 + record.Attempts * 10);
                    record.NextCleanupAttemptUtc = DateTime.UtcNow.AddSeconds(delaySeconds);
                }
            }

            await Task.Delay(TimeSpan.FromSeconds(5), token);
        }
    }

    private bool TryDisposeDetachedScreenshotTasker(DetachedScreenshotTaskerRecord record)
    {
        var screenshotTasker = record.Tasker;

        try
        {
            if (screenshotTasker.IsStopping)
                return false;

            if (screenshotTasker.IsRunning)
            {
                LoggerHelper.Info("延迟回收旧截图任务执行器：检测到仍在运行，稍后重试。");
                return false;
            }
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
        catch (Exception ex)
        {
            LoggerHelper.Warning($"检查旧截图任务执行器状态失败：{ex.Message}");
            return false;
        }

        try
        {
            screenshotTasker.Dispose();
            LoggerHelper.Info("延迟回收旧截图任务执行器成功。");
            return true;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
        catch (Exception ex)
        {
            LoggerHelper.Warning($"延迟回收旧截图任务执行器失败：{ex.Message}");
            return false;
        }
    }

    public MaaTasker? GetTasker(CancellationToken token = default)
    {
        var task = GetTaskerAsync(token);
        task.Wait(token);
        return task.Result;
    }

    private bool HasReusableMainTasker()
    {
        var tasker = MaaTasker;
        if (tasker == null)
            return false;

        try
        {
            var controller = tasker.Controller;
            if (controller == null)
                return false;

            if (tasker.IsRunning || tasker.IsStopping)
                return true;

            return controller.IsConnected;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
        catch (Exception ex)
        {
            LoggerHelper.Warning($"检查主任务执行器状态失败：{ex.Message}");
            return false;
        }
    }

    public async Task<MaaTasker?> GetTaskerAsync(CancellationToken token = default)
    {
        if (MaaTasker != null && !HasReusableMainTasker())
        {
            LoggerHelper.Warning("检测到主任务执行器已断连或不可用，准备重新初始化。");
            SetTasker();
        }

        if (MaaTasker == null)
        {
            var initializedTasker = (await InitializeMaaTasker(token)).Item1;
            if (initializedTasker != null)
            {
                MaaTasker = initializedTasker;
                // Ensure screenshot tasker is recreated from this processor's latest connection context.
                DetachScreenshotTasker();
                ResetScreencapFailureLogFlags();
                await PrewarmScreenshotTaskerAsync(token);
            }
        }
        return MaaTasker;
    }

    public async Task<(MaaTasker?, bool, bool)> GetTaskerAndBoolAsync(CancellationToken token = default)
    {
        if (MaaTasker != null && !HasReusableMainTasker())
        {
            LoggerHelper.Warning("检测到主任务执行器已断连或不可用，连接前将重新创建。");
            SetTasker();
        }

        var tuple = MaaTasker != null ? (MaaTasker, false, true) : await InitializeMaaTasker(token);
        if (MaaTasker == null && tuple.Item1 != null)
        {
            MaaTasker = tuple.Item1;
            // Ensure screenshot tasker is recreated from this processor's latest connection context.
            DetachScreenshotTasker();
            ResetScreencapFailureLogFlags();
            await PrewarmScreenshotTaskerAsync(token);
        }
        return (MaaTasker, tuple.Item2, tuple.Item3);
    }

    private async Task PrewarmScreenshotTaskerAsync(CancellationToken token)
    {
        if (!UseSeparateScreenshotTasker || _isClosed || MaaTasker == null || _screenshotTasker != null)
            return;

        Task<MaaTasker?> initTask;
        long initGeneration;
        lock (_screenshotTaskerInitLock)
        {
            if (_screenshotTaskerInitTask == null)
            {
                _screenshotTaskerInitGeneration = _screenshotTaskerGeneration;
                _screenshotTaskerInitTask = InitializeScreenshotTaskerAsync(token);
            }
            initTask = _screenshotTaskerInitTask;
            initGeneration = _screenshotTaskerInitGeneration;
        }

        MaaTasker? tasker = null;
        try
        {
            tasker = await initTask;
        }
        catch (OperationCanceledException)
        {
            // Keep main tasker usable even if screenshot prewarm gets canceled.
        }
        catch (Exception ex)
        {
            LoggerHelper.Warning($"截图任务执行器预热失败：{ex.Message}");
        }

        PublishInitializedScreenshotTasker(initTask, tasker, initGeneration);
    }

    private bool UseSeparateScreenshotTasker =>
        !PlatformControllerFactory.CanInitializeWithoutDevice
        && InstanceConfiguration.GetValue(ConfigurationKeys.UseSeparateScreenshotTasker, true);

    private MaaTasker? GetScreenshotTasker(CancellationToken token = default)
    {
        if (!UseSeparateScreenshotTasker)
        {
            DisposeScreenshotTasker();
            return MaaTasker;
        }

        if (ShouldRecreateScreenshotTasker())
        {
            DisposeScreenshotTasker();
        }

        if (_screenshotTasker == null && !_isClosed)
        {
            Task<MaaTasker?> initTask;
            long initGeneration;
            lock (_screenshotTaskerInitLock)
            {
                if (_screenshotTaskerInitTask == null)
                {
                    _screenshotTaskerInitGeneration = _screenshotTaskerGeneration;
                    _screenshotTaskerInitTask = InitializeScreenshotTaskerAsync(token);
                }
                initTask = _screenshotTaskerInitTask;
                initGeneration = _screenshotTaskerInitGeneration;
            }

            initTask.Wait(token);
            var tasker = initTask.Result;

            PublishInitializedScreenshotTasker(initTask, tasker, initGeneration);
        }

        return _screenshotTasker;
    }

    private void PublishInitializedScreenshotTasker(
        Task<MaaTasker?> initTask,
        MaaTasker? tasker,
        long initGeneration)
    {
        var accepted = false;
        lock (_screenshotTaskerInitLock)
        {
            if (ReferenceEquals(_screenshotTaskerInitTask, initTask))
                _screenshotTaskerInitTask = null;

            if (tasker != null
                && initGeneration == _screenshotTaskerGeneration
                && MaaTasker != null
                && !_isClosed)
            {
                _screenshotTasker ??= tasker;
                accepted = ReferenceEquals(_screenshotTasker, tasker);
            }
        }

        if (!accepted)
            QueueDetachedScreenshotTasker(tasker);
    }

    private bool ShouldRecreateScreenshotTasker()
    {
        var screenshotTasker = _screenshotTasker;
        if (screenshotTasker == null)
            return false;

        try
        {
            var controller = screenshotTasker.Controller;
            if (controller == null)
                return true;

            // 主任务仍然在线时，独立截图 tasker 断连说明实时视图链路已经单独失效，需要重建。
            if (MaaTasker?.Controller?.IsConnected == true && !controller.IsConnected)
                return true;
        }
        catch (ObjectDisposedException)
        {
            return true;
        }
        catch (Exception ex)
        {
            LoggerHelper.Warning($"检查截图任务执行器状态失败：{ex.Message}");
            return true;
        }

        return false;
    }

    private void DisposeScreenshotTasker()
    {
        ResetLiveViewScreencapJob();
        DetachScreenshotTasker(requireStopped: true);
    }

    public ObservableCollection<DragItemViewModel> TasksSource { get; private set; } =
        [];
    public AutoInitDictionary AutoInitDictionary { get; } = new();
    private FocusHandler? _focusHandler;
    private TaskLoader? _taskLoader;

    private MFATask.MFATaskStatus Status = MFATask.MFATaskStatus.NOT_STARTED;
    private int _stopCompletionMessageHandled;
    private const int ActionFailedLimit = 20;
    private int _screencapFailedCount;
    private readonly Lock _screencapLogLock = new();
    private bool _screencapAbortLogPending;
    private bool _screencapDisconnectedLogPending;
    private bool _screencapFailureLogged;
    private int _isConnecting;
    private readonly TaskRecoveryMonitor _recoveryMonitor = new();
    private readonly RestartRecoveryBudget _restartRecoveryBudget = new(RestartRecoveryBudget.DefaultLimit);
    private readonly Stopwatch _recoveryClock = Stopwatch.StartNew();
    internal GameRecoveryGate RecoveryGate { get; } = new();
    public bool IsGameRecoveryRunning => RecoveryGate.IsRunning;
    private readonly SemaphoreSlim _connectionGate = new(1, 1);
    private bool _suppressConnectionAttemptErrorToast;
    public bool IsConnecting => _isConnecting != 0;
    public bool IsTaskRunActive => Volatile.Read(ref _isTaskRunActive) != 0 || Volatile.Read(ref _isStopInProgress) != 0;
    public long TaskRunGeneration => Interlocked.Read(ref _taskRunGeneration);
    public bool HasActiveOrdinaryTask => Volatile.Read(ref _activeQueueTask)?.IsOrdinaryTask == true;
    public bool HasActiveSpecialTask => Volatile.Read(ref _activeQueueTask) is { IsOrdinaryTask: false };

    private MaaController? GetScreenshotController(bool test)
    {
        if (test && !_isClosed)
            _ = TryConnectForLiveViewAsync();

        return GetScreenshotTasker(CancellationToken.None)?.Controller;
    }

    private async Task TryConnectForLiveViewAsync()
    {
        try
        {
            await TryConnectAsync(CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            // Live view connection probes are best-effort and may be cancelled on shutdown.
        }
        catch (Exception ex)
        {
            // A live-view refresh must never create an unobserved background exception.
            LoggerHelper.Debug($"实时画面后台连接探测失败：{ex.Message}");
        }
    }

    private bool ShouldScreencapForLiveView()
    {
        return MaaTasker?.IsRunning != true && !_isClosed;
    }

    public Bitmap? GetBitmapImage(bool test = true)
    {
        var controller = GetScreenshotController(test);
        using var buffer = GetImage(controller);
        return buffer?.ToBitmap();
    }

    public Bitmap? GetLiveView(bool test = true)
    {
        var controller = GetScreenshotController(test);
        if (controller == null || !controller.IsConnected)
            return null;
        using var buffer = GetImage(controller, ShouldScreencapForLiveView());
        return buffer?.ToBitmap();
    }

    public Bitmap? GetLiveViewCached()
    {
        var controller = GetScreenshotController(false);
        if (controller == null || !controller.IsConnected)
            return null;

        using var buffer = GetImage(controller, false);
        return buffer?.ToBitmap();
    }

    public MaaJobStatus PostScreencap()
    {
        var controller = GetScreenshotController(false);

        if (controller == null)
            return MaaJobStatus.Invalid;

        if (!controller.IsConnected)
        {
            if (IsAnyScreenshotRelatedWorkRunning(controller))
            {
                return MaaJobStatus.Succeeded;
            }

            return MaaJobStatus.Invalid;
        }

        try
        {
            return controller.Screencap().Wait();
        }
        catch (Exception ex)
        {
            LoggerHelper.Warning($"提交截图任务失败：{ex.Message}");
            return MaaJobStatus.Invalid;
        }
    }

    /// <summary>
    /// 实时视图在途截图任务（流水线复用，非阻塞）。
    /// </summary>
    private MaaJob? _liveViewScreencapJob;

    /// <summary>在途截图任务的提交时刻（TickCount64），用于识别卡住的任务。</summary>
    private long _liveViewScreencapSubmittedAt;
    private readonly Lock _liveViewScreencapLock = new();

    /// <summary>实时画面截图任务多久没返回就判定卡住：正常截图在几十毫秒量级。</summary>
    private const int LiveViewScreencapStuckMs = 3000;

    /// <summary>
    /// 流水线式提交实时视图截图：非阻塞，提交后立即返回，截图由控制器在后台执行。
    /// 若上一帧截图仍在执行则复用而不重复提交，避免任务堆积。
    /// 相比原 PostScreencap 的同步 Screencap().Wait()，定时器不再被截图耗时阻塞，
    /// 实时视图刷新率可真正由 LiveViewRefreshRate 决定。
    /// </summary>
    /// <returns>null 表示控制器不可用；Succeeded 表示已提交或仍有正常在途截图；
    /// Failed/Invalid 表示上一帧截图失败（与 PostScreencap 的失败语义一致）。</returns>
    public MaaJobStatus? PostScreencapPipelined()
    {
        lock (_liveViewScreencapLock)
        {
            return PostScreencapPipelinedCore();
        }
    }

    private MaaJobStatus? PostScreencapPipelinedCore()
    {
        var controller = GetScreenshotController(false);
        if (controller == null)
        {
            return MaaJobStatus.Invalid;
        }

        if (!controller.IsConnected)
        {
            return IsAnyScreenshotRelatedWorkRunning(controller)
                ? MaaJobStatus.Succeeded
                : MaaJobStatus.Invalid;
        }

        var job = Volatile.Read(ref _liveViewScreencapJob);
        if (job != null)
        {
            MaaJobStatus status;
            try
            {
                status = job.Status;
            }
            catch (ObjectDisposedException)
            {
                // 任务器已重建，放弃旧的在途任务
                Volatile.Write(ref _liveViewScreencapJob, null);
                return MaaJobStatus.Invalid;
            }
            catch
            {
                Volatile.Write(ref _liveViewScreencapJob, null);
                return MaaJobStatus.Invalid;
            }

            if (status.IsRunning() || status.IsPending())
            {
                // 卡死恢复后重连时提交的首帧可能永远挂着：此时若继续按「仍在执行」复用，
                // 实时视图会永久空白且不产生任何失败信号，因此超时后放弃并重建截图通道
                if (Environment.TickCount64 - Volatile.Read(ref _liveViewScreencapSubmittedAt) >=
                    LiveViewScreencapStuckMs)
                {
                    Volatile.Write(ref _liveViewScreencapJob, null);
                    LoggerHelper.Warning(
                        $"实时画面截图任务超过 {LiveViewScreencapStuckMs / 1000} 秒未返回，重建截图任务执行器。");
                    ResetLiveViewTasker();
                    return MaaJobStatus.Invalid;
                }

                // 上一帧仍在执行，保持流水线复用，不重复提交
                return MaaJobStatus.Succeeded;
            }

            // 上一帧已结束：若失败，先向调用方上报（仅一次），随后替换为新的在途任务
            Volatile.Write(ref _liveViewScreencapJob, null);
            if (status is MaaJobStatus.Failed or MaaJobStatus.Invalid)
            {
                return status;
            }
        }

        try
        {
            var liveViewJob = controller.Screencap();
            Volatile.Write(ref _liveViewScreencapSubmittedAt, Environment.TickCount64);
            Volatile.Write(ref _liveViewScreencapJob, liveViewJob);
            return MaaJobStatus.Succeeded;
        }
        catch (Exception ex)
        {
            LoggerHelper.Warning($"提交截图任务失败：{ex.Message}");
            Volatile.Write(ref _liveViewScreencapJob, null);
            return MaaJobStatus.Invalid;
        }
    }

    /// <summary>
    /// 实时视图流水线清理：放弃在途截图任务（截图任务器重建/断开时调用）。
    /// </summary>
    public void ResetLiveViewScreencapJob()
    {
        Volatile.Write(ref _liveViewScreencapJob, null);
    }

    private void ProbeScreenshotHealth()
    {
        try
        {
            var controller = GetScreenshotController(false);
            if (controller == null || !controller.IsConnected)
            {
                _recoveryMonitor.RecordScreencapResult(false, _recoveryClock.Elapsed);
                return;
            }

            var status = PostScreencapPipelined();
            if (status == null)
            {
                return;
            }

            _recoveryMonitor.RecordScreencapResult(
                status == MaaJobStatus.Succeeded,
                _recoveryClock.Elapsed);
        }
        catch (ObjectDisposedException)
        {
            _recoveryMonitor.RecordScreencapResult(false, _recoveryClock.Elapsed);
        }
        catch (Exception ex)
        {
            LoggerHelper.Warning($"截图健康探测失败：{ex.Message}");
            _recoveryMonitor.RecordScreencapResult(false, _recoveryClock.Elapsed);
        }
    }

    public bool IsMainControllerConnected()
    {
        try
        {
            return MaaTasker?.Controller?.IsConnected == true;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
        catch (Exception ex)
        {
            LoggerHelper.Warning($"检查主控制器连接状态失败：{ex.Message}");
            return false;
        }
    }

    public void ResetLiveViewTasker()
    {
        ResetActionFailedCount();
        DisposeScreenshotTasker();
    }

    private bool IsAnyScreenshotRelatedWorkRunning(MaaController? controller)
    {
        return controller?.IsConnected == true || _screenshotTasker?.IsRunning == true || MaaTasker?.IsRunning == true;
    }

    private static bool IsControllerRunning(IMaaController? controller)
    {
        if (controller == null)
            return false;

        try
        {
            var property = controller.GetType().GetProperty("IsRunning");
            return property?.PropertyType == typeof(bool) && property.GetValue(controller) is true;
        }
        catch
        {
            return false;
        }
    }

    public MaaImageBuffer? GetLiveViewBuffer(bool test = true)
    {
        var controller = GetScreenshotController(test);
        return GetImage(controller, false);
    }

    /// <summary>
    /// 获取截图的MaaImageBuffer。调用者必须负责释放返回的 buffer。
    /// </summary>
    /// <param name="maaController">控制器实例</param>
    /// <param name="screencap">是否主动截图</param>
    /// <returns>包含截图的 MaaImageBuffer，如果失败则返回 null</returns>
    public MaaImageBuffer? GetImage(IMaaController? maaController, bool screencap = true)
    {
        if (maaController == null)
            return null;

        var buffer = new MaaImageBuffer();
        try
        {
            if (screencap)
            {
                var status = maaController.Screencap().Wait();
                if (status != MaaJobStatus.Succeeded)
                {
                    buffer.Dispose();
                    return null;
                }
            }
            if (!maaController.GetCachedImage(buffer))
            {
                buffer.Dispose();
                return null;
            }

            return buffer;
        }
        catch (Exception ex)
        {
            LoggerHelper.Warning($"获取图像失败：{ex.Message}");
            buffer.Dispose();
            return null;
        }
    }

    #endregion

    #region MaaTasker初始化

    private async Task<IMaaController?> InitializeScreenshotControllerAsync(CancellationToken token)
    {
        if (!UseSeparateScreenshotTasker)
            return MaaTasker?.Controller;

        if (Design.IsDesignMode)
            return null;

        MaaController controller = null;
        try
        {
            controller = await TaskManager.RunTaskAsync(() =>
            {
                token.ThrowIfCancellationRequested();
                return InitializeController(ViewModel?.CurrentController ?? MaaControllerTypes.Adb, logConfig: false);
            }, token: token, name: "截图控制器检测", catchException: true, shouldLog: false, noMessage: true);

            var displayShortSide = Interface?.Controller?.Find(c => c.Type != null && c.Type.Equals(ViewModel?.CurrentController.ToJsonKey(), StringComparison.OrdinalIgnoreCase))?.DisplayShortSide;
            var displayLongSide = Interface?.Controller?.Find(c => c.Type != null && c.Type.Equals(ViewModel?.CurrentController.ToJsonKey(), StringComparison.OrdinalIgnoreCase))?.DisplayLongSide;
            var displayRaw = Interface?.Controller?.Find(c => c.Type != null && c.Type.Equals(ViewModel?.CurrentController.ToJsonKey(), StringComparison.OrdinalIgnoreCase))?.DisplayRaw;

            if (displayLongSide != null && displayShortSide == null && displayRaw == null)
                controller.SetOption_ScreenshotTargetLongSide(Convert.ToInt32(displayLongSide.Value));
            if (displayShortSide != null && displayLongSide == null && displayRaw == null)
                controller.SetOption_ScreenshotTargetShortSide(Convert.ToInt32(displayShortSide.Value));
            if (displayRaw != null && displayShortSide == null && displayLongSide == null)
                controller.SetOption_ScreenshotUseRawSize(displayRaw.Value);
        }
        catch (Exception ex)
        {
            LoggerHelper.Warning($"截图控制器初始化失败：{ex.Message}");
            try
            {
                controller?.Dispose();
            }
            catch (Exception disposeEx)
            {
                LoggerHelper.Warning($"释放截图控制器失败：{disposeEx.Message}");
            }
            return null;
        }
        try
        {
            token.ThrowIfCancellationRequested();
            var linkStatus = controller.LinkStart().Wait();
            if (linkStatus != MaaJobStatus.Succeeded)
            {
                controller.Dispose();
                return null;
            }

            return controller;
        }
        catch (Exception ex)
        {
            LoggerHelper.Warning($"截图控制器连接失败：{ex.Message}");
            return null;
        }
    }

    private async Task<MaaTasker?> InitializeScreenshotTaskerAsync(CancellationToken token)
    {
        if (!UseSeparateScreenshotTasker)
            return MaaTasker;

        if (Design.IsDesignMode)
            return null;

        MaaResource? maaResource = null;
        try
        {
            // var currentResource = ViewModel?.CurrentResources
            //     .FirstOrDefault(c => c.Name == ViewModel?.CurrentResource);
            // var resources = currentResource?.ResolvedPath ?? currentResource?.Path ?? [];
            // resources = resources.Select(Path.GetFullPath).ToList();

            var resources = new List<string>();
            var controllerType = ViewModel?.CurrentController ?? MaaControllerTypes.Adb;
            var controllerName = controllerType.ToJsonKey();
            var controllerConfig = Interface?.Controller?.FirstOrDefault(c =>
                c.Type != null && c.Type.Equals(controllerName, StringComparison.OrdinalIgnoreCase));

            if (controllerConfig?.AttachResourcePath != null)
            {
                var attachedPaths = MaaInterface.ReplacePlaceholder(controllerConfig.AttachResourcePath, AppPaths.DataRoot);
                if (attachedPaths != null)
                {
                    resources.AddRange(attachedPaths.Select(Path.GetFullPath));
                }
            }

            maaResource = await TaskManager.RunTaskAsync(() =>
            {
                token.ThrowIfCancellationRequested();
                if (resources.Count > 0)
                {
                    return new MaaResource(resources);
                }
                return new MaaResource();
            }, token: token, name: "截图资源检测", catchException: true, shouldLog: false, noMessage: true);
        }
        catch (Exception ex)
        {
            LoggerHelper.Warning($"截图任务资源初始化失败：{ex.Message}");
            return null;
        }

        MaaController controller = null;
        try
        {
            controller = await TaskManager.RunTaskAsync(() =>
            {
                token.ThrowIfCancellationRequested();
                return InitializeController(ViewModel?.CurrentController ?? MaaControllerTypes.Adb, logConfig: false);
            }, token: token, name: "截图控制器检测", catchException: true, shouldLog: false, noMessage: true);

            var displayShortSide = Interface?.Controller?.Find(c => c.Type != null && c.Type.Equals(ViewModel?.CurrentController.ToJsonKey(), StringComparison.OrdinalIgnoreCase))?.DisplayShortSide;
            var displayLongSide = Interface?.Controller?.Find(c => c.Type != null && c.Type.Equals(ViewModel?.CurrentController.ToJsonKey(), StringComparison.OrdinalIgnoreCase))?.DisplayLongSide;
            var displayRaw = Interface?.Controller?.Find(c => c.Type != null && c.Type.Equals(ViewModel?.CurrentController.ToJsonKey(), StringComparison.OrdinalIgnoreCase))?.DisplayRaw;

            if (displayLongSide != null && displayShortSide == null && displayRaw == null)
                controller.SetOption_ScreenshotTargetLongSide(Convert.ToInt32(displayLongSide.Value));
            if (displayShortSide != null && displayLongSide == null && displayRaw == null)
                controller.SetOption_ScreenshotTargetShortSide(Convert.ToInt32(displayShortSide.Value));
            if (displayRaw != null && displayShortSide == null && displayLongSide == null)
                controller.SetOption_ScreenshotUseRawSize(displayRaw.Value);
        }
        catch (Exception ex)
        {
            LoggerHelper.Warning($"截图任务控制器初始化失败：{ex.Message}");
            return null;
        }

        try
        {
            token.ThrowIfCancellationRequested();

            var tasker = new MaaTasker
            {
                Controller = controller,
                Resource = maaResource,
                Toolkit = MaaProcessor.Toolkit,
                Global = MaaProcessor.Global,
                DisposeOptions = DisposeOptions.All,
            };

            // ConfigureScreenshotTasker(tasker);

            var linkStatus = tasker.Controller?.LinkStart().Wait();
            if (linkStatus != MaaJobStatus.Succeeded)
            {
                tasker.Dispose();
                return null;
            }

            return tasker;
        }
        catch (Exception ex)
        {
            LoggerHelper.Warning($"截图任务执行器初始化失败：{ex.Message}");
            return null;
        }
    }

    private void ConfigureScreenshotTasker(MaaTasker tasker)
    {
        var logDir = Path.Combine(AppPaths.LogsDirectory, "log_screencap");
        // if (!Directory.Exists(logDir))
        //     Directory.CreateDirectory(logDir);
        LoggerHelper.Info("截图日志目录：" + logDir);
        tasker.Global.SetOption_LogDir(logDir);
    }

    async private Task<(MaaTasker?, bool, bool)> InitializeMaaTasker(CancellationToken token) // 添加 async 和 token
    {
        var InvalidResource = false;
        var ShouldRetry = true;
        AutoInitDictionary.Clear();
        LoggerHelper.Info(LangKeys.LoadingResources.ToLocalization());

        if (Design.IsDesignMode)
        {
            return (null, false, false);
        }
        try
        {
            var preTaskExecuted = await RunPreTasksAsync(token);
            if (preTaskExecuted && ViewModel?.CurrentController != MaaControllerTypes.PlayCover && ViewModel?.CurrentDevice == null)
            {
                await Task.Run(() => ViewModel.AutoDetectDevice(token, showToast: false), token);
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            LoggerHelper.Error("执行 PI pretask 失败", ex);
            AddLog($"pretask failed: {ex.Message}", Brushes.OrangeRed, changeColor: false);
            return (null, true, false);
        }
        MaaResource maaResource = null;
        try
        {
            var currentResource = ViewModel?.CurrentResources
                .FirstOrDefault(c => c.Name == ViewModel?.CurrentResource);
            // 优先使用 ResolvedPath（运行时路径），如果没有则使用 Path
            var resources = currentResource?.ResolvedPath ?? currentResource?.Path ?? [];
            resources = resources.Select(Path.GetFullPath).ToList();

            var controllerType = ViewModel?.CurrentController ?? MaaControllerTypes.Adb;
            var controllerName = controllerType.ToJsonKey();
            var controllerConfig = Interface?.Controller?.FirstOrDefault(c =>
                c.Type != null && c.Type.Equals(controllerName, StringComparison.OrdinalIgnoreCase));

            if (controllerConfig?.AttachResourcePath != null)
            {
                var attachedPaths = MaaInterface.ReplacePlaceholder(controllerConfig.AttachResourcePath, AppPaths.DataRoot);
                if (attachedPaths != null)
                {
                    resources.AddRange(attachedPaths.Select(Path.GetFullPath));
                }
            }

            LoggerHelper.Info($"资源路径：{string.Join(",", resources)}");


            maaResource = await TaskManager.RunTaskAsync(() =>
            {
                token.ThrowIfCancellationRequested();
                var resource = new MaaResource();
                var gpuOption = Instances.PerformanceUserControlModel.GpuOption;
                Instances.PerformanceUserControlModel.ChangeGpuOption(resource, gpuOption);

                foreach (var resourcePath in resources)
                {
                    token.ThrowIfCancellationRequested();
                    var loadJob = resource.AppendBundle(resourcePath);
                    if (loadJob.Wait() != MaaJobStatus.Succeeded)
                    {
                        throw new InvalidOperationException($"加载资源失败：{resourcePath}");
                    }
                }

                // PI v2.6.0 要求 hash 只基于 resource.path，必须在 attach_resource_path 之前校验。
                if (!string.IsNullOrWhiteSpace(currentResource?.Hash))
                {
                    var actualHash = resource.Hash;
                    if (!string.Equals(actualHash, currentResource.Hash, StringComparison.OrdinalIgnoreCase))
                    {
                        var message = $"资源完整性校验不匹配：expected={currentResource.Hash}, actual={actualHash}";
                        LoggerHelper.Warning(message);
                        AddLog(message, Brushes.OrangeRed, changeColor: false);
                        ToastHelper.Warn(message);
                    }
                }

                return resource;
            }, token: token, name: "资源检测", catchException: true, shouldLog: false, handleError: exception =>
            {
                HandleInitializationError(exception, LangKeys.LoadResourcesFailed.ToLocalization(), LangKeys.LoadResourcesFailedDetail.ToLocalization());
                AddLog(LangKeys.LoadResourcesFailed.ToLocalization(), Brushes.OrangeRed, changeColor: false);
                InvalidResource = true;
                throw exception;
            });

            LoggerHelper.Info(
                $"GPU acceleration: {(Instances.PerformanceUserControlModel.GpuOption.IsDirectML ? Instances.PerformanceUserControlModel.GpuOption.Adapter.AdapterName : Instances.PerformanceUserControlModel.GpuOption.Device.ToString())}{(Instances.PerformanceUserControlModel.GpuOption.IsDirectML ? $",Adapter Id: {Instances.PerformanceUserControlModel.GpuOption.Adapter.AdapterId}" : "")}");

        }
        catch (OperationCanceledException)
        {
            ShouldRetry = false;
            LoggerHelper.Warning("资源加载已取消。");
            return (null, InvalidResource, ShouldRetry);
        }
        catch (MaaJobStatusException ex)
        {
            ShouldRetry = false;
            TelemetryService.RecordTaskFailure(InstanceId, "resource_initialization_failed", "resource_load", ex);
            return (null, InvalidResource, ShouldRetry);
        }
        catch (Exception e)
        {
            ShouldRetry = false;
            LoggerHelper.Error("资源初始化失败", e);
            TelemetryService.RecordTaskFailure(InstanceId, "resource_initialization_failed", "resource_load", e);
            return (null, InvalidResource, ShouldRetry);
        }

        // 初始化控制器部分同理
        MaaController controller = null;
        try
        {
            controller = await TaskManager.RunTaskAsync(() =>
            {
                token.ThrowIfCancellationRequested();
                return InitializeController(ViewModel?.CurrentController ?? MaaControllerTypes.Adb, logConfig: true);
            }, token: token, name: "控制器检测", catchException: true, shouldLog: false, handleError: exception => HandleInitializationError(exception,
                LangKeys.ConnectingEmulatorOrWindow.ToLocalization()
                    .FormatWith((ViewModel?.CurrentController ?? MaaControllerTypes.Adb) == MaaControllerTypes.Adb
                        ? LangKeys.Emulator.ToLocalization()
                        : LangKeys.Window.ToLocalization()), true,
                LangKeys.InitControllerFailed.ToLocalization(),
                showToast: !_suppressConnectionAttemptErrorToast));

            if (controller == null)
            {
                LoggerHelper.Warning("控制器初始化结果为空，已中止本次连接尝试。");
                TelemetryService.RecordTaskFailure(InstanceId, "controller_initialization_failed", "controller", "null_result");
                return (null, InvalidResource, ShouldRetry);
            }

            var displayShortSide = Interface?.Controller?.Find(c => c.Type != null && c.Type.Equals(ViewModel?.CurrentController.ToJsonKey(), StringComparison.OrdinalIgnoreCase))?.DisplayShortSide;

            var displayLongSide = Interface?.Controller?.Find(c => c.Type != null && c.Type.Equals(ViewModel?.CurrentController.ToJsonKey(), StringComparison.OrdinalIgnoreCase))?.DisplayLongSide;
            var displayRaw = Interface?.Controller?.Find(c => c.Type != null && c.Type.Equals(ViewModel?.CurrentController.ToJsonKey(), StringComparison.OrdinalIgnoreCase))?.DisplayRaw;
            if (displayLongSide != null && displayShortSide == null && displayRaw == null)
                controller.SetOption_ScreenshotTargetLongSide(Convert.ToInt32(displayLongSide.Value));
            if (displayShortSide != null && displayLongSide == null && displayRaw == null)
                controller.SetOption_ScreenshotTargetShortSide(Convert.ToInt32(displayShortSide.Value));
            if (displayRaw != null && displayShortSide == null && displayLongSide == null)
                controller.SetOption_ScreenshotUseRawSize(displayRaw.Value);
        }
        catch (OperationCanceledException)
        {
            LoggerHelper.Warning("控制器初始化已取消。");
            return (null, InvalidResource, ShouldRetry);
        }
        catch (MaaException ex)
        {
            TelemetryService.RecordTaskFailure(InstanceId, "controller_initialization_failed", "controller", ex);
            return (null, InvalidResource, ShouldRetry); // 控制器异常可以重试
        }
        catch (Exception e)
        {
            LoggerHelper.Error("控制器初始化失败", e);
            TelemetryService.RecordTaskFailure(InstanceId, "controller_initialization_failed", "controller", e);
            return (null, InvalidResource, ShouldRetry); // 控制器错误可以重试
        }

        try
        {
            token.ThrowIfCancellationRequested();


            var tasker = new MaaTasker
            {
                Controller = controller,
                Resource = maaResource,
                Toolkit = Toolkit,
                Global = Global,
                DisposeOptions = DisposeOptions.All,
            };

            // 尝试连接控制器，验证连接是否成功
            // 这对于 Win32 控制器特别重要，因为当 HWnd 为 IntPtr.Zero 时，
            // MaaWin32Controller 创建成功但LinkStart 会失败
            MaaJobStatus? linkStatus;
            try
            {
                linkStatus = tasker.Controller?.LinkStart().Wait();
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                var fallbackScreenCap = MaaAdbConnectionFallback.GetFallbackScreenCap(Config.AdbDevice.ScreenCap);
                if (controller is MaaAdbController && fallbackScreenCap != Config.AdbDevice.ScreenCap)
                {
                    LoggerHelper.Warning(
                        $"截图方式 {Config.AdbDevice.ScreenCap} 连接失败，回退到 {fallbackScreenCap} 后重试：{ex.Message}");
                    tasker.Dispose();
                    Config.AdbDevice.ScreenCap = fallbackScreenCap;
                    controller = InitializeController(MaaControllerTypes.Adb, logConfig: true);
                    tasker = new MaaTasker
                    {
                        Controller = controller,
                        Resource = maaResource,
                        Toolkit = Toolkit,
                        Global = Global,
                        DisposeOptions = DisposeOptions.All,
                    };
                    linkStatus = tasker.Controller?.LinkStart().Wait();
                }
                else
                {
                    TelemetryService.RecordTaskFailure(InstanceId, "controller_link_start_failed", "controller", ex);
                    throw;
                }
            }

            if (linkStatus != MaaJobStatus.Succeeded)
            {
                var fallbackScreenCap = MaaAdbConnectionFallback.GetFallbackScreenCap(Config.AdbDevice.ScreenCap);
                if (controller is MaaAdbController && fallbackScreenCap != Config.AdbDevice.ScreenCap)
                {
                    LoggerHelper.Warning(
                        $"截图方式 {Config.AdbDevice.ScreenCap} 连接返回失败，回退到 {fallbackScreenCap} 后重试");
                    tasker.Dispose();
                    Config.AdbDevice.ScreenCap = fallbackScreenCap;
                    controller = InitializeController(MaaControllerTypes.Adb, logConfig: true);
                    tasker = new MaaTasker
                    {
                        Controller = controller,
                        Resource = maaResource,
                        Toolkit = Toolkit,
                        Global = Global,
                        DisposeOptions = DisposeOptions.All,
                    };
                    linkStatus = tasker.Controller?.LinkStart().Wait();
                }
            }

            if (linkStatus != MaaJobStatus.Succeeded)
            {
                LoggerHelper.Warning($"控制器 LinkStart 失败：状态={linkStatus}");
                tasker.Dispose();
                TelemetryService.RecordTaskFailure(InstanceId, "controller_link_start_failed", "controller", linkStatus.ToString());
                return (null, InvalidResource, ShouldRetry);
            }

            tasker.Releasing += (_, _) =>
            {
                tasker.Callback -= HandleCallBack;
            };

            try
            {
                var tempMFADir = AppPaths.TempMfaDirectory;
                if (Directory.Exists(tempMFADir))
                    Directory.Delete(tempMFADir, true);

                var tempMaaDir = AppPaths.TempMaaFwDirectory;
                if (Directory.Exists(tempMaaDir))
                    Directory.Delete(tempMaaDir, true);

                var tempResDir = AppPaths.TempResourceDirectory;
                if (Directory.Exists(tempResDir))
                    Directory.Delete(tempResDir, true);
            }
            catch (Exception e)
            {
                LoggerHelper.Error($"清理临时目录失败：reason={e.Message}", e);
            }

            RegisterCustomRecognitionsAndActions(tasker);
            ViewModel?.SetConnected(true);
            //  tasker.Utility.SetOption_Recording(ConfigurationManager.Maa.GetValue(ConfigurationKeys.Recording, false));
            tasker.Global.SetOption_SaveDraw(ConfigurationManager.Maa.GetValue(ConfigurationKeys.SaveDraw, false));
            tasker.Global.SetOption(GlobalOption.SaveOnError, ConfigurationManager.Maa.GetValue(ConfigurationKeys.SaveOnError, true));
            tasker.Global.SetOption_DebugMode(ConfigurationManager.Maa.GetValue(ConfigurationKeys.ShowHitDraw, false));
            LoggerHelper.Info("MaaFW 调试模式：" + ConfigurationManager.Maa.GetValue(ConfigurationKeys.ShowHitDraw, false));
            // The Android native task runner invokes node callbacks while its action
            // lock is held. Crossing that callback into Mono can suspend the Avalonia
            // process before StartApp/touch reaches the controller, even when the
            // managed handler immediately queues its work. Android gets task state
            // from the queued MaaJob and video from the Shizuku display backend, so it
            // must not subscribe to this synchronous native callback stream.
            if (!OperatingSystem.IsAndroid())
                tasker.Callback += HandleCallBack;
            ResetScreencapFailureLogFlags();
            return (tasker, InvalidResource, ShouldRetry);
        }
        catch (OperationCanceledException)
        {
            LoggerHelper.Warning("任务执行器初始化已取消。");
            return (null, InvalidResource, ShouldRetry);
        }
        catch (MaaException ex)
        {
            TelemetryService.RecordTaskFailure(InstanceId, "tasker_initialization_failed", "tasker", ex);
            return (null, InvalidResource, ShouldRetry);
        }
        catch (Exception e)
        {
            LoggerHelper.Error("任务执行器初始化失败", e);
            TelemetryService.RecordTaskFailure(InstanceId, "tasker_initialization_failed", "tasker", e);
            return (null, InvalidResource, ShouldRetry);
        }

    }
// public void HandleControllerCallBack(object? sender, MaaCallbackEventArgs args)
// {
//     var message = args.Message;
//     if (message == MaaMsg.Controller.Action.Failed)
//     {
//         HandleScreencapFailure(true);
//     }
// }

    public void HandleCallBack(object? sender, MaaCallbackEventArgs args)
    {
        _recoveryMonitor.RecordCallback(_recoveryClock.Elapsed);
        if (OperatingSystem.IsAndroid())
        {
            // MaaFramework invokes callbacks synchronously while some native action
            // locks are still held. Keep the Android native callback boundary free of
            // UI, telemetry, and reverse Tasker calls; otherwise Action.Starting can
            // deadlock the task thread and eventually ANR the Avalonia main thread.
            // MaaCallbackEventArgs owns managed strings, so copying it is sufficient.
            var copiedArgs = new MaaCallbackEventArgs(args.Message, args.Details, args.HandleType);
            var copiedSender = sender is MaaTasker ? sender : MaaTasker;
            _ = Task.Run(() =>
            {
                try
                {
                    HandleCallBackCore(copiedSender, copiedArgs);
                }
                catch (Exception ex)
                {
                    LoggerHelper.Warning($"处理 Android MaaFramework 回调时发生错误：{ex.Message}");
                }
            });
            return;
        }

        HandleCallBackCore(sender, args);
    }

    private void HandleCallBackCore(object? sender, MaaCallbackEventArgs args)
    {
        JObject jObject;
        try
        {
            jObject = JObject.Parse(args.Details);
        }
        catch
        {
            jObject = new JObject();
        }

        var callbackName = jObject["name"]?.ToString() ?? string.Empty;
        if (args.Message.StartsWith(MaaMsg.Node.Action.Succeeded, StringComparison.Ordinal))
        {
            var details = jObject["action_details"];
            var action = details?["action"]?.ToString() ?? string.Empty;
            if (action == "Click")
            {
                var box = details?["box"] as JArray;
                var x = box is { Count: >= 2 } ? (int)Math.Round(box[0].Value<double>()) : 0;
                var y = box is { Count: >= 2 } ? (int)Math.Round(box[1].Value<double>()) : 0;
                _recoveryMonitor.FeedAction(callbackName, action, x, y, _recoveryClock.Elapsed);
            }
        }
        if (args.Message == "Node.PipelineNode.Failed" && Volatile.Read(ref _activeQueueTask) is { } active)
            active.LastFailedNode = callbackName;
        var shouldTraceNodeEvent = ShouldTraceNodeEvent(jObject, args.Message);
        if (CancellationTokenSource?.IsCancellationRequested != true
            && (shouldTraceNodeEvent || args.Message.Equals("Node.PipelineNode.Starting", StringComparison.Ordinal)))
        {
            TelemetryService.RecordNodeEvent(InstanceId, args.Message, args.Details, shouldTraceNodeEvent);
        }

        var showHitDraw = Instances.GameSettingsUserControlModel.ShowHitDraw;
        var hasFocus = jObject["focus"] is
            { Type: not JTokenType.Null and not JTokenType.Undefined };
        MaaTasker? tasker = sender as MaaTasker;
        if ((showHitDraw || hasFocus) && tasker == null)
        {
            // MaaContext.Tasker is a native reverse lookup. During Action.Starting,
            // MaaFramework still owns the action lock, so performing that lookup from
            // its callback re-enters the tasker and deadlocks before the controller
            // receives StartApp/touch calls. The processor already owns the exact
            // tasker for this run; use that managed reference instead.
            tasker = MaaTasker;
        }

        if (tasker != null && showHitDraw)
        {
            var name = jObject["name"]?.ToString() ?? string.Empty;
            if (args.Message.StartsWith(MaaMsg.Node.Recognition.Succeeded) || args.Message.StartsWith(MaaMsg.Node.Action.Succeeded))
            {
                if (jObject["reco_id"] != null)
                {
                    var recoId = Convert.ToInt64(jObject["reco_id"]?.ToString() ?? string.Empty);
                    if (recoId > 0)
                    {
                        Bitmap? bitmapToSet = null;
                        global::Avalonia.Rect? drawRect = null;
                        try
                        {
                            using var rect = new MaaRectBuffer();
                            using var imageBuffer = new MaaImageBuffer();
                            // 预览自行绘制命中框，只读取原图和矩形。
                            var found = tasker.GetRecognitionDetail(recoId, out _, out _, out var hit,
                                rect, out _, imageBuffer, null);
                            var bitmap = found ? imageBuffer.ToBitmap() : null;
                            if (bitmap != null)
                            {
                                if (hit)
                                {
                                    drawRect = new global::Avalonia.Rect(rect.X, rect.Y, rect.Width, rect.Height);
                                }
                                bitmapToSet = bitmap;
                            }
                        }
                        catch (Exception ex)
                        {
                            LoggerHelper.Warning($"处理回调识别信息时发生错误：{ex.Message}");
                            bitmapToSet?.Dispose();
                            bitmapToSet = null;
                        }


                        if (bitmapToSet != null)
                        {
                            var finalBitmap = bitmapToSet;
                            var finalDrawRect = drawRect;
                            DispatcherHelper.PostOnMainThread(() =>
                            {
                                if (MaaProcessorManager.Instance.Current == this)
                                {
                                    var imageToSet = finalBitmap;
                                    if (finalDrawRect.HasValue)
                                    {
                                        var newBitmap = finalBitmap.DrawRectangle(finalDrawRect.Value, Brushes.LightGreen, 1.5f);
                                        // 如果 DrawRectangle 返回了新的 Bitmap，释放原始的
                                        if (!ReferenceEquals(newBitmap, finalBitmap))
                                        {
                                            finalBitmap.Dispose();
                                        }
                                        imageToSet = newBitmap;
                                    }

                                    // 释放旧的截图
                                    var oldImage = Instances.ScreenshotViewModel.ScreenshotImage;
                                    Instances.ScreenshotViewModel.ScreenshotImage = imageToSet;
                                    Instances.ScreenshotViewModel.TaskName = name;
                                    oldImage?.Dispose();
                                }
                                else
                                {
                                    finalBitmap.Dispose();
                                }
                            });
                        }
                    }
                }

                if (jObject["action_id"] != null)
                {
                    var actionId = Convert.ToInt64(jObject["action_id"]?.ToString() ?? string.Empty);
                    if (actionId > 0)
                    {
                        Bitmap? bitmapToSet = null;
                        global::Avalonia.Rect? drawRect = null;
                        try
                        {
                            // 使用 using 确保资源正确释放
                            using var rect = new MaaRectBuffer();
                            using var imageBuffer = new MaaImageBuffer();
                            tasker.GetCachedImage(imageBuffer);
                            var bitmap = imageBuffer.ToBitmap();
                            tasker.GetActionDetail(actionId, out _, out _, rect, out var isSucceeded, out _);
                            if (bitmap != null)
                            {
                                if (isSucceeded)
                                {
                                    drawRect = new global::Avalonia.Rect(rect.X, rect.Y, rect.Width, rect.Height);
                                }
                                bitmapToSet = bitmap;
                            }
                        }
                        catch (Exception ex)
                        {
                            LoggerHelper.Warning($"处理回调动作信息时发生错误：{ex.Message}");
                            bitmapToSet?.Dispose();
                            bitmapToSet = null;
                        }


                        if (bitmapToSet != null)
                        {
                            var finalBitmap = bitmapToSet;
                            var finalDrawRect = drawRect;
                            DispatcherHelper.PostOnMainThread(() =>
                            {
                                if (MaaProcessorManager.Instance.Current == this)
                                {
                                    var imageToSet = finalBitmap;
                                    if (finalDrawRect.HasValue)
                                    {
                                        var newBitmap = finalBitmap.DrawRectangle(finalDrawRect.Value, Brushes.LightGreen, 1.5f);
                                        // 如果 DrawRectangle 返回了新的 Bitmap，释放原始的
                                        if (!ReferenceEquals(newBitmap, finalBitmap))
                                        {
                                            finalBitmap.Dispose();
                                        }
                                        imageToSet = newBitmap;
                                    }

                                    // 释放旧的截图
                                    var oldImage = Instances.ScreenshotViewModel.ScreenshotImage;
                                    Instances.ScreenshotViewModel.ScreenshotImage = imageToSet;
                                    Instances.ScreenshotViewModel.TaskName = name;
                                    oldImage?.Dispose();
                                }
                                else
                                {
                                    finalBitmap.Dispose();
                                }
                            });
                        }
                    }
                }
            }
        }

        // MaaFramework includes `focus: null` in ordinary node callbacks. Treating
        // the mere presence of that field as an active focus makes Action.Starting
        // call back into GetCachedImage while the native action lock is held. The
        // Android tasker then deadlocks before StartApp reaches the controller.
        if (hasFocus)
        {
            _focusHandler ??= new FocusHandler(AutoInitDictionary, ViewModel!);
            _focusHandler.UpdateDictionary(AutoInitDictionary);

            // 普通文字日志不取图。同一条消息的多个图片占位符共用这一帧。
            var image = new Lazy<MaaImageBuffer?>(() => ReadFocusImage(tasker, jObject));
            try
            {
                _focusHandler.DisplayFocusLazy(jObject, args.Message, args.Details, () => image.Value);
            }
            finally
            {
                if (image.IsValueCreated)
                    image.Value?.Dispose();
            }
        }
    }

    private static MaaImageBuffer? ReadFocusImage(MaaTasker? tasker, JObject details)
    {
        if (tasker == null) return null;
        var image = new MaaImageBuffer();
        try
        {
            if (long.TryParse(details["reco_id"]?.ToString(), out var id) && id > 0)
            {
                try
                {
                    // 这里只需要原图，不复制命中框和绘制图列表。
                    if (tasker.GetRecognitionDetail(id, out _, out _, out _, null, out _, image, null)
                        && !image.IsInvalid && !image.IsEmpty)
                        return image;
                }
                catch (Exception ex)
                {
                    LoggerHelper.Warning($"读取焦点识别图片失败：{ex.Message}");
                }
            }
            if (tasker.GetCachedImage(image))
                return image;
        }
        catch (Exception ex)
        {
            LoggerHelper.Warning($"读取焦点截图失败：{ex.Message}");
        }
        image.Dispose();
        return null;
    }

    private void HandleInitializationError(Exception e,
        string message,
        bool hasWarning = false,
        string waringMessage = "",
        bool showToast = true)
    {
        if (showToast)
            ToastHelper.Error(message);
        if (hasWarning)
            LoggerHelper.Warning(waringMessage);
        LoggerHelper.Error($"初始化控制器失败：message={message}, reason={e.Message}", e);
    }

    private void HandleInitializationError(Exception e,
        string title,
        string message,
        bool hasWarning = false,
        string waringMessage = "",
        bool showToast = true)
    {
        if (showToast)
            ToastHelper.Error(title, message);
        if (hasWarning)
            LoggerHelper.Warning(waringMessage);
        LoggerHelper.Error($"初始化控制器失败：title={title}, message={message}, reason={e.Message}", e);
    }

    private MaaController InitializeController(MaaControllerTypes controllerType, bool logConfig)
    {
        ConnectToMAA(logConfig);

        var platformController = PlatformControllerFactory.TryCreate(controllerType);
        if (platformController != null)
        {
            if (logConfig)
                LoggerHelper.Info($"当前平台已接管控制器：{platformController.GetType().Name}");
            return platformController;
        }

        // 对于 Win32 和 Gamepad 控制器，检查管理员权限
        if (OperatingSystem.IsWindows() && (controllerType == MaaControllerTypes.Win32 || controllerType == MaaControllerTypes.Gamepad))
        {
            if (!CheckTargetProcessAdminPermission())
            {
                throw new MaaException("目标进程以管理员权限运行，需要以管理员身份运行本程序");
            }
        }

        switch (controllerType)
        {
            case MaaControllerTypes.Adb:
                if (logConfig)
                {
                    LoggerHelper.Info($"设备名称：{Config.AdbDevice.Name}");
                    LoggerHelper.Info($"ADB 路径：{Config.AdbDevice.AdbPath}");
                    LoggerHelper.Info($"ADB 序列号：{Config.AdbDevice.AdbSerial}");
                    LoggerHelper.Info($"截图模式：{Config.AdbDevice.ScreenCap}");
                    LoggerHelper.Info($"输入模式：{Config.AdbDevice.Input}");
                    LoggerHelper.Info($"控制器配置：{Config.AdbDevice.Config}");
                }

                if (!AdbControllerTargetValidator.IsReady(
                        Config.AdbDevice.AdbPath,
                        Config.AdbDevice.AdbSerial,
                        out var invalidTargetReason))
                {
                    LoggerHelper.Warning(invalidTargetReason);
                    throw new InvalidOperationException(invalidTargetReason);
                }

                var screenCap = Config.AdbDevice.ScreenCap;
                var agentPath = ResolveMaaAgentBinaryPath();
                if (logConfig)
                    LoggerHelper.Info($"MaaAgentBinary 路径：{agentPath}");

                try
                {
                    return new MaaAdbController(
                        Config.AdbDevice.AdbPath,
                        Config.AdbDevice.AdbSerial,
                        screenCap, Config.AdbDevice.Input,
                        MaaAdbConnectionFallback.WithIsolatedRecovery(Config.AdbDevice.Config, Config.AdbDevice.AdbSerial),
                        agentPath
                    );
                }
                catch (Exception ex) when (MaaAdbConnectionFallback.GetFallbackScreenCap(screenCap) != screenCap)
                {
                    var fallbackScreenCap = MaaAdbConnectionFallback.GetFallbackScreenCap(screenCap);
                    LoggerHelper.Warning(
                        $"截图方式 {screenCap} 初始化失败，回退到 {fallbackScreenCap} 后重试：{ex.Message}");
                    Config.AdbDevice.ScreenCap = fallbackScreenCap;

                    return new MaaAdbController(
                        Config.AdbDevice.AdbPath,
                        Config.AdbDevice.AdbSerial,
                        fallbackScreenCap, Config.AdbDevice.Input,
                        MaaAdbConnectionFallback.WithIsolatedRecovery(Config.AdbDevice.Config, Config.AdbDevice.AdbSerial),
                        agentPath
                    );
                }

            case MaaControllerTypes.PlayCover:
                if (logConfig)
                {
                    LoggerHelper.Info($"PlayCover 地址：{Config.PlayCover.PlayCoverAddress}");
                    LoggerHelper.Info($"PlayCover BundleId：{Config.PlayCover.UUID}");
                }

                return new MaaPlayCoverController(Config.PlayCover.PlayCoverAddress, Config.PlayCover.UUID);

            case MaaControllerTypes.MacOS:
                if (logConfig)
                {
                    LoggerHelper.Info("当前控制器类型：MacOS");
                    LoggerHelper.Info($"窗口名称：{Config.MacOSWindow.Name}");
                    LoggerHelper.Info($"窗口 ID：{Config.MacOSWindow.WindowId}");
                    LoggerHelper.Info($"截图模式：{Config.MacOSWindow.ScreenCap}");
                    LoggerHelper.Info($"输入模式：{Config.MacOSWindow.Input}");
                }

                return new MaaMacOSController(
                    Config.MacOSWindow.WindowId,
                    Config.MacOSWindow.ScreenCap,
                    Config.MacOSWindow.Input,
                    Config.MacOSWindow.Link,
                    Config.MacOSWindow.Check);

            case MaaControllerTypes.WlRoots:
                if (logConfig)
                {
                    LoggerHelper.Info("当前控制器类型：WlRoots");
                    LoggerHelper.Info($"Wayland Socket：{Config.WlRoots.SocketPath}");
                    LoggerHelper.Info($"使用 Win32 VK 键码：{Config.WlRoots.UseWin32VirtualKeyCodes}");
                }

                return new MaaWlRootsController(
                    Config.WlRoots.SocketPath,
                    Config.WlRoots.UseWin32VirtualKeyCodes,
                    Config.WlRoots.Link,
                    Config.WlRoots.Check);

            case MaaControllerTypes.Gamepad:
                if (logConfig)
                {
                    LoggerHelper.Info("当前控制器类型：Gamepad");
                    LoggerHelper.Info($"窗口名称：{Config.DesktopWindow.Name}");
                    LoggerHelper.Info($"窗口句柄：{Config.DesktopWindow.HWnd}");
                    LoggerHelper.Info($"截图模式：{Config.Gamepad.ScreenCap}");
                    LoggerHelper.Info($"手柄类型：{Config.Gamepad.Type}");
                }

                return new MaaGamepadController(Config.DesktopWindow.HWnd, Config.Gamepad.Type,
                    Config.Gamepad.ScreenCap, Config.DesktopWindow.Link, Config.DesktopWindow.Check);

            case MaaControllerTypes.Win32:
            default:
                if (logConfig)
                {
                    LoggerHelper.Info($"窗口名称：{Config.DesktopWindow.Name}");
                    LoggerHelper.Info($"窗口句柄：{Config.DesktopWindow.HWnd}");
                    LoggerHelper.Info($"截图模式：{Config.DesktopWindow.ScreenCap}");
                    LoggerHelper.Info($"鼠标输入：{Config.DesktopWindow.Mouse}");
                    LoggerHelper.Info($"键盘输入：{Config.DesktopWindow.KeyBoard}");
                    LoggerHelper.Info($"连接方式：{Config.DesktopWindow.Link}");
                    LoggerHelper.Info($"检查方式：{Config.DesktopWindow.Check}");
                }

                return new MaaWin32Controller(
                    Config.DesktopWindow.HWnd,
                    Config.DesktopWindow.ScreenCap, Config.DesktopWindow.Mouse, Config.DesktopWindow.KeyBoard,
                    Config.DesktopWindow.Link,
                    Config.DesktopWindow.Check);
        }
    }

    private static string ResolveMaaAgentBinaryPath()
    {
        var candidates = new[]
        {
            Path.Combine(AppPaths.InstallRoot, "runtimes", "libs", "MaaAgentBinary"),
            Path.Combine(AppPaths.InstallRoot, "MaaAgentBinary"),
            Path.Combine(AppPaths.InstallRoot, "libs", "MaaAgentBinary"),
        };

        return candidates.FirstOrDefault(Directory.Exists) ?? candidates[0];
    }


    public static bool CheckInterface(out string Name, out string NameFallBack, out string Version, out string CustomTitle, out string CustomTitleFallBack)
    {
        // 支持 interface.json 和 interface.jsonc
        if (GetInterfaceFilePath() == null)
        {
            LoggerHelper.Info("未找到界面资源定义文件，准备生成默认 interface.json");
            Interface = new MaaInterface
            {
                Version = "1.0",
                Name = "Debug",
                Task = [],
                Resource =
                [
                    new MaaInterface.MaaInterfaceResource()
                    {
                        Name = "默认",
                        Path =
                        [
                            "{PROJECT_DIR}/resource/base",
                        ],
                    },
                ],
                Option = new Dictionary<string, MaaInterface.MaaInterfaceOption>
                {
                    {
                        "测试", new MaaInterface.MaaInterfaceOption()
                        {
                            Cases =
                            [

                                new MaaInterface.MaaInterfaceOptionCase
                                {
                                    Name = "测试1",
                                    PipelineOverride = new Dictionary<string, JToken>()
                                },
                                new MaaInterface.MaaInterfaceOptionCase
                                {
                                    Name = "测试2",
                                    PipelineOverride = new Dictionary<string, JToken>()
                                }
                            ]
                        }
                    }
                }
            };
            string resourceDir = Path.Combine(AppPaths.ResourceDirectory, "base");
            if (!Directory.Exists(resourceDir))
                Directory.CreateDirectory(resourceDir);
            JsonHelper.SaveJson(AppPaths.InterfaceJsonPath,
                Interface, new MaaInterfaceSelectAdvancedConverter(true), new MaaInterfaceSelectOptionConverter(true));
            Name = Interface?.Label ?? string.Empty;
            NameFallBack = Interface?.Name ?? string.Empty;
            Version = Interface?.Version ?? string.Empty;
            CustomTitle = Interface?.Title ?? string.Empty;
            CustomTitleFallBack = Interface?.CustomTitle ?? string.Empty;
            return true;
        }
        Name = string.Empty;
        Version = string.Empty;
        CustomTitle = string.Empty;
        NameFallBack = string.Empty;
        CustomTitleFallBack = string.Empty;
        return false;
    }

// 防止 interface 加载失败时 Toast 重复显示
    private static bool _interfaceLoadErrorShown = false;

    /// <summary>
    /// 在 UI 和实例初始化期间并行预加载 interface。此阶段只读取和解析数据，
    /// 不设置 Interface，避免从后台线程触发语言及 UI 刷新。
    /// </summary>
    public static void StartInterfacePreload()
    {
        lock (InterfacePreloadLock)
        {
            if (Interface != null || _interfacePreloadTask != null)
            {
                return;
            }

            var interfacePath = GetInterfaceFilePath();
            if (interfacePath == null)
            {
                return;
            }

            _interfacePreloadTask = Task.Run(() =>
            {
                var stopwatch = Stopwatch.StartNew();
                var result = LoadMaaInterfaceRecursive(interfacePath);
                LoggerHelper.Info($"[Interface] 预加载完成，耗时 {stopwatch.ElapsedMilliseconds} ms");
                return result;
            });
        }
    }

    private static int? GetPreloadedInterfaceVersion()
    {
        if (Interface != null)
        {
            return Interface.InterfaceVersion;
        }

        StartInterfacePreload();

        Task<MaaInterface>? preloadTask;
        lock (InterfacePreloadLock)
        {
            preloadTask = _interfacePreloadTask;
        }

        if (preloadTask == null)
        {
            return null;
        }

        try
        {
            return preloadTask.GetAwaiter().GetResult().InterfaceVersion;
        }
        catch
        {
            // ReadInterface 会在管理器构造完成后统一记录并展示解析错误。
            // 此处等待任务也确保预加载异常已被观察，不会落到终结器线程。
            return null;
        }
    }

    public static (string Key, string Fallback, string Version, string CustomTitle, string CustomFallback) ReadInterface()
    {
        if (Interface != null)
        {
            return (Interface.Label ?? string.Empty, Interface.Name ?? string.Empty, Interface.Version ?? string.Empty,
                Interface.Title ?? string.Empty, Interface.CustomTitle ?? string.Empty);
        }

        if (CheckInterface(out string name, out string back, out string version, out string customTitle, out var fallBack))
        {
            return (name, back, version, customTitle, fallBack);
        }

        var interfacePath = GetInterfaceFilePath() ?? AppPaths.InterfaceJsonPath;
        var interfaceFileName = Path.GetFileName(interfacePath);
        var defaultValue = new MaaInterface();

        try
        {
            Task<MaaInterface>? preloadTask;
            lock (InterfacePreloadLock)
            {
                preloadTask = _interfacePreloadTask;
            }

            // 优先复用启动阶段的预加载结果；非标准启动流程仍同步加载。
            Interface = preloadTask?.GetAwaiter().GetResult() ?? LoadMaaInterfaceRecursive(interfacePath);
        }
        catch (Exception ex)
        {
            Interface = defaultValue;
            var error = "";
            LoggerHelper.Error($"加载界面资源定义失败：file={interfaceFileName}, reason={ex.Message}", ex);

            try
            {
                if (File.Exists(interfacePath))
                {
                    var content = File.ReadAllText(interfacePath);
                    // 使用 JsonLoadSettings 忽略注释，支持 JSONC 格式
                    var @interface = JObject.Parse(content, JsoncLoadSettings);
                    if (@interface != null)
                    {
                        defaultValue.MFAMinVersion = @interface["mfa_min_version"]?.ToString();
                        defaultValue.MFAMaxVersion = @interface["mfa_max_version"]?.ToString();
                        defaultValue.CustomTitle = @interface["custom_title"]?.ToString();
                        defaultValue.Title = @interface["title"]?.ToString();
                        defaultValue.Name = @interface["name"]?.ToString();
                        defaultValue.Url = @interface["url"]?.ToString();
                        defaultValue.Github = @interface["github"]?.ToString();
                    }
                }
                // 在 UI 层面显示 Toast 错误提示（只显示一次）
                if (!_interfaceLoadErrorShown)
                {
                    _interfaceLoadErrorShown = true;
                    error = LangKeys.FileLoadFailed.ToLocalizationFormatted(false, interfaceFileName);
                    var errorDetail = LangKeys.FileLoadFailedDetail.ToLocalizationFormatted(false, interfaceFileName);
                    // 延迟添加 UI 日志，确保 TaskQueueViewModel 已初始化
                    foreach (var processor in Processors)
                    {
                        processor.ViewModel?.AddLog($"error:{error}", (IBrush?)null);
                    }
                    ToastHelper.Error(error, errorDetail, duration: 15);
                }
            }
            catch (Exception e)
            {
                LoggerHelper.Error($"加载界面资源定义失败：file={interfaceFileName}, reason={e.Message}", e);
                // 即使解析失败也显示 Toast 错误提示（只显示一次）
                if (!_interfaceLoadErrorShown)
                {
                    _interfaceLoadErrorShown = true;
                    error = LangKeys.FileLoadFailed.ToLocalizationFormatted(false, interfaceFileName);
                    foreach (var processor in Processors)
                    {
                        processor.ViewModel?.AddLog($"error:{error}", (IBrush?)null);
                    }
                    ToastHelper.Error(
                        error,
                        e.Message,
                        duration: 10);
                }
            }
        }

        return (Interface?.Label ?? string.Empty, Interface?.Name ?? string.Empty, Interface?.Version ?? string.Empty, Interface?.Title ?? string.Empty, Interface?.CustomTitle ?? string.Empty);
    }

    private static MaaInterface LoadMaaInterfaceRecursive(string path, HashSet<string>? loadedPaths = null)
    {
        loadedPaths ??= new HashSet<string>();
        var fullPath = Path.GetFullPath(path);

        if (loadedPaths.Contains(fullPath))
        {
            LoggerHelper.Warning($"检测到循环依赖：{fullPath}");
            return new MaaInterface();
        }
        loadedPaths.Add(fullPath);

        // 使用 JsonHelper 加载，如果失败会抛出异常
        var loaded = JsonHelper.LoadJson<MaaInterface>(fullPath, null, new MaaInterfaceSelectAdvancedConverter(false), new MaaInterfaceSelectOptionConverter(false));

        if (loaded == null)
            throw new Exception($"Failed to load interface file: {fullPath}");

        // PI import 的顺序为主文件在前、随后按 import 数组顺序追加；同名 option 以后导入者为准。
        var result = loaded;

        if (loaded.Import != null)
        {
            foreach (var importPath in loaded.Import)
            {
                var resolvedPath = MaaInterface.ReplacePlaceholder(importPath, Path.GetDirectoryName(fullPath));
                if (string.IsNullOrWhiteSpace(resolvedPath)) continue;

                try
                {
                    var imported = LoadMaaInterfaceRecursive(resolvedPath, loadedPaths);

                    // 仅支持导入与任务配置直接相关的字段
                    var filteredImport = new MaaInterface
                    {
                        Group = imported.Group,
                        Option = imported.Option,
                        PreTask = imported.PreTask,
                        GlobalOption = imported.GlobalOption,
                        Setting = imported.Setting
                    };

                    result.Merge(filteredImport);
                    // 协议规定 task / preset 按 import 顺序追加，不按名称覆盖或去重。
                    if (imported.Task is { Count: > 0 })
                        result.Task = [.. result.Task ?? [], .. imported.Task];
                    if (imported.Preset is { Count: > 0 })
                        result.Preset = [.. result.Preset ?? [], .. imported.Preset];
                }
                catch (Exception ex)
                {
                    LoggerHelper.Warning($"加载导入的 interface 文件失败：{resolvedPath}，原因：{ex.Message}");
                }
            }
        }

        return result;
    }

    private async Task<bool> RunPreTasksAsync(CancellationToken token)
    {
        if (Interface?.PreTask is not { Count: > 0 }) return false;
        var controllerName = ViewModel?.GetCurrentControllerName()
            ?? MaaInterfaceActivationHelper.ResolveControllerName(
                Interface, ViewModel?.CurrentController ?? MaaControllerTypes.None)
            ?? ViewModel?.CurrentController.ToJsonKey();
        var resourceName = ViewModel?.CurrentResource;
        var executed = false;

        foreach (var preTask in Interface.PreTask)
        {
            if (string.IsNullOrWhiteSpace(preTask.Exec))
                throw new InvalidDataException("pretask.exec is required");
            if (preTask.Controller is { Count: > 0 }
                && !preTask.Controller.Any(name => string.Equals(name, controllerName, StringComparison.OrdinalIgnoreCase))) continue;
            if (preTask.Resource is { Count: > 0 }
                && !preTask.Resource.Any(name => string.Equals(name, resourceName, StringComparison.OrdinalIgnoreCase))) continue;

            var exec = MaaInterface.ReplacePlaceholder(preTask.Exec, ResourceBase) ?? preTask.Exec;
            var info = new ProcessStartInfo
            {
                FileName = exec,
                WorkingDirectory = ResourceBase,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            foreach (var arg in preTask.Args ?? []) info.ArgumentList.Add(arg);
            if (preTask.Option is { Count: > 0 })
                info.ArgumentList.Add(BuildPreTaskOptionJson(preTask.Option, controllerName, resourceName));

            LoggerHelper.Info($"执行 pretask：{preTask.Name ?? preTask.Exec}");
            executed = true;
            using var process = Process.Start(info) ?? throw new InvalidOperationException($"无法启动 pretask: {preTask.Exec}");
            await process.WaitForExitAsync(token);
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"pretask '{preTask.Name ?? preTask.Exec}' exited with code {process.ExitCode}");
        }

        return executed;
    }

    private static bool ShouldTraceNodeEvent(JObject details, string message)
    {
        var defaultValue = message.Equals("Node.PipelineNode.Failed", StringComparison.Ordinal);
        if (details["focus"] is not JObject focus
            || !focus.TryGetValue(message, StringComparison.Ordinal, out var template)
            || template is not JObject templateObject)
            return defaultValue;

        return templateObject["trace"]?.Value<bool?>() ?? defaultValue;
    }

    private string BuildPreTaskOptionJson(IEnumerable<string> optionNames, string? controllerName, string? resourceName)
    {
        var result = new JObject();
        var selected = ViewModel?.TaskItemViewModels
            .SelectMany(item => item.IsResourceOptionItem
                ? item.ResourceItem?.SelectOptions ?? []
                : item.InterfaceItem?.Option ?? [])
            .Where(option => !string.IsNullOrWhiteSpace(option.Name))
            .GroupBy(option => option.Name!)
            .ToDictionary(group => group.Key, group => group.First())
            ?? new Dictionary<string, MaaInterface.MaaInterfaceSelectOption>();

        foreach (var name in optionNames)
        {
            if (Interface?.Option?.TryGetValue(name, out var definition) != true) continue;
            if (!MaaInterfaceActivationHelper.IsOptionApplicable(Interface, definition, controllerName, resourceName)) continue;
            selected.TryGetValue(name, out var value);
            if (definition.IsCheckbox)
                result[name] = JToken.FromObject(value?.SelectedCases ?? definition.DefaultCases ?? []);
            else if (definition.IsInput || definition.IsHotkey)
            {
                var data = value?.Data ?? new Dictionary<string, string?>();
                var defaults = definition.IsHotkey
                    ? definition.Hotkeys?.ToDictionary(x => x.Name ?? string.Empty, x => x.Default ?? string.Empty)
                    : definition.Inputs?.ToDictionary(x => x.Name ?? string.Empty, x => x.Default ?? string.Empty);
                result[name] = JObject.FromObject(defaults == null
                    ? data
                    : defaults.Concat(data).GroupBy(x => x.Key).ToDictionary(x => x.Key, x => x.Last().Value));
            }
            else
            {
                var index = value?.Index ?? Math.Max(0, definition.Cases?.FindIndex(x => x.Name == definition.DefaultCase) ?? 0);
                result[name] = definition.Cases?.ElementAtOrDefault(index)?.Name ?? definition.DefaultCase ?? string.Empty;
            }
        }
        return result.ToString(Formatting.None);
    }

    public bool InitializeData(Collection<DragItemViewModel>? dragItem = null)
    {
        // 如果 Interface 已加载（静态缓存），直接提取元数据，避免重复读取和解析 interface.json
        string name, back, version, customTitle, fallback;
        if (Interface != null)
        {
            name = Interface.Label ?? string.Empty;
            back = Interface.Name ?? string.Empty;
            version = Interface.Version ?? string.Empty;
            customTitle = Interface.Title ?? string.Empty;
            fallback = Interface.CustomTitle ?? string.Empty;
        }
        else
        {
            (name, back, version, customTitle, fallback) = ReadInterface();
        }
        if ((!string.IsNullOrWhiteSpace(name) && !name.Equals("debug", StringComparison.OrdinalIgnoreCase)) || !string.IsNullOrWhiteSpace(back))
            Instances.RootViewModel.ShowResourceKeyAndFallBack(name, back);
        if (!string.IsNullOrWhiteSpace(version) && !version.Equals("debug", StringComparison.OrdinalIgnoreCase))
        {
            Instances.RootViewModel.ShowResourceVersion(version);
            Instances.VersionUpdateSettingsUserControlModel.ResourceVersion = version;

            // 首次初始化时，根据资源版本自动设置更新来源
            // 优先级：内测(Alpha=0) > 公测(Beta=1) > 稳定(Stable=2)
            // 只有当资源版本的优先级高于当前设置时才修改
            if (!ConfigurationManager.Current.GetValue(ConfigurationKeys.ResourceUpdateChannelInitialized, false))
            {
                var resourceVersionType = version.ToVersionType();
                var currentChannelIndex = Instances.VersionUpdateSettingsUserControlModel.ResourceUpdateChannelIndex;
                var currentChannelType = currentChannelIndex.ToVersionType();

                // 如果资源版本类型的优先级更高（数值更小），则更新设置
                if (resourceVersionType < currentChannelType)
                {
                    var newIndex = (int)resourceVersionType;
                    Instances.VersionUpdateSettingsUserControlModel.ResourceUpdateChannelIndex = newIndex;
                    LoggerHelper.Info($"根据资源版本 '{version}' 自动将更新来源设置为 {resourceVersionType}");
                }
                // 标记已初始化
                ConfigurationManager.Current.SetValue(ConfigurationKeys.ResourceUpdateChannelInitialized, true);
            }
        }

        if (!string.IsNullOrWhiteSpace(customTitle) || !string.IsNullOrWhiteSpace(fallback))
            Instances.RootViewModel.ShowCustomTitleAndFallBack(customTitle, fallback);

        if (Interface != null)
        {
            AppendVersionLog(Interface.Version);
            TasksSource.Clear();
            LoadTasks(Interface.Task ?? new List<MaaInterface.MaaInterfaceTask>(), dragItem);
        }
        return LoadTask();
    }

    private bool LoadTask()
    {
        try
        {
            var fileCount = 0;
            if (ViewModel?.CurrentResources.Count > 0)
            {
                if (string.IsNullOrWhiteSpace(ViewModel?.CurrentResource) && !string.IsNullOrWhiteSpace(ViewModel?.CurrentResources[0].Name))
                    ViewModel!.CurrentResource = ViewModel.CurrentResources[0].Name;
            }
            if (ViewModel?.CurrentResources.Any(r => r.Name == ViewModel.CurrentResource) == true)
            {
                var resources = ViewModel.CurrentResources.FirstOrDefault(r => r.Name == ViewModel.CurrentResource);
                // 优先使用 ResolvedPath（运行时路径），如果没有则使用 Path
                var resourcePaths = resources?.ResolvedPath ?? resources?.Path;
                if (resourcePaths != null)
                {
                    foreach (var resourcePath in resourcePaths)
                    {
                        var pipeline = Path.Combine(resourcePath, "pipeline");
                        if (!Path.Exists(pipeline))
                            break;
                        var jsonFiles = Directory.GetFiles(Path.GetFullPath(pipeline), "*.json", SearchOption.AllDirectories);
                        var jsoncFiles = Directory.GetFiles(Path.GetFullPath(pipeline), "*.jsonc", SearchOption.AllDirectories);
                        var allFiles = jsonFiles.Concat(jsoncFiles).ToArray();
                        fileCount = allFiles.Length;
                        // var taskDictionaryA = new Dictionary<string, MaaNode>();
                        // foreach (var file in allFiles)
                        // {
                        //     if (file.Contains("default_pipeline.json", StringComparison.OrdinalIgnoreCase))
                        //         continue;
                        //     var content = File.ReadAllText(file);
                        //     LoggerHelper.Info($"Loading Pipeline: {file}");
                        //     try
                        //     {
                        //         var taskData = JsonConvert.DeserializeObject<Dictionary<string, MaaNode>>(content);
                        //         if (taskData == null || taskData.Count == 0)
                        //             continue;
                        //         foreach (var task in taskData)
                        //         {
                        //             if (!taskDictionaryA.TryAdd(task.Key, task.Value))
                        //             {
                        //                 ToastHelper.Error(LangKeys.DuplicateTaskError.ToLocalizationFormatted(false, task.Key));
                        //                 return false;
                        //             }
                        //         }
                        //     }
                        //     catch (Exception e)
                        //     {
                        //         LoggerHelper.Warning(e);
                        //     }
                        // }

                        // taskDictionary = taskDictionary.MergeMaaNodes(taskDictionaryA);
                    }
                }
            }
            // 优先使用 ResolvedPath（运行时路径），如果没有则使用 Path
            var currentRes = ViewModel?.CurrentResources.FirstOrDefault(c => c.Name == ViewModel?.CurrentResource);
            var resourceP = string.IsNullOrWhiteSpace(ViewModel?.CurrentResource)
                ? ResourceBase
                : (currentRes?.ResolvedPath?[0] ?? currentRes?.Path?[0]) ?? ResourceBase;
            var resourcePs = string.IsNullOrWhiteSpace(ViewModel?.CurrentResource)
                ? [ResourceBase]
                : (currentRes?.ResolvedPath ?? currentRes?.Path);

            if (resourcePs is { Count: > 0 })
            {
                foreach (var rp in resourcePs)
                {
                    if (string.IsNullOrWhiteSpace(rp))
                        continue;

                    try
                    {
                        // 验证路径是否有效
                        var fullPath = Path.GetFullPath(rp);
                        if (!Directory.Exists(fullPath))
                            Directory.CreateDirectory(fullPath);
                    }
                    catch (Exception ex)
                    {
                        LoggerHelper.Warning($"创建资源目录失败：{rp}，原因：{ex.Message}");
                    }
                }
            }
            if (fileCount == 0)
            {
                var pipeline = Path.Combine(resourceP, "pipeline");
                if (!string.IsNullOrWhiteSpace(pipeline) && !Directory.Exists(pipeline))
                {
                    try
                    {
                        Directory.CreateDirectory(pipeline);
                    }
                    catch (Exception ex)
                    {
                        LoggerHelper.Error($"创建任务管线目录失败：path={pipeline}, reason={ex.Message}", ex);
                    }
                }

                if (!File.Exists(Path.Combine(pipeline, "sample.json")))
                {
                    try
                    {
                        File.WriteAllText(Path.Combine(pipeline, "sample.json"),
                            JsonConvert.SerializeObject(new Dictionary<string, MaaNode>
                            {
                                {
                                    "MFAAvalonia", new MaaNode
                                    {
                                        Action = "DoNothing"
                                    }
                                }
                            }, new JsonSerializerSettings()
                            {
                                Formatting = Formatting.Indented,
                                NullValueHandling = NullValueHandling.Ignore,
                                DefaultValueHandling = DefaultValueHandling.Ignore
                            }));
                    }
                    catch (Exception ex)
                    {
                        LoggerHelper.Error($"写入默认任务管线示例失败：path={Path.Combine(pipeline, "sample.json")}, reason={ex.Message}", ex);
                    }
                }
            }

            // PopulateTasks(taskDictionary);

            return true;
        }
        catch (Exception ex)
        {
            ToastHelper.Error(LangKeys.PipelineLoadError.ToLocalizationFormatted(false, ex.Message)
            );
            LoggerHelper.Error($"加载任务管线失败：reason={ex.Message}", ex);
            return false;
        }
    }

    private void PopulateTasks(Dictionary<string, MaaNode> taskDictionary)
    {
        // BaseNodes = taskDictionary;
        // foreach (var task in taskDictionary)
        // {
        //     task.Value.Name = task.Key;
        //     ValidateTaskLinks(taskDictionary, task);
        // }
    }

    private void ValidateTaskLinks(Dictionary<string, MaaNode> taskDictionary,
        KeyValuePair<string, MaaNode> task)
    {
        ValidateNextTasks(taskDictionary, task.Value.Name, task.Value.Next);
        ValidateNextTasks(taskDictionary, task.Value.Name, task.Value.OnError, "on_error");
        ValidateNextTasks(taskDictionary, task.Value.Name, task.Value.Interrupt, "interrupt");
    }

    private void ValidateNextTasks(Dictionary<string, MaaNode> taskDictionary,
        string? taskName,
        object? nextTasks,
        string name = "next")
    {
        if (nextTasks is List<string> tasks)
        {
            foreach (var task in tasks)
            {
                if (!taskDictionary.ContainsKey(task))
                {
                    ToastHelper.Error(LangKeys.Error.ToLocalization(), LangKeys.TaskNotFoundError.ToLocalizationFormatted(false, taskName, name, task));
                    LoggerHelper.Error(LangKeys.TaskNotFoundError.ToLocalizationFormatted(false, taskName, name, task));
                }
            }
        }
    }

    public void ConnectToMAA(bool logConfig)
    {
        if (logConfig)
        {
            LoggerHelper.Info("正在加载 MAA 控制器配置...");
        }
        ConfigureMaaProcessorForADB(logConfig);
        ConfigureMaaProcessorForWin32(logConfig);
        ConfigureMaaProcessorForMacOS(logConfig);
        ConfigureMaaProcessorForGamepad(logConfig);
        ConfigureMaaProcessorForPlayCover();
    }

    private void ConfigureMaaProcessorForADB(bool logConfig)
    {
        if (ViewModel?.CurrentController == MaaControllerTypes.Adb)
        {
            var adbInputType = ConfigureAdbInputTypes();
            var adbScreenCapType = ConfigureAdbScreenCapTypes();

            Config.AdbDevice.Input = adbInputType;
            Config.AdbDevice.ScreenCap = adbScreenCapType;
            if (logConfig)
            {
                LoggerHelper.Info(
                    $"{LangKeys.AdbInputMode.ToLocalization()}{adbInputType},{LangKeys.AdbCaptureMode.ToLocalization()}{adbScreenCapType}");
            }
        }
    }

    public string ScreenshotType()
    {
        if (ViewModel?.CurrentController == MaaControllerTypes.Adb)
            return ConfigureAdbScreenCapTypes().ToString();
        return ConfigureWin32ScreenCapTypes().ToString();
    }


    private AdbInputMethods ConfigureAdbInputTypes()
    {
        var inputType = InstanceConfiguration.GetValue(ConfigurationKeys.AdbControlInputType,
            AdbInputMethods.None, [AdbInputMethods.All, AdbInputMethods.Default],
            new UniversalEnumConverter<AdbInputMethods>());
        return inputType switch
        {
            AdbInputMethods.None => GetEffectiveAdbInputMethods(),
            _ => inputType
        };
    }

    /// <summary>自动模式下为 MuMu 设备补充支持连续手势的专用输入方式。</summary>
    private AdbInputMethods GetEffectiveAdbInputMethods()
    {
        var detected = Config.AdbDevice.Info?.InputMethods ?? AdbInputMethods.Default;
        return IsMuMuDeviceName()
            ? detected | AdbInputMethods.EmulatorExtras
            : detected;
    }

    private bool IsMuMuDeviceName() =>
        Config.AdbDevice.Name.Contains("MuMu", StringComparison.OrdinalIgnoreCase);

    private AdbScreencapMethods ConfigureAdbScreenCapTypes()
    {
        var screenCapType = InstanceConfiguration.GetValue(ConfigurationKeys.AdbControlScreenCapType,
            AdbScreencapMethods.None, [AdbScreencapMethods.All, AdbScreencapMethods.Default],
            new UniversalEnumConverter<AdbScreencapMethods>());
        return screenCapType switch
        {
            AdbScreencapMethods.None => Config.AdbDevice.Info?.ScreencapMethods ?? AdbScreencapMethods.Default,
            _ => screenCapType
        };
    }

    private void ConfigureMaaProcessorForWin32(bool logConfig)
    {
        if (ViewModel?.CurrentController == MaaControllerTypes.Win32)
        {
            var win32MouseInputType = ConfigureWin32MouseInputTypes();
            var win32KeyboardInputType = ConfigureWin32KeyboardInputTypes();
            var winScreenCapType = ConfigureWin32ScreenCapTypes();

            Config.DesktopWindow.Mouse = win32MouseInputType;
            Config.DesktopWindow.KeyBoard = win32KeyboardInputType;
            Config.DesktopWindow.ScreenCap = winScreenCapType;

            if (logConfig)
            {
                LoggerHelper.Info(
                    $"{LangKeys.MouseInput.ToLocalization()}:{win32MouseInputType},{LangKeys.KeyboardInput.ToLocalization()}:{win32KeyboardInputType},{LangKeys.AdbCaptureMode.ToLocalization()}{winScreenCapType}");
            }
        }
    }

    private void ConfigureMaaProcessorForPlayCover()
    {
        if (ViewModel?.CurrentController != MaaControllerTypes.PlayCover)
            return;

        var controller = Interface?.Controller?.FirstOrDefault(c =>
            c.Type?.Equals("playcover", StringComparison.OrdinalIgnoreCase) == true);

        if (!string.IsNullOrWhiteSpace(controller?.PlayCover?.Uuid))
        {
            Config.PlayCover.UUID = controller.PlayCover.Uuid;
        }
    }

    private void ConfigureMaaProcessorForMacOS(bool logConfig)
    {
        if (ViewModel?.CurrentController != MaaControllerTypes.MacOS)
            return;

        Config.MacOSWindow.ScreenCap = InstanceConfiguration.GetValue(ConfigurationKeys.MacOSControlScreenCapType,
            MacOSScreencapMethod.ScreenCaptureKit, default(MacOSScreencapMethod), new UniversalEnumConverter<MacOSScreencapMethod>());
        Config.MacOSWindow.Input = InstanceConfiguration.GetValue(ConfigurationKeys.MacOSControlInputType,
            MacOSInputMethod.GlobalEvent, default(MacOSInputMethod), new UniversalEnumConverter<MacOSInputMethod>());

        if (logConfig)
            LoggerHelper.Info($"{LangKeys.CaptureModeOption.ToLocalization()}:{Config.MacOSWindow.ScreenCap},{LangKeys.InputModeOption.ToLocalization()}:{Config.MacOSWindow.Input}");
    }

    private void ConfigureMaaProcessorForGamepad(bool logConfig)
    {
        if (ViewModel?.CurrentController != MaaControllerTypes.Gamepad)
            return;

        Config.Gamepad.ScreenCap = InstanceConfiguration.GetValue(ConfigurationKeys.GamepadControlScreenCapType,
            Win32ScreencapMethods.FramePool, Win32ScreencapMethods.None, new UniversalEnumConverter<Win32ScreencapMethods>());
        Config.Gamepad.Type = InstanceConfiguration.GetValue(ConfigurationKeys.GamepadType,
            GamepadType.Xbox360, default(GamepadType), new UniversalEnumConverter<GamepadType>());

        if (logConfig)
            LoggerHelper.Info($"{LangKeys.CaptureModeOption.ToLocalization()}:{Config.Gamepad.ScreenCap},{LangKeys.VirtualGamepadType.ToLocalization()}:{Config.Gamepad.Type}");
    }

    private Win32ScreencapMethods ConfigureWin32ScreenCapTypes()
    {
        return InstanceConfiguration.GetValue(ConfigurationKeys.Win32ControlScreenCapType,
            Win32ScreencapMethods.FramePool, Win32ScreencapMethods.None,
            new UniversalEnumConverter<Win32ScreencapMethods>());
    }

    private Win32InputMethod ConfigureWin32MouseInputTypes()
        => Win32InputCompatibility.Read(InstanceConfiguration, keyboard: false);

    private Win32InputMethod ConfigureWin32KeyboardInputTypes()
        => Win32InputCompatibility.Read(InstanceConfiguration, keyboard: true);
    private bool FirstTask = true;
    public const string NEW_SEPARATOR = "<|||>";
    public const string OLD_SEPARATOR = ":";

    private void LoadTasks(List<MaaInterface.MaaInterfaceTask> tasks, IList<DragItemViewModel>? oldDrags = null)
    {
        _taskLoader ??= new TaskLoader(Interface, ViewModel!);
        _taskLoader.LoadTasks(tasks, TasksSource, ref FirstTask, oldDrags);
    }

    private void ResetActionFailedCount()
    {
        _screencapFailedCount = 0;
    }

    public void ResetScreencapFailureLogFlags()
    {
        lock (_screencapLogLock)
        {
            _screencapAbortLogPending = false;
            _screencapDisconnectedLogPending = false;
            _screencapFailureLogged = false;
        }
    }

    public bool TryConsumeScreencapFailureLog(out bool shouldAbort, out bool shouldDisconnected)
    {
        lock (_screencapLogLock)
        {
            shouldAbort = _screencapAbortLogPending;
            shouldDisconnected = _screencapDisconnectedLogPending;
            _screencapAbortLogPending = false;
            _screencapDisconnectedLogPending = false;
            return shouldAbort || shouldDisconnected;
        }
    }

    public bool HandleScreencapStatus(MaaJobStatus status)
    {
        if (status == MaaJobStatus.Invalid || status == MaaJobStatus.Failed)
        {
            ++_screencapFailedCount;
        }

        if (status == MaaJobStatus.Succeeded)
        {
            _screencapFailedCount = 0;
        }

        return _screencapFailedCount >= ActionFailedLimit;
    }


    private string? _tempResourceVersion;

    public void AppendVersionLog(string? resourceVersion)
    {
        if (resourceVersion is null || _tempResourceVersion == resourceVersion)
        {
            return;
        }
        _tempResourceVersion = resourceVersion;
        var frameworkVersion = "";
        try
        {
            frameworkVersion = NativeBindingContext.LibraryVersion;
        }
        catch (Exception e)
        {
            frameworkVersion = "Unknown";
            LoggerHelper.Error("获取 MaaFramework 版本失败", e);
        }

        // Log all version information
        LoggerHelper.Info($"资源版本：{_tempResourceVersion}");
        LoggerHelper.Info($"MaaFramework 版本：{frameworkVersion}");
    }

    #endregion

    private void EnsureCommandThread()
    {
        if (_commandThread != null)
            return;

        lock (_commandThreadLock)
        {
            if (_commandThread != null)
                return;

            _commandThread = new Thread(CommandLoop)
            {
                IsBackground = true,
                Name = $"MaaProcessor-{InstanceId}-Command"
            };
            _commandThread.Start();
        }
    }

    private void CommandLoop()
    {
        try
        {
            foreach (var command in _commandQueue.GetConsumingEnumerable(_commandThreadCts.Token))
            {
                try
                {
                    using var logScope = BeginInstanceLogScope("CommandLoop", "Worker");
                    command().GetAwaiter().GetResult();
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    LoggerHelper.Error($"停止窗口焦点监听失败：reason={ex.Message}", ex);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private bool EnqueueCommand(Func<Task> command)
    {
        if (_commandThreadCts.IsCancellationRequested || _commandQueue.IsAddingCompleted)
        {
            LoggerHelper.Info("命令队列已停止，已忽略本次请求。");
            return false;
        }

        try
        {
            EnsureCommandThread();
            _commandQueue.Add(command);
            return true;
        }
        catch (InvalidOperationException)
        {
            LoggerHelper.Info("命令队列已停止，已忽略本次请求。");
            return false;
        }
    }

    private void StopCommandThread()
    {
        lock (_commandThreadLock)
        {
            if (_commandThread == null)
                return;

            try
            {
                _commandThreadCts.Cancel();
                _commandQueue.CompleteAdding();
            }
            catch (Exception ex)
            {
                LoggerHelper.Warning($"停止命令线程失败：{ex.Message}");
            }
        }
    }

    #region 开始任务

    private void MeasureExecutionTime(Action methodToMeasure)
    {
        var stopwatch = Stopwatch.StartNew();

        methodToMeasure();

        stopwatch.Stop();
        long elapsedMilliseconds = stopwatch.ElapsedMilliseconds;

        switch (elapsedMilliseconds)
        {
            case >= 800:
                AddLogByKey(LangKeys.ScreencapErrorTip, BrushHelper.ConvertToBrush("DarkGoldenrod"), false, true, elapsedMilliseconds.ToString(),
                    ScreenshotType());
                break;

            case >= 400:
                AddLogByKey(LangKeys.ScreencapWarningTip, BrushHelper.ConvertToBrush("DarkGoldenrod"), false, true, elapsedMilliseconds.ToString(),
                    ScreenshotType());
                break;

            default:
                AddLogByKey(LangKeys.ScreencapCost, (IBrush?)null, true, false, elapsedMilliseconds.ToString(),
                    ScreenshotType());
                break;
        }
    }

    private async Task MeasureExecutionTimeAsync(Func<Task> methodToMeasure)
    {
        const int sampleCount = 2;
        long totalElapsed = 0;

        long min = 10000;
        long max = 0;
        for (int i = 0; i < sampleCount; i++)
        {
            var sw = Stopwatch.StartNew();
            await methodToMeasure();
            sw.Stop();
            min = Math.Min(min, sw.ElapsedMilliseconds);
            max = Math.Max(max, sw.ElapsedMilliseconds);
            totalElapsed += sw.ElapsedMilliseconds;
        }

        var avgElapsed = totalElapsed / sampleCount;

        switch (avgElapsed)
        {
            case >= 800:
                AddLogByKey(LangKeys.ScreencapErrorTip, BrushHelper.ConvertToBrush("DarkGoldenrod"), false, false, avgElapsed.ToString(),
                    ScreenshotType());
                break;

            case >= 400:
                AddLogByKey(LangKeys.ScreencapWarningTip, BrushHelper.ConvertToBrush("DarkGoldenrod"), false, false, avgElapsed.ToString(),
                    ScreenshotType());
                break;

            default:
                AddLogByKey(LangKeys.ScreencapCost, (IBrush?)null, true, false, avgElapsed.ToString(),
                    ScreenshotType());
                break;
        }
    }

    public async Task RestartAdb()
    {
        if (await TryIsolatedAdbRecoveryAsync()) return;
        await ProcessHelper.RestartAdbAsync(Config.AdbDevice.AdbPath);
    }

    public async Task ReconnectByAdb()
    {
        await ProcessHelper.ReconnectByAdbAsync(Config.AdbDevice.AdbPath, Config.AdbDevice.AdbSerial);
    }

    public async Task HardRestartAdb()
    {
        if (await TryIsolatedAdbRecoveryAsync()) return;
        ProcessHelper.HardRestartAdb(Config.AdbDevice.AdbPath);
    }

    /// <summary>网络设备及存在其他连接的场景禁止重启共享 ADB 服务。</summary>
    private async Task<bool> TryIsolatedAdbRecoveryAsync()
    {
        if (Config.AdbDevice.AdbSerial?.Contains(':') == true)
        {
            LoggerHelper.Info("ADB 恢复仅断开当前设备，不重启共享服务");
            await ReconnectByAdb();
            return true;
        }
        if (MaaProcessorManager.Instance.Instances.Any(processor => processor != this
            && (processor.IsMainControllerConnected() || processor.IsTaskRunActive)))
        {
            LoggerHelper.Warning("其他实例仍在使用 ADB，跳过共享服务重启");
            return true;
        }
        return false;
    }

    public async Task TestConnecting()
    {
        await _connectionGate.WaitAsync();
        Interlocked.Exchange(ref _isConnecting, 1);
        try
        {
            await GetTaskerAsync();
            var task = MaaTasker?.Controller?.LinkStart();
            task?.Wait();
            ViewModel?.SetConnected(task?.Status == MaaJobStatus.Succeeded);
        }
        finally
        {
            Interlocked.Exchange(ref _isConnecting, 0);
            _connectionGate.Release();
        }
    }


    public async Task ReconnectAsync(CancellationToken token = default, bool showMessage = true)
    {
        await HandleDeviceConnectionAsync(token, showMessage);
    }

    public void Start(bool onlyStart = false, bool checkUpdate = false)
    {
        if (!TryBeginTaskRun())
        {
            LoggerHelper.Info("任务启动请求已忽略：当前已有任务链正在启动或运行。");
            return;
        }
        EnqueueCommand(() => StartInternal(null, onlyStart, checkUpdate));
    }

    public void Start(List<DragItemViewModel> dragItemViewModels, bool onlyStart = false, bool checkUpdate = false, bool ignoreCheckedState = false)
    {
        if (!TryBeginTaskRun())
        {
            LoggerHelper.Info("任务启动请求已忽略：当前已有任务链正在启动或运行。");
            return;
        }
        EnqueueCommand(() => StartInternal(dragItemViewModels, onlyStart, checkUpdate, ignoreCheckedState));
    }

    private Task StartInternal(List<DragItemViewModel>? dragItemViewModels, bool onlyStart, bool checkUpdate, bool ignoreCheckedState = false)
    {
        using var logScope = BeginInstanceLogScope("StartTask", "Worker");
        var taskChainStarted = false;
        try
        {
            // 保存当前的任务列表，以便在重新加载时保留用户调整的顺序和 check 状态
            var currentTasks = new Collection<DragItemViewModel>(ViewModel?.TaskItemViewModels.ToList() ?? new List<DragItemViewModel>());

            if (InitializeData(currentTasks))
            {
                List<DragItemViewModel> tasks;
                if (dragItemViewModels == null)
                {
                    tasks = FilterExecutableTasks(ViewModel?.TaskItemViewModels);
                }
                else
                {
                    tasks = FilterExecutableTasks(dragItemViewModels, ignoreCheckedState);
                }

                _ = RunTaskChainAsync(tasks, onlyStart, checkUpdate);
                taskChainStarted = true;
                return Task.CompletedTask;
            }

            return Task.CompletedTask;
        }
        catch (Exception exception)
        {
            Status = MFATask.MFATaskStatus.FAILED;
            LoggerHelper.Error("任务启动初始化失败：" + exception.Message, exception);
            DispatcherHelper.PostOnMainThread(() => ToastHelper.Warn("任务启动失败", exception.Message));
            return Task.CompletedTask;
        }
        finally
        {
            if (!taskChainStarted)
            {
                TaskQueue.Clear();
                EndTaskRun();
            }
        }
    }

    private bool TryBeginTaskRun()
    {
        if (Volatile.Read(ref _isStopInProgress) != 0)
            return false;

        if (Interlocked.CompareExchange(ref _isTaskRunActive, 1, 0) != 0)
            return false;

        if (Volatile.Read(ref _isStopInProgress) != 0)
        {
            Interlocked.Exchange(ref _isTaskRunActive, 0);
            return false;
        }

        try
        {
            Volatile.Write(ref _runHonmaruId, HonmaruProfileService.GetBoundHonmaruId(InstanceId));
        }
        catch
        {
            Interlocked.Exchange(ref _isTaskRunActive, 0);
            throw;
        }
        Interlocked.Increment(ref _taskRunGeneration);
        ResetLogisticsState();

        DispatcherHelper.PostOnMainThread(() =>
        {
            if (ViewModel != null)
                ViewModel.IsRunning = true;
        });
        return true;
    }

    private void EndTaskRun()
    {
        Volatile.Write(ref _runHonmaruId, null);
        ResetLogisticsState();
        Interlocked.Exchange(ref _isTaskRunActive, 0);
        DispatcherHelper.PostOnMainThread(() =>
        {
            if (ViewModel != null)
                ViewModel.IsRunning = TaskQueue.Count > 0 || IsTaskRunActive;

            Instances.RootViewModel.IsRunning = Processors.Any(processor =>
                processor.TaskQueue.Count > 0 || processor.IsTaskRunActive);
        });
    }

    private async Task RunTaskChainAsync(List<DragItemViewModel> tasks, bool onlyStart, bool checkUpdate)
    {
        try
        {
            await StartTask(tasks, onlyStart, checkUpdate);
        }
        catch (OperationCanceledException)
        {
            Status = MFATask.MFATaskStatus.STOPPED;
        }
        catch (Exception ex)
        {
            Status = MFATask.MFATaskStatus.FAILED;
            LoggerHelper.Error($"任务链执行异常：reason={ex.Message}", ex);
            Stop(Status, true, onlyStart);
        }
        finally
        {
            EndTaskRun();
        }
    }

    private List<DragItemViewModel> FilterExecutableTasks(IEnumerable<DragItemViewModel>? source, bool ignoreCheckedState = false)
    {
        var currentResourceName = ViewModel?.CurrentResource;
        var currentControllerName = ViewModel?.GetCurrentControllerName();

        return source?
                .Where(task =>
                {
                    if (task.IsResourceOptionItem)
                    {
                        return false;
                    }

                    var isSupported = task.SupportsResource(currentResourceName)
                        && task.SupportsController(currentControllerName);

                    task.IsResourceSupported = task.SupportsResource(currentResourceName);
                    task.IsControllerSupported = task.SupportsController(currentControllerName);
                    task.IsTaskSupported = isSupported;

                    return (ignoreCheckedState || task.IsChecked || task.IsCheckedWithNull == null) && isSupported;
                })
                .ToList()
            ?? new List<DragItemViewModel>();
    }

    public CancellationTokenSource? CancellationTokenSource
    {
        get;
        private set;
    } = new();
    private DateTime? _startTime;
    private List<DragItemViewModel> _tempTasks = [];
    private MFATask? _activeQueueTask;
    private long _taskRunGeneration;
    private int _stopQueueAfterActiveTaskRequested;
    private Action? _stopQueueAfterActiveTaskAction;
    private ExternalNotificationRunSummary? _externalNotificationRunSummary;
    private ExternalNotificationRunSession? _externalNotificationRunSession;

    /// <summary>记录本实例本次运行中识别到的刀剑掉落。</summary>
    public void RecordExternalNotificationSwordDrop(string swordType, string swordName) =>
        _externalNotificationRunSummary?.RecordSwordDrop(swordType, swordName);

    /// <summary>记录本实例本次运行中识别到的资源收获。</summary>
    public void RecordExternalNotificationResource(string resourceName, int count) =>
        _externalNotificationRunSummary?.RecordResource(resourceName, count);

    /// <summary>记录后勤动态或特殊情况，供资源侧 action 与 focus 消息调用。</summary>
    public void RecordExternalNotificationEvent(string category, string name, string? detail = null)
    {
        if (_externalNotificationRunSummary == null)
            return;

        switch (category)
        {
            case "后勤":
                _externalNotificationRunSummary.RecordLogisticsCount(name);
                break;
            case "远征":
                _externalNotificationRunSummary.RecordExpedition(name);
                break;
            case "内番":
                _externalNotificationRunSummary.RecordNaibanDetail(detail ?? name);
                break;
            case "后勤修刀":
                _externalNotificationRunSummary.RecordLogisticsRepairDetail(detail ?? name);
                break;
            case "特殊情况":
                _externalNotificationRunSummary.RecordSpecialCase(name);
                break;
        }
    }

    /// <summary>把已解析的 focus 文本归入结束报告中可识别的后勤或特殊情况。</summary>
    public void RecordExternalNotificationFocus(string content, bool recordAsSpecial)
    {
        if (string.IsNullOrWhiteSpace(content))
            return;

        if (content.Contains("倒计时结束", StringComparison.Ordinal))
            RecordExternalNotificationEvent("后勤", "倒计时结束");
        else if (content.Contains("检查队伍状况", StringComparison.Ordinal))
            RecordExternalNotificationEvent("后勤", "检查队伍状况");
        else if (content.Contains("刷花", StringComparison.Ordinal))
            RecordExternalNotificationEvent("后勤", "刷花");
        else if (content.Contains("购买门票", StringComparison.Ordinal) || content.Contains("补充门票", StringComparison.Ordinal))
            RecordExternalNotificationEvent("特殊情况", "补充门票");
        else if (content.Contains("补充刀装", StringComparison.Ordinal))
            RecordExternalNotificationEvent("特殊情况", "补充刀装");
        else if (content.Contains("重启", StringComparison.Ordinal))
            RecordExternalNotificationEvent("特殊情况", "自动重启");
        else if (recordAsSpecial && content.Contains("修复", StringComparison.Ordinal))
            RecordExternalNotificationEvent("特殊情况", "修刀");
    }

    /// <summary>把当前运行摘要交给目标实例，成功交接后源实例不再发送结束报告。</summary>
    public ExternalNotificationRunSession? TakeExternalNotificationRunSession()
    {
        var session = _externalNotificationRunSession;
        if (_externalNotificationRunSummary != null)
        {
            session ??= new ExternalNotificationRunSession(_externalNotificationRunSummary.StartedAt);
            session.AddCompletedSegment(_externalNotificationRunSummary, DateTime.Now);
        }

        _externalNotificationRunSummary = null;
        _externalNotificationRunSession = null;
        return session;
    }

    /// <summary>接收上一个实例交接的运行会话。</summary>
    public void AcceptExternalNotificationRunSession(ExternalNotificationRunSession session) => _externalNotificationRunSession = session;

    /// <summary>
    /// 请求提前结束当前正在执行的队列项，保留后续队列项。
    /// </summary>
    public bool RequestEarlyCompletionForActiveTask(string? reason)
    {
        var activeTask = Volatile.Read(ref _activeQueueTask);
        return activeTask?.RequestEarlyCompletion(reason) == true;
    }

    public static bool SupportsFinishAfterCurrentRound(DragItemViewModel? item) =>
        item is { IsResourceOptionItem: false, InterfaceItem.Entry: "Sortie" or "Activity" };

    public bool CanFinishAfterCurrentRound(DragItemViewModel item) =>
        GetTaskForFinishAfterCurrentRound(item) is { IsFinishAfterCurrentRoundRequested: false };

    public bool RequestFinishAfterCurrentRound(DragItemViewModel item) =>
        GetTaskForFinishAfterCurrentRound(item)?.RequestFinishAfterCurrentRound() == true;

    private MFATask? GetTaskForFinishAfterCurrentRound(DragItemViewModel item)
    {
        var activeTask = Volatile.Read(ref _activeQueueTask);
        return activeTask is { IsOrdinaryTask: true }
            && ReferenceEquals(activeTask.SourceItem, item)
            && SupportsFinishAfterCurrentRound(item)
            ? activeTask
            : null;
    }

    public bool RequestStopAfterCurrentOrdinaryTask(Action action)
    {
        var activeTask = Volatile.Read(ref _activeQueueTask);
        if (activeTask?.IsOrdinaryTask != true)
            return false;

        Interlocked.Exchange(ref _stopQueueAfterActiveTaskAction, action);
        Volatile.Write(ref _stopQueueAfterActiveTaskRequested, 1);
        activeTask.RequestEarlyCompletion("定时强制执行：完成当前任务一圈后停止任务队列");
        return true;
    }

    /// <summary>
    /// 请求当前队列项结束后停止本实例的整个任务队列。
    /// </summary>
    public bool RequestStopAfterActiveTask(string? reason)
    {
        var activeTask = Volatile.Read(ref _activeQueueTask);
        if (activeTask == null)
            return false;

        activeTask.RequestEarlyCompletion(string.IsNullOrWhiteSpace(reason) ? "停止整个任务队列" : reason);
        Interlocked.Exchange(ref _stopQueueAfterActiveTaskRequested, 1);
        return true;
    }

    private MaaInterface.MaaInterfaceTask? _activeRuntimeTaskDefinition;

    /// <summary>
    /// 读取当前执行定义；自动活动使用已解析的运行快照。
    /// </summary>
    public MaaInterface.MaaInterfaceTask? GetActiveTaskDefinition()
    {
        var activeTask = Volatile.Read(ref _activeQueueTask);
        return Volatile.Read(ref _activeRuntimeTaskDefinition) ?? activeTask?.SourceItem?.InterfaceItem;
    }

    public async Task StartTask(List<DragItemViewModel>? tasks, bool onlyStart = false, bool checkUpdate = false)
    {
        using var logScope = BeginInstanceLogScope("ExecuteTaskQueue", "Worker");
        ResetActionFailedCount();
        Interlocked.Exchange(ref _stopCompletionMessageHandled, 0);
        Status = MFATask.MFATaskStatus.NOT_STARTED;
        CancellationTokenSource = new CancellationTokenSource();

        _startTime = DateTime.Now;
        if (!onlyStart)
            _externalNotificationRunSummary = new ExternalNotificationRunSummary(
                MaaProcessorManager.Instance.GetInstanceName(InstanceId),
                _startTime.Value);

        var token = CancellationTokenSource.Token;

        var runId = 0L;
        if (!onlyStart)
        {
            tasks ??= new List<DragItemViewModel>();
            _tempTasks = tasks;
            runId = ViewModel?.BeginTaskRun(tasks) ?? 0;
            LoggerHelper.Info($"准备执行任务队列：任务数量={tasks.Count}");
            var taskAndParams = BuildTaskAndParams(tasks, runId);
            InitializeConnectionTasksAsync(token);
            AddCoreTasksAsync(taskAndParams, token);
        }

        AddPostTasksAsync(onlyStart, checkUpdate, token);
        _taskQueueTotal = TaskQueue.Count;
        if (_taskQueueTotal > 0)
        {
            SetTaskbarProgress(0, _taskQueueTotal);
        }
        else
        {
            ClearTaskbarProgress();
        }

        if (!onlyStart)
        {
            var telemetryTaskNames = (tasks ?? [])
                .Select(task => task.InterfaceItem?.Name ?? task.Name ?? "unknown")
                .ToList();
            var controllerType = ViewModel?.CurrentController ?? MaaControllerTypes.None;
            TelemetryService.StartRun(
                InstanceId,
                telemetryTaskNames,
                ViewModel?.GetCurrentControllerName(),
                controllerType.ToJsonKey());
        }

        try
        {
            await TaskManager.RunTaskAsync(async () =>
            {
                var queueResult = await ExecuteTasks(token);
                Stop(Status, true, onlyStart, action: queueResult.StopAction, queueCompleted: queueResult.QueueCompleted);
            }, name: "启动任务");
        }
        finally
        {
            if (!onlyStart)
            {
                TelemetryService.FinishRun(InstanceId, Status);
                ViewModel?.FinalizeTaskRun(runId);
            }
        }

    }

    private readonly record struct TaskQueueResult(bool QueueCompleted, Action? StopAction = null);

    async private Task<TaskQueueResult> ExecuteTasks(CancellationToken token)
    {
        var completedWithFailures = false;
        while (!token.IsCancellationRequested && TaskQueue.TryDequeue(out var task))
        {
            // 等待 modal 弹窗确认（display=modal 时任务队列暂停推进）
            while (_isWaitingForModal && !token.IsCancellationRequested)
            {
                await Task.Delay(100, token);
            }
            if (token.IsCancellationRequested) break;

            Volatile.Write(ref _activeQueueTask, task);
            _restartRecoveryBudget.Reset();
            var taskStartedAt = DateTime.Now;
            var configuredRepeatCount = task.Count;
            MFATask.RunResult result;
            try
            {
                result = await task.Run(token);
            }
            finally
            {
                Interlocked.CompareExchange(ref _activeQueueTask, null, task);
            }
            if (Interlocked.Exchange(ref _stopQueueAfterActiveTaskRequested, 0) == 1)
            {
                Status = MFATask.MFATaskStatus.STOPPED;
                var stopAction = Interlocked.Exchange(ref _stopQueueAfterActiveTaskAction, null);
                return new TaskQueueResult(false, stopAction);
            }
            if (result.Status == MFATask.MFATaskStatus.SUCCEEDED && task.SourceItem != null)
            {
                var taskName = task.SourceItem.Name ?? task.Name ?? "未知任务";
                _externalNotificationRunSummary?.RecordTask(
                    taskName, task.StopQueueAfterRoundCount ?? configuredRepeatCount, DateTime.Now - taskStartedAt);
            }
            else if (result.Status == MFATask.MFATaskStatus.FAILED)
            {
                var taskName = task.SourceItem?.Name ?? task.Name ?? "未知任务";
                _externalNotificationRunSummary?.RecordFailedTask(
                    taskName,
                    configuredRepeatCount,
                    DateTime.Now - taskStartedAt,
                    result.ErrorMessage ?? task.SourceItem?.RunErrorMessage);
            }
            if (task.StopQueueAfterRoundCount.HasValue)
            {
                Status = MFATask.MFATaskStatus.STOPPED;
                return new TaskQueueResult(false);
            }

            if (result.Status == MFATask.MFATaskStatus.FAILED)
            {
                completedWithFailures = true;
                if (result.ContinueQueue)
                    continue;
            }

            if (result.Status != MFATask.MFATaskStatus.SUCCEEDED)
            {
                Status = result.Status;
                return new TaskQueueResult(false);
            }
        }
        if (Status == MFATask.MFATaskStatus.NOT_STARTED)
            Status = token.IsCancellationRequested
                ? MFATask.MFATaskStatus.STOPPED
                : completedWithFailures
                    ? MFATask.MFATaskStatus.FAILED
                    : MFATask.MFATaskStatus.SUCCEEDED;

        return new TaskQueueResult(!token.IsCancellationRequested);
    }

    public class NodeAndParam
    {
        public int Index { get; set; }
        public string? Name { get; set; }
        public string? Entry { get; set; }
        public int? Count { get; set; }

        // public Dictionary<string, MaaNode>? Tasks
        // {
        //     get;
        //     set;
        // }
        public string? Param { get; set; }
        public DragItemViewModel? SourceItem { get; set; }
        public long RunId { get; set; }

        /// <summary>自动活动使用运行快照，避免将识别结果写回设置。</summary>
        public MaaInterface.MaaInterfaceTask? AutomaticActivityDefinition { get; set; }
        public MaaInterface.MaaInterfaceTask? ResolvedActivityDefinition { get; set; }
        public NodeAndParam? ResolvedActivity { get; set; }

        /// <summary>同一任务展开出的后续执行项，与其前一项之间不需要插入回本丸。</summary>
        public bool IsContinuation { get; set; }

        internal InitialFormationRun? InitialFormation { get; init; }
    }

    private void UpdateTaskDictionary(ref MaaToken taskModels,
        List<MaaInterface.MaaInterfaceSelectOption>? options,
        List<MaaInterface.MaaInterfaceSelectAdvanced>? advanceds)
    {
        // Instance.NodeDictionary = Instance.NodeDictionary.MergeMaaNodes(taskModels);
        if (options != null)
        {
            ProcessOptions(ref taskModels, options);
        }

        if (advanceds != null)
        {
            foreach (var selectAdvanced in advanceds)
            {
                if (Interface?.Advanced?.TryGetValue(selectAdvanced.Name ?? string.Empty, out var interfaceAdvanced) == true)
                {
                    var inputValues = selectAdvanced.Data
                        .Where(kv => kv.Value != null)
                        .ToDictionary(kv => kv.Key, kv => kv.Value!);
                    selectAdvanced.PipelineOverride = interfaceAdvanced.GenerateProcessedPipeline(inputValues);
                }

                if (!string.IsNullOrWhiteSpace(selectAdvanced.PipelineOverride) && selectAdvanced.PipelineOverride != "{}")
                {
                    var param = DeserializePipelineOverrideJsonc(selectAdvanced.PipelineOverride);
                    //       Instance.NodeDictionary = Instance.NodeDictionary.MergeMaaNodes(param);
                    taskModels.Merge(param);
                }
            }
        }
    }

    /// <summary>
    /// 处理 option 列表（支持 select/switch/input 类型及子配置项）
    /// </summary>
    /// <param name="taskModels">任务参数</param>
    /// <param name="allOptions">任务的所有 option 列表</param>
    /// <param name="optionNamesToProcess">要处理的 option 名称列表（null 表示处理所有直接引用的 options）</param>
    /// <param name="processedOptions">已处理的 option 名称（避免重复处理）</param>
    private void ProcessOptions(
        ref MaaToken taskModels,
        List<MaaInterface.MaaInterfaceSelectOption> allOptions,
        List<string>? optionNamesToProcess = null,
        HashSet<string>? processedOptions = null)
    {
        processedOptions ??= new HashSet<string>();
        var currentControllerName = GetCurrentControllerNameForOptionMerge();
        var currentResourceName = ViewModel?.CurrentResource;

        // 确定要处理的 options
        IEnumerable<MaaInterface.MaaInterfaceSelectOption> optionsToProcess;

        if (optionNamesToProcess == null)
        {
            // 根级调用：处理所有 options（按顺序）
            optionsToProcess = allOptions;
        }
        else
        {
            // 递归调用：只处理指定名称的 options
            optionsToProcess = allOptions.Where(o => optionNamesToProcess.Contains(o.Name ?? string.Empty));
        }

        foreach (var selectOption in optionsToProcess)
        {
            var optionName = selectOption.Name ?? string.Empty;

            // 避免重复处理同一个 option
            if (processedOptions.Contains(optionName))
                continue;

            processedOptions.Add(optionName);

            if (Interface?.Option?.TryGetValue(optionName, out var interfaceOption) != true)
                continue;

            // v2.3.1: 不适用于当前 controller/resource 的 option 视为未激活，
            // 它自身及其子 option 都不参与 pipeline_override 合并。
            if (!MaaInterfaceActivationHelper.IsOptionApplicable(
                    Interface,
                    interfaceOption,
                    currentControllerName,
                    currentResourceName))
            {
                continue;
            }

            // 处理 checkbox 类型（多选，任务 10）
            if (interfaceOption.IsCheckbox && interfaceOption.Cases != null)
            {
                var selectedCases = selectOption.SelectedCases ?? new List<string>();
                var checkboxOverride = new Dictionary<string, JToken>();
                // 按 cases 定义顺序合并所有选中 case 的 pipeline_override
                foreach (var caseItem in interfaceOption.Cases)
                {
                    if (caseItem.Name != null && selectedCases.Contains(caseItem.Name))
                    {
                        if (caseItem.PipelineOverride != null)
                        {
                            MergePipelineOverrideDictionary(checkboxOverride, caseItem.PipelineOverride);
                        }

                        // 递归处理被选中 case 的子配置项
                        if (caseItem.Option != null && caseItem.Option.Count > 0)
                        {
                            var unprocessedSubOptionNames = caseItem.Option
                                .Where(name => !processedOptions.Contains(name))
                                .ToList();

                            if (unprocessedSubOptionNames.Count > 0 && selectOption.SubOptions != null)
                            {
                                var subOptionsToProcess = selectOption.SubOptions
                                    .Where(s => unprocessedSubOptionNames.Contains(s.Name ?? string.Empty))
                                    .ToList();

                                if (subOptionsToProcess.Count > 0)
                                {
                                    ProcessOptions(ref taskModels, subOptionsToProcess, unprocessedSubOptionNames, processedOptions);
                                }
                            }

                            var missingSubOptionNames = unprocessedSubOptionNames
                                .Where(name => !processedOptions.Contains(name))
                                .ToList();

                            if (missingSubOptionNames.Count > 0)
                            {
                                var defaultSubOptions = CreateDefaultSelectOptions(missingSubOptionNames);
                                if (defaultSubOptions.Count > 0)
                                {
                                    ProcessOptions(ref taskModels, defaultSubOptions, missingSubOptionNames, processedOptions);
                                }
                            }
                        }
                    }
                }

                if (checkboxOverride.Count > 0)
                    taskModels.Merge(checkboxOverride);
            }
            // 处理 input 类型
            else if (interfaceOption.IsInput)
            {
                if ((selectOption.Data == null || selectOption.Data.Count == 0) && interfaceOption.Inputs is { Count: > 0 })
                {
                    selectOption.Data = interfaceOption.Inputs
                        .Where(input => !string.IsNullOrEmpty(input.Name))
                        .ToDictionary(input => input.Name!, input => input.Default ?? string.Empty);
                }

                // 运行前始终按最新 Data 重建，避免 UI 某些路径未刷新缓存时继续使用旧值。
                string? pipelineOverride = selectOption.PipelineOverride;
                if (selectOption.Data != null && interfaceOption.PipelineOverride != null)
                {
                    pipelineOverride = interfaceOption.GenerateProcessedPipeline(
                        selectOption.Data.Where(kv => kv.Value != null)
                            .ToDictionary(kv => kv.Key, kv => kv.Value!));
                    selectOption.PipelineOverride = pipelineOverride;
                }

                if (!string.IsNullOrWhiteSpace(pipelineOverride) && pipelineOverride != "{}")
                {
                    var param = DeserializePipelineOverrideJsonc(pipelineOverride);
                    taskModels.Merge(param);
                }
            }
            // 处理 select/switch 类型
            else if (selectOption.Index is int index
                     && interfaceOption.Cases is { } cases
                     && index >= 0
                     && index < cases.Count)
            {
                var selectedCase = cases[index];

                // 合并当前 case 的 pipeline_override
                if (selectedCase.PipelineOverride != null)
                {
                    taskModels.Merge(selectedCase.PipelineOverride);
                }

                // 只递归处理被选中 case 的子配置项（且未被处理过的）
                if (selectedCase.Option != null && selectedCase.Option.Count > 0)
                {
                    // 过滤掉已处理的
                    var unprocessedSubOptionNames = selectedCase.Option
                        .Where(name => !processedOptions.Contains(name))
                        .ToList();

                    if (unprocessedSubOptionNames.Count > 0 && selectOption.SubOptions != null)
                    {
                        // 从 selectOption.SubOptions 中获取子选项（已保存的用户选择值）
                        var subOptionsToProcess = selectOption.SubOptions
                            .Where(s => unprocessedSubOptionNames.Contains(s.Name ?? string.Empty))
                            .ToList();

                        if (subOptionsToProcess.Count > 0)
                        {
                            ProcessOptions(ref taskModels, subOptionsToProcess, unprocessedSubOptionNames, processedOptions);
                        }
                    }

                    var missingSubOptionNames = unprocessedSubOptionNames
                        .Where(name => !processedOptions.Contains(name))
                        .ToList();

                    if (missingSubOptionNames.Count > 0)
                    {
                        var defaultSubOptions = CreateDefaultSelectOptions(missingSubOptionNames);
                        if (defaultSubOptions.Count > 0)
                        {
                            ProcessOptions(ref taskModels, defaultSubOptions, missingSubOptionNames, processedOptions);
                        }
                    }
                }
            }
        }
    }

    /// <summary>
    /// 合并同一个 checkbox 的多个选中 case，保留同一 node 下不同 action 参数字段。
    /// </summary>
    private static void MergePipelineOverrideDictionary(
        Dictionary<string, JToken> target,
        Dictionary<string, JToken> source)
    {
        foreach (var (name, value) in source)
        {
            if (target.TryGetValue(name, out var existing)
                && existing is JObject existingObject
                && value is JObject valueObject)
            {
                existingObject.Merge(valueObject, new JsonMergeSettings
                {
                    MergeArrayHandling = MergeArrayHandling.Replace,
                    MergeNullValueHandling = MergeNullValueHandling.Ignore
                });
            }
            else
            {
                target[name] = value.DeepClone();
            }
        }
    }

    private List<MaaInterface.MaaInterfaceSelectOption> CreateDefaultSelectOptions(IEnumerable<string> optionNames)
    {
        var result = new List<MaaInterface.MaaInterfaceSelectOption>();
        foreach (var optionName in optionNames.Distinct())
        {
            if (string.IsNullOrWhiteSpace(optionName) || Interface?.Option?.ContainsKey(optionName) != true)
                continue;

            var option = new MaaInterface.MaaInterfaceSelectOption
            {
                Name = optionName
            };
            TaskLoader.SetDefaultOptionValue(Interface, option);
            result.Add(option);
        }

        return result;
    }

    private string SerializeTaskParams(MaaToken taskModels)
    {
        // var settings = new JsonSerializerSettings
        // {
        //     Formatting = Formatting.Indented,
        //     NullValueHandling = NullValueHandling.Ignore,
        //     DefaultValueHandling = DefaultValueHandling.Ignore
        // };

        try
        {
            return taskModels.ToString();
            //     return JsonConvert.SerializeObject(taskModels.Tokens, settings);
        }
        catch (Exception)
        {
            return "{}";
        }
    }

    /// <summary>
    /// 构建本次运行的核心任务列表。自定编队勾选多个预设时，会按预设顺序展开为多次编队任务。
    /// </summary>
    private List<NodeAndParam> BuildTaskAndParams(List<DragItemViewModel> tasks, long runId)
    {
        var result = new List<NodeAndParam>();
        var index = 0;

        foreach (var task in tasks)
        {
            var presetIds = task.InterfaceItem?.Entry == "FormationConfig"
                ? GetSelectedFormationPresetIds(task)
                : [];

            if (presetIds.Count == 0)
            {
                result.Add(CreateNodeAndParam(task, ++index, runId, null));
                continue;
            }

            for (var i = 0; i < presetIds.Count; i++)
            {
                var node = CreateNodeAndParam(task, ++index, runId, presetIds[i]);
                node.IsContinuation = i > 0;
                result.Add(node);
            }
        }

        return result;
    }

    private static List<int> GetSelectedFormationPresetIds(DragItemViewModel task) =>
        TaskOptionGenerator.GetPresetIds(task.InterfaceItem?.Option?.FirstOrDefault(item => item.Name == FormationPresetOption));

    internal Custom.FormationContext Formation { get; } = new();
    internal InitialFormationRun? ActiveFormation => Volatile.Read(ref _activeFormation);
    private InitialFormationRun? _activeFormation;
    private bool _humanizationLogShown;

    private InitialFormationRun? CreateInitialFormation(MaaInterface.MaaInterfaceTask? definition)
    {
        var name = definition?.Entry switch
        {
            "Sortie" => SortieInitialFormationOption,
            "Activity" => ActivityInitialFormationOption,
            _ => null
        };
        if (name == null) return null;
        var option = definition?.Option?.FirstOrDefault(item => item.Name == name);
        if (option == null || (option.Index.HasValue ? option.Index != 0 : option.SelectedCases?.Contains("Yes") != true))
            return null;

        var ids = TaskOptionGenerator.GetPresetIds(option.SubOptions?.FirstOrDefault(item => item.Name == FormationPresetOption));
        var presets = InstanceConfiguration.GetValue<List<FormationPreset>>(ConfigurationKeys.FormationPresets, []);
        return new InitialFormationRun(ids, presets ?? []);
    }

    /// <summary>
    /// 按任务执行器定位所属处理器。多实例下「当前激活实例」可能不是正在执行任务的实例，
    /// 自定义动作与识别器必须用它来取所属实例的配置。
    /// </summary>
    public static MaaProcessor? ResolveByTasker(IMaaTasker? tasker)
    {
        if (tasker == null) return null;
        return Processors.FirstOrDefault(item => ReferenceEquals(item.MaaTasker, tasker));
    }

    /// <summary>
    /// 读取本实例已保存的任务列表；缓存为空（被惰性枚举污染或尚未同步）时回退到磁盘重新加载。
    /// </summary>
    public List<MaaInterface.MaaInterfaceTask> GetSavedTaskItems()
    {
        var savedTasks = InstanceConfiguration.GetValue(
            ConfigurationKeys.TaskItems,
            new List<MaaInterface.MaaInterfaceTask>());

        if (savedTasks == null || savedTasks.Count == 0)
        {
            InstanceConfiguration.ReloadFromDisk();
            savedTasks = InstanceConfiguration.GetValue(
                ConfigurationKeys.TaskItems,
                new List<MaaInterface.MaaInterfaceTask>());
        }

        return savedTasks ?? [];
    }

    /// <summary>从任务列表中定位「后勤」任务（远征沿用 entry = Expedition）。</summary>
    private static MaaInterface.MaaInterfaceTask? FindLogisticsTask(
        IEnumerable<MaaInterface.MaaInterfaceTask>? tasks)
        => tasks?.FirstOrDefault(t => t.Entry == "Expedition");

    /// <summary>
    /// 读取「后勤」任务中某支部队的远征地图序号：0 表示休息，1 起为地图；配置里找不到该选项时返回 null。
    /// 同步后勤合并与选图动作共用该入口，避免两侧读取不同实例或不同来源的配置。
    /// </summary>
    public int? GetLogisticsTeamMapIndex(string teamOptionName)
    {
        var option = ExpeditionOptionResolver.FindTeamMapOption(
            FindLogisticsTask(GetSavedTaskItems()), teamOptionName);
        return option?.Index;
    }

    /// <summary>读取指定队伍当前配置的必需成员名单。</summary>
    public string? GetLogisticsTeamMembers(string teamOptionName)
        => ExpeditionOptionResolver.FindTeamMembers(
            FindLogisticsTask(GetSavedTaskItems()),
            teamOptionName);

    /// <summary>把五支部队的地图序号整理成一行诊断文本，序号缺失时明确标注。</summary>
    private static string DescribeTeamIndexes(MaaInterface.MaaInterfaceTask? logisticsTask)
    {
        var teamOptionNames = new[] { "部队一", "部队二", "部队三", "部队四", "部队五" };
        if (logisticsTask?.Option == null)
            return "无（未找到后勤任务选项）";

        var teamOptions = ExpeditionOptionResolver.GetExpeditionOptionsForSync(logisticsTask);
        return string.Join(" ", teamOptionNames.Select(name =>
        {
            var option = teamOptions.FirstOrDefault(o => o.Name == name);
            if (option == null) return $"{name}=选项缺失";
            return $"{name}={option.Index?.ToString() ?? "未选择"}";
        }));
    }

    /// <summary>
    /// 把更新数据任务的「识别内容」与「触发间隔」合成一次 pipeline 注入：
    /// 判断 node 同时拿到触发间隔与识别范围，成功 node 只带识别范围。
    /// MaaFramework 对同一 node 的多层覆盖只保留最后一层，两个选项不能各自覆盖同一个 node。
    /// </summary>
    private void ApplyUpdateDataScheduleParams(ref MaaToken taskModels, MaaInterface.MaaInterfaceTask interfaceItem)
    {
        var scheduleKey = UpdateDataScheduleService.ResolveKey(interfaceItem);
        var interval = UpdateDataScheduleService.ResolveInterval(interfaceItem.Option);

        var checkNode = new JObject
        {
            ["recognition"] = new JObject
            {
                ["type"] = "Custom",
                ["param"] = new JObject
                {
                    ["custom_recognition"] = "UpdateDataIntervalRecognition",
                    ["custom_recognition_param"] = new JObject
                    {
                        ["interval"] = interval,
                        ["key"] = scheduleKey.StorageKey,
                        ["instance_id"] = InstanceId,
                    },
                },
            },
        };
        var markNode = new JObject
        {
            ["action"] = new JObject
            {
                ["type"] = "Custom",
                ["custom_action"] = "UpdateDataMarkSuccessAction",
                ["custom_action_param"] = new JObject
                {
                    ["key"] = scheduleKey.StorageKey,
                    ["instance_id"] = InstanceId,
                },
            },
        };

        taskModels.Merge(new Dictionary<string, JToken>
        {
            ["UD_IsIntervalDue"] = checkNode,
            ["UD_MarkSuccess"] = markNode,
        });

        LoggerHelper.Info($"[更新数据] 实例={InstanceId}，调度键={scheduleKey.StorageKey}，触发间隔={interval}");
    }

    private NodeAndParam CreateNodeAndParam(DragItemViewModel task, int index, long runId, int? formationPresetId, MaaInterface.MaaInterfaceTask? runtimeTask = null)
    {
        var definition = runtimeTask ?? task.InterfaceItem;
        if (runtimeTask == null && ActivityTaskResolver.IsAutomatic(definition))
        {
            var count = definition?.RepeatCount;
            LoggerHelper.Info($"[任务管线合并] 任务#{index} 名称=[{task.Name}] 入口=[Activity] 实际活动=[当前活动]");
            return new NodeAndParam
            {
                Index = index,
                Name = task.Name,
                Entry = "Activity",
                Count = count is > 0 ? count.Value : count == -1 ? -1 : definition?.Repeatable == true ? count ?? 1 : 1,
                SourceItem = task,
                RunId = runId,
                AutomaticActivityDefinition = definition!.Clone()
            };
        }
        var activityEntry = ActivityTaskResolver.ResolveEntry(definition);
        var taskModels = JsonConvert.DeserializeObject<Dictionary<string, JToken>>(JsonConvert.SerializeObject(definition?.PipelineOverride ?? new Dictionary<string, JToken>(), new JsonSerializerSettings()
        {
            Formatting = Formatting.Indented,
            NullValueHandling = NullValueHandling.Ignore,
            DefaultValueHandling = DefaultValueHandling.Ignore
        })).ToMaaToken();

        // PI v2.3.0 合并顺序：global_option < resource.option < controller.option < task.option
        // 1. 合并全局选项（global_option，最低优先级）
        MergeGlobalOptionParams(ref taskModels);

        // 2. 合并当前资源的全局选项参数（resource.option）
        MergeResourceOptionParams(ref taskModels);

        // 3. 合并当前控制器的选项参数（controller.option）
        MergeControllerOptionParams(ref taskModels);

        // 4. 合并任务自身的 option（task.option，最高优先级）
        UpdateTaskDictionary(ref taskModels, definition?.Option, definition?.Advanced);

        // 更新数据任务的识别范围与触发间隔分属两个选项，各自生成同名 node 覆盖时后者会丢掉前者，
        // 因此在合并完选项后，把两者合成一次注入。
        if (definition?.Entry == "UpdateData")
        {
            ApplyUpdateDataScheduleParams(ref taskModels, definition);
        }

        // 5. 同步后勤任务复用当前实例的远征队伍、修刀、内番和刷新间隔配置
        if (activityEntry is "Sortie" or "Underground" or "RegimentBattle" or "Hanapai" or "HyakkiEnhance" or "Hyakki" or "TacticalTraining" or "EdoCastle" or "DailyTask")
        {
            var syncExpEnabled = definition.Option
                ?.FirstOrDefault(o => (o.Name ?? string.Empty).EndsWith("同步远征")
                    || (o.Name ?? string.Empty).EndsWith("同步后勤"))
                ?.SelectedCases?.Contains(string.Empty) == true;

            if (syncExpEnabled)
            {
                var expTask = FindLogisticsTask(GetSavedTaskItems());

                // 诊断日志：同步后勤合并到的后勤任务与五支部队的地图序号。
                // 批量选图动作读取同一份数据，回归时可据此对齐两侧来源。
                LoggerHelper.Info(
                    // 日志工具会把中文消息里的半角括号与冒号转成全角并吃掉后续空格，
                    // 这里统一用逗号分隔，保证拼接结果可读。
                    $"[同步后勤] 任务={task.Name ?? definition?.Name ?? "<未命名>"}，实例={InstanceId}，" +
                    $"后勤任务={expTask?.Name ?? "null"}，entry={expTask?.Entry ?? "null"}，" +
                    $"部队Index：{DescribeTeamIndexes(expTask)}");

                if (expTask?.Option != null)
                {
                    var teamOptionNames = new List<string> { "部队一", "部队二", "部队三", "部队四", "部队五" };
                    var expeditionOptionNames = ExpeditionOptionResolver.GetSyncOptionNames(expTask, teamOptionNames);
                    ProcessOptions(ref taskModels, expTask.Option, expeditionOptionNames);
                    var repairOptionNames = new List<string> { "修刀" };
                    ProcessOptions(ref taskModels, expTask.Option, repairOptionNames);
                    var naibanOptionNames = new List<string> { "内番" };
                    ProcessOptions(ref taskModels, expTask.Option, naibanOptionNames);

                    var refreshOpt = expTask.Option.FirstOrDefault(o => o.Name == "RefreshInterval");
                    if (refreshOpt?.Data?.TryGetValue("seconds", out var secondsStr) == true
                        && int.TryParse(secondsStr, out var seconds))
                    {
                        var timerNext = activityEntry switch
                        {
                            "Sortie" => "S_NavigateToSortie",
                            "Underground" => "U_NavigateToActivity",
                            "Hanapai" => "HP_NavigateToActivity",
                            "HyakkiEnhance" => "HE_NavigateToActivity",
                            "Hyakki" => "HK_NavigateToActivity",
                            "TacticalTraining" => "TT_NavigateToActivity",
                            "EdoCastle" => "EC_NavigateToActivity",
                            "DailyTask" => "DT_ProjectRouter",
                            "RegimentBattle" => "RB_NavigateToActivity",
                            _ => null
                        };
                        if (timerNext == null)
                        {
                            LoggerHelper.Warning($"[同步后勤] 入口 {definition.Entry} 没有配置返回活动页的导航节点，跳过刷新间隔注入");
                        }
                        else
                        {
                            taskModels.Merge(new Dictionary<string, JToken>
                            {
                                ["E_TimerStart"] = new JObject
                                {
                                    ["action"] = new JObject
                                    {
                                        ["type"] = "Custom",
                                        ["custom_action"] = "ExpeditionTimerAction",
                                        ["custom_action_param"] = new JObject
                                        {
                                            ["mode"] = "start",
                                            ["interval"] = seconds
                                        }
                                    },
                                    ["next"] = new JArray(timerNext)
                                },
                                ["E_SmartWait"] = new JObject
                                {
                                    ["action"] = new JObject
                                    {
                                        ["type"] = "Custom",
                                        ["custom_action"] = "SmartWaitAction",
                                        ["custom_action_param"] = new JObject { ["interval"] = seconds }
                                    }
                                },
                                ["U_SmartWait"] = new JObject
                                {
                                    ["action"] = new JObject
                                    {
                                        ["type"] = "Custom",
                                        ["custom_action"] = "SmartWaitAction",
                                        ["custom_action_param"] = new JObject { ["interval"] = seconds }
                                    }
                                }
                            });
                        }
                    }
                }
            }
        }

        var taskName = task.Name;
        if (definition?.Entry == "FormationConfig"
            && ApplyFormationPresetOverride(ref taskModels, task, formationPresetId) is { } presetName)
            taskName = $"{taskName}「{presetName}」";

        // 每次运行显式注入当前任务的跳过位置，空数组用于清除上次运行的选择。
        var dragNodeName = CaptainSettingsDecision.GetDragNodeName(activityEntry);
        if (dragNodeName != null)
        {
            var captainParams = new JObject
            {
                ["skip_positions"] = new JArray(CaptainSettingsHelper.GetSelectedSkipPositions(definition)),
                ["sort_by_fatigue"] = CaptainSettingsHelper.IsFatigueSortEnabled(definition)
            };
            var dragOverride = new JObject
            {
                ["action"] = new JObject { ["custom_action_param"] = captainParams }
            };
            if (dragNodeName == "SP_DragCaptain")
            {
                dragOverride["recognition"] = new JObject
                {
                    ["param"] = new JObject { ["custom_recognition_param"] = captainParams.DeepClone() }
                };
            }
            taskModels.Merge(new Dictionary<string, JToken> { [dragNodeName] = dragOverride });
        }

        var taskParams = SerializeTaskParams(taskModels);
        // 常驻作战与其它任务一致，轮数直接取任务级重复次数（过去与异去共用同一份设置）。
        var repeatCount = definition?.RepeatCount;
        // var settings = new JsonSerializerSettings
        // {
        //     Formatting = Formatting.Indented,
        //     NullValueHandling = NullValueHandling.Ignore,
        //     DefaultValueHandling = DefaultValueHandling.Ignore
        // };
        // var json = JsonConvert.SerializeObject(Instance.BaseNodes, settings);
        //
        // var tasks = JsonConvert.DeserializeObject<Dictionary<string, MaaNode>>(json, settings);
        // tasks = tasks.MergeMaaNodes(taskModels);
        if (runtimeTask == null) LoggerHelper.Info($"[任务管线合并] 任务#{index} 名称=[{task.Name ?? definition?.Name ?? "<未命名>"}] 入口=[{definition?.Entry ?? "<空>"}] 实际活动=[{activityEntry}] 参数={taskParams}");
        return new NodeAndParam
        {
            Index = index,
            Name = taskName,
            Entry = definition?.Entry,
            Count = repeatCount is > 0
                ? repeatCount.Value
                : (repeatCount == -1
                    ? -1
                    : (definition?.Repeatable == true ? (repeatCount ?? 1) : 1)),
            // Tasks = tasks,
            Param = taskParams,
            InitialFormation = CreateInitialFormation(definition),
            SourceItem = task,
            RunId = runId
        };
    }

    /// <summary>注入自定编队参数，返回同一份预设的日志显示名。</summary>
    private string? ApplyFormationPresetOverride(ref MaaToken taskModels, DragItemViewModel task, int? formationPresetId)
    {
        var presetId = formationPresetId ?? GetSelectedFormationPresetIds(task).FirstOrDefault();
        if (presetId <= 0) return null;

        var presets = InstanceConfiguration.GetValue<List<MFAAvalonia.Models.FormationPreset>>(
            ConfigurationKeys.FormationPresets, []);
        var preset = presets?.FirstOrDefault(item => item.Id == presetId);
        if (preset == null)
        {
            LoggerHelper.Warning($"[FormationConfig] 未找到预设 {presetId}，跳过编队参数注入");
            return $"预设{presetId}";
        }

        taskModels.Merge(BuildFormationOverrides(preset, false));
        return preset.GetDisplayName();
    }

    internal static Dictionary<string, JToken> BuildFormationOverrides(FormationPreset preset, bool initial)
    {
        preset.EnsureSlots();
        var presetId = preset.Id;
        var team = Math.Clamp(preset.Team, 1, 5);
        var recordSlot = preset.ResolveRecordSlot();
        var overrides = new Dictionary<string, JToken>
        {
            ["FormationConfig"] = new JObject
            {
                ["action"] = new JObject
                {
                    ["type"] = "Custom",
                    ["custom_action"] = "FormationConfigAction",
                    ["custom_action_param"] = new JObject { ["preset_id"] = presetId },
                },
            },
            ["FC_ClickTeam"] = new JObject
            {
                ["action"] = new JObject
                {
                    ["param"] = new JObject { ["target"] = new JArray(FormationTeamClickCoords[team - 1]) },
                },
            },
            ["FC_ConfirmTeam"] = new JObject
            {
                ["recognition"] = new JObject
                {
                    ["param"] = new JObject { ["roi"] = new JArray(FormationTeamVerifyRois[team - 1]) },
                },
            },
            ["FC_ClickEquipCond4"] = new JObject
            {
                ["action"] = new JObject
                {
                    ["param"] = new JObject
                    {
                        ["target"] = new JArray(FormationEquipTeamClickCoords[team - 1]),
                    },
                },
            },
            ["FC_ClickRecordSlot"] = new JObject
            {
                ["action"] = new JObject
                {
                    ["param"] = new JObject { ["target"] = new JArray(FormationRecordSlotClickCoords[recordSlot - 1]) },
                },
            },
            ["FC_UseRecord_Step2_SelectRecord"] = new JObject
            {
                ["action"] = new JObject
                {
                    ["param"] = new JObject { ["target"] = new JArray(FormationRecordSlotClickCoords[recordSlot - 1]) },
                },
            },
            ["FC_ForceRecallFindTeamRegion1"] = new JObject
            {
                ["recognition"] = new JObject
                {
                    ["param"] = new JObject { ["expected"] = $"第{team}部队" },
                },
            },
            ["FC_ForceRecallFindTeamRegion2"] = new JObject
            {
                ["recognition"] = new JObject
                {
                    ["param"] = new JObject { ["expected"] = $"第{team}部队" },
                },
            },
            ["FC_ForceRecallFindTeamRegion3"] = new JObject
            {
                ["recognition"] = new JObject
                {
                    ["param"] = new JObject { ["expected"] = $"第{team}部队" },
                },
            },
            ["FC_ForceRecallFindTeamRegion4"] = new JObject
            {
                ["recognition"] = new JObject
                {
                    ["param"] = new JObject { ["expected"] = $"第{team}部队" },
                },
            },
        };

        // 每份预设显式写回两种开关值，避免同一作战上下文沿用上一份预设的分支。
        void Enable(string name, bool value) => overrides[name] = new JObject { ["enabled"] = value };
        var use = preset.UseGameFormationRecordOnly;
        var save = preset.SaveGameFormationRecordOnly;
        var clear = !save && preset.ClearEquipmentBeforeFormation;
        Enable("FC_StartRecall", !save && preset.ForceRecallExpeditionBeforeUsingRecord);
        Enable("FC_SaveOnly", save);
        Enable("FC_UseOnly", use && !clear);
        Enable("FC_ClearFirst", clear);
        Enable("FC_UseAfterClear", use && clear);
        Enable("FC_FinishWithoutSaving", !preset.SaveGameFormationRecordAfterFormation);
        Enable("FC_SwordUnavailable", false);
        for (var slot = 2; slot <= 6; slot++)
            Enable($"FC_NextSlot{slot}", !use && !save && !string.IsNullOrWhiteSpace(preset.Slots[slot - 1].Sword));

        if (initial)
        {
            overrides.Remove("FormationConfig");
            Enable("FC_InitialPresetDone", true);
            Enable("FC_ResumeSortie", true);
            Enable("FC_InterruptedAfterEquip", false);
            Enable("FC_ResumeAfterRecall", true);
            Enable("FC_RecallBlocked", true);
            Enable("FC_FinishAtTeamSelect", false);
            Enable("FC_BackToHome", false);
        }
        return overrides;
    }

    /// <summary>
    /// 合并全局选项参数（global_option，最低优先级）
    /// </summary>
    /// <param name="taskModels">任务参数</param>
    private void MergeGlobalOptionParams(ref MaaToken taskModels)
    {
        var globalSelectOptions = Interface?.GlobalSelectOptions;
        if (globalSelectOptions == null || globalSelectOptions.Count == 0)
            return;

        ProcessOptions(ref taskModels, globalSelectOptions);
    }

    /// <summary>
    /// 合并当前资源的全局选项参数到任务参数中（resource.option）
    /// </summary>
    private void MergeResourceOptionParams(ref MaaToken taskModels)
    {
        // 获取当前资源
        var currentResourceName = ViewModel?.CurrentResource;
        var currentResource = ViewModel?.CurrentResources
            .FirstOrDefault(r => r.Name == currentResourceName);

        if (currentResource?.SelectOptions == null || currentResource.SelectOptions.Count == 0)
            return;

        // 查找任务列表中的资源设置项，获取用户选择的值
        var resourceOptionItem = ViewModel?.TaskItemViewModels
            .FirstOrDefault(t => t.IsResourceOptionItem && t.ResourceItem?.Name == currentResourceName);

        var selectOptions = resourceOptionItem?.ResourceItem?.SelectOptions ?? currentResource.SelectOptions;

        // 处理资源的全局选项
        ProcessOptions(ref taskModels, selectOptions);
    }

    /// <summary>
    /// 合并当前控制器的选项参数（controller.option）
    /// </summary>
    private void MergeControllerOptionParams(ref MaaToken taskModels)
    {
        var controllerType = ViewModel?.CurrentController ?? MaaControllerTypes.Adb;
        var controllerName = controllerType.ToJsonKey();
        var controllerConfig = Interface?.Controller?.FirstOrDefault(c =>
            c.Type != null && c.Type.Equals(controllerName, StringComparison.OrdinalIgnoreCase));

        var selectOptions = controllerConfig?.SelectOptions;
        if (selectOptions == null || selectOptions.Count == 0)
            return;

        ProcessOptions(ref taskModels, selectOptions);
    }

    private string? GetCurrentControllerNameForOptionMerge()
    {
        var controllerType = ViewModel?.CurrentController ?? MaaControllerTypes.None;
        return MaaInterfaceActivationHelper.ResolveControllerName(Interface, controllerType)
            ?? controllerType.ToJsonKey();
    }

    private void InitializeConnectionTasksAsync(CancellationToken token)
    {
        TaskQueue.Enqueue(CreateMFATask(LangKeys.Prescript.ToLocalization(), async () =>
        {
            await TaskManager.RunTaskAsync(async () => await RunScript(), token: token, name: "启动附加开始脚本");
        }));

        TaskQueue.Enqueue(CreateMFATask(LangKeys.Connection.ToLocalization(), async () =>
        {
            await HandleDeviceConnectionAsync(token);
        }));

        TaskQueue.Enqueue(CreateMFATask(LangKeys.PerformanceBenchmark.ToLocalization(), async () =>
        {
            await MeasureScreencapPerformanceAsync(token);
        }));
    }

    public async Task MeasureScreencapPerformanceAsync(CancellationToken token)
    {
        await TaskManager.RunTaskAsync(async () =>
        {
            token.ThrowIfCancellationRequested();
            await MeasureExecutionTimeAsync(async () =>
            {
                token.ThrowIfCancellationRequested();
                var controller = MaaTasker?.Controller;
                if (controller == null)
                    throw new InvalidOperationException("截图测试失败：控制器未初始化。");

                var status = controller.Screencap().Wait();
                if (status == MaaJobStatus.Succeeded)
                    return;

                if (await FallbackToDefaultScreencapAsync(status, token))
                    return;

                throw new InvalidOperationException($"截图测试失败：状态={status}。");
            });
        }, token: token, name: "截图测试");
    }

    /// <summary>
    /// MuMu 专用截图通道在运行期间失效时，改用通用 ADB 截图并重建主任务执行器。
    /// </summary>
    private async Task<bool> FallbackToDefaultScreencapAsync(MaaJobStatus failedStatus, CancellationToken token)
    {
        var currentScreenCap = Config.AdbDevice.ScreenCap;
        var fallbackScreenCap = MaaAdbConnectionFallback.GetFallbackScreenCap(currentScreenCap);
        if (fallbackScreenCap == currentScreenCap)
            return false;

        LoggerHelper.Warning(
            $"截图方式 {currentScreenCap} 运行时截图失败：状态={failedStatus}；回退到 {fallbackScreenCap} 并重新连接。");
        Config.AdbDevice.ScreenCap = fallbackScreenCap;
        SetTasker();

        var tasker = await GetTaskerAsync(token);
        if (tasker?.Controller == null)
        {
            LoggerHelper.Error($"截图方式回退到 {fallbackScreenCap} 后，控制器重新初始化失败。");
            return false;
        }

        var fallbackStatus = tasker.Controller.Screencap().Wait();
        if (fallbackStatus == MaaJobStatus.Succeeded)
        {
            LoggerHelper.Info($"截图方式已回退到 {fallbackScreenCap}，截图测试通过。");
            return true;
        }

        LoggerHelper.Error($"截图方式回退到 {fallbackScreenCap} 后截图仍失败：状态={fallbackStatus}。");
        return false;
    }

    async private Task HandleDeviceConnectionAsync(CancellationToken token, bool showMessage = true)
    {
        await _connectionGate.WaitAsync(token);
        Interlocked.Exchange(ref _isConnecting, 1);

        var previousSuppressConnectionAttemptErrorToast = _suppressConnectionAttemptErrorToast;
        _suppressConnectionAttemptErrorToast = true;

        try
        {
            if (ViewModel?.IsConnected == true && MaaTasker?.Controller?.IsConnected == true)
            {
                return;
            }

            if (ViewModel?.IsConnected == true && MaaTasker?.Controller?.IsConnected != true)
            {
                LoggerHelper.Warning("检测到 UI 连接状态与底层控制器状态不一致，准备重新建立连接。");
                ViewModel.SetConnected(false);
            }

            var controllerType = ViewModel?.CurrentController ?? MaaControllerTypes.Adb;
            // Android interfaces commonly declare an ADB controller for compatibility,
            // but the registered platform factory owns the complete connection lifecycle.
            var isPlatformController = PlatformControllerFactory.CanInitializeWithoutDevice;
            var isAdb = controllerType == MaaControllerTypes.Adb && !isPlatformController;
            var isPlayCover = controllerType == MaaControllerTypes.PlayCover;
            var strictRecoveryTarget = isAdb && ShouldStrictMatchSavedAdbTarget();
            ViewModel?.SetAdbRecoverySelectionLock(strictRecoveryTarget);
            var targetKey = controllerType switch
            {
                MaaControllerTypes.Adb when !isPlatformController => LangKeys.Emulator,
                MaaControllerTypes.Win32 => LangKeys.Window,
                MaaControllerTypes.PlayCover => LangKeys.TabPlayCover,
                _ => LangKeys.Window
            };
            var beforeTask = InstanceConfiguration.GetValue(ConfigurationKeys.BeforeTask, "None");
            var delayFingerprintMatching = beforeTask.Contains("StartupSoftware", StringComparison.OrdinalIgnoreCase);

            if (showMessage)
                AddLogByKey(LangKeys.ConnectingTo, (IBrush?)null, true, true, targetKey);
            else
                ToastHelper.Info(LangKeys.Tip.ToLocalization(), LangKeys.ConnectingTo.ToLocalizationFormatted(true, targetKey));

            if (isAdb)
            {
                await EnsureAdbTargetReadyAsync(token, showMessage, delayFingerprintMatching);
            }

            if (!isPlatformController && !isPlayCover && ViewModel?.CurrentDevice == null && InstanceConfiguration.GetValue(ConfigurationKeys.AutoDetectOnConnectionFailed, true) && !delayFingerprintMatching)
                ViewModel?.TryReadAdbDeviceFromConfig(false, true, true, false, strictRecoveryTarget);

            var tuple = await TryConnectAsync(token);
            var connected = tuple.Item1;
            var shouldRetry = tuple.Item3;

            if (!connected && isAdb && !tuple.Item2 && shouldRetry)
            {
                connected = await HandleAdbConnectionAsync(token, showMessage);
            }
            else if (!connected && controllerType == MaaControllerTypes.Win32 && !tuple.Item2 && shouldRetry)
            {
                await RetryConnectionAsync(CancellationToken.None, showMessage, StartSoftware, LangKeys.TryToStartGame,
                    InstanceConfiguration.GetValue(ConfigurationKeys.RetryOnDisconnectedWin32, false),
                    () =>
                    {
                        if (InstanceConfiguration.GetValue(ConfigurationKeys.AutoDetectOnConnectionFailed, true))
                            ViewModel?.TryReadAdbDeviceFromConfig(false, true, true, false);
                    });
            }

            if (!connected)
            {
                _suppressConnectionAttemptErrorToast = previousSuppressConnectionAttemptErrorToast;
                if (!tuple.Item2 && shouldRetry)
                    HandleConnectionFailureAsync(controllerType, token);
                var connectionException = new InvalidOperationException(ConnectionFailedAfterAllRetriesMessage);
                connectionException.Data["controller.type"] = controllerType.ToString();
                // Exhausted connection retries are a user/device state, not an application
                // exception. Keep the task failure detail without creating a Sentry issue.
                TelemetryService.RecordTaskFailure(InstanceId, "connection_failed", "connection", "retries_exhausted");
                throw connectionException;
            }

            if (isAdb)
            {
                ViewModel?.SetAdbRecoverySelectionLock(false);
                ViewModel?.SyncCurrentAdbSelectionToActiveConfig();
            }

            ViewModel?.SetConnected(true);
        }
        finally
        {
            ViewModel?.SetAdbRecoverySelectionLock(false);
            _suppressConnectionAttemptErrorToast = previousSuppressConnectionAttemptErrorToast;
            Interlocked.Exchange(ref _isConnecting, 0);
            _connectionGate.Release();
        }
    }

    private async Task EnsureAdbTargetReadyAsync(CancellationToken token, bool showMessage, bool delayFingerprintMatching)
    {
        if (ViewModel == null)
            return;

        var strictRecoveryTarget = ShouldStrictMatchSavedAdbTarget();

        if (InstanceConfiguration.GetValue(ConfigurationKeys.AutoDetectOnConnectionFailed, true) && !delayFingerprintMatching)
        {
            ViewModel.TryReadAdbDeviceFromConfig(false, true, true, false, strictRecoveryTarget);
            if (!string.IsNullOrWhiteSpace(Config.AdbDevice.AdbSerial))
                return;
        }

        var hasValidAdbSerial = !string.IsNullOrWhiteSpace(Config.AdbDevice.AdbSerial);
        if (hasValidAdbSerial)
            return;

        if (InstanceConfiguration.GetValue(ConfigurationKeys.AutoDetectOnConnectionFailed, true) && !delayFingerprintMatching)
        {
            ViewModel.TryReadAdbDeviceFromConfig(false, true, true, false, strictRecoveryTarget);
            hasValidAdbSerial = !string.IsNullOrWhiteSpace(Config.AdbDevice.AdbSerial);
            if (hasValidAdbSerial)
                return;
        }

        if (!ShouldLaunchEmulatorOnConnectionFailure())
            return;

        if (!CanStartSoftware(out var reason))
        {
            LoggerHelper.Warning($"连接前跳过自动启动模拟器：{reason}");
            return;
        }

        LoggerHelper.Info("ADB 连接目标为空，首次连接前尝试先启动模拟器。");
        await RetryConnectionAsync(token, showMessage, StartSoftware, LangKeys.TryToStartEmulator, true, () =>
        {
            if (InstanceConfiguration.GetValue(ConfigurationKeys.AutoDetectOnConnectionFailed, true))
                ViewModel.TryReadAdbDeviceFromConfig(false, true, true, false, true);
        });
    }

    async private Task<bool> HandleAdbConnectionAsync(CancellationToken token, bool showMessage = true)
    {
        bool connected = false;
        var strictRecoveryTarget = ShouldStrictMatchSavedAdbTarget();
        var retrySteps = new List<Func<CancellationToken, Task<bool>>>
        {
            async t =>
            {
                if (!ShouldLaunchEmulatorOnConnectionFailure())
                    return false;

                if (!CanStartSoftware(out var reason))
                {
                    LoggerHelper.Warning($"ADB 连接失败后跳过自动启动模拟器：{reason}");
                    return false;
                }

                LoggerHelper.Warning("ADB 连接失败，正在尝试启动模拟器并刷新设备目标。");
                return await RetryConnectionAsync(t, showMessage, StartSoftware, LangKeys.TryToStartEmulator, true,
                    () => ViewModel?.TryReadAdbDeviceFromConfig(false, true,
                        InstanceConfiguration.GetValue(ConfigurationKeys.AutoDetectOnConnectionFailed, true), false, strictRecoveryTarget));
            },
            async t => await RetryConnectionAsync(t, showMessage, ReconnectByAdb, LangKeys.TryToReconnect),
            async t => await RetryConnectionAsync(t, showMessage, RestartAdb, LangKeys.RestartAdb, InstanceConfiguration.GetValue(ConfigurationKeys.AllowAdbRestart, true)),
            async t => await RetryConnectionAsync(t, showMessage, HardRestartAdb, LangKeys.HardRestartAdb, InstanceConfiguration.GetValue(ConfigurationKeys.AllowAdbHardRestart, true))
        };

        foreach (var step in retrySteps)
        {
            if (token.IsCancellationRequested) break;
            connected = await step(token);
            if (connected) break;
        }

        return connected;
    }

    private bool ShouldStrictMatchSavedAdbTarget()
    {
        return (ViewModel?.CurrentController ?? MaaControllerTypes.Adb) == MaaControllerTypes.Adb
            && InstanceConfiguration.GetValue(ConfigurationKeys.RememberAdb, true)
            && InstanceConfiguration.TryGetValue(ConfigurationKeys.AdbDevice, out AdbDeviceInfo _,
                new UniversalEnumConverter<AdbInputMethods>(), new UniversalEnumConverter<AdbScreencapMethods>())
            && ShouldLaunchEmulatorOnConnectionFailure()
            && CanStartSoftware(out _);
    }

    private bool ShouldLaunchEmulatorOnConnectionFailure() => TaskRecoveryMonitor.ShouldStartEmulator(
        InstanceConfiguration.GetValue(ConfigurationKeys.RetryOnDisconnected, false),
        InstanceConfiguration.GetValue(ConfigurationKeys.AllowAdbRestart, true),
        InstanceConfiguration.GetValue(ConfigurationKeys.AllowAdbHardRestart, true));

    async private Task<bool> RetryConnectionAsync(CancellationToken token, bool showMessage, Func<Task> action, string logKey, bool enable = true, Action? other = null)
    {
        if (!enable) return false;
        token.ThrowIfCancellationRequested();
        if (showMessage)
            AddLog(LangKeys.ConnectFailed.ToLocalization() + "\n" + logKey.ToLocalization(), (IBrush?)null);
        else
            ToastHelper.Info(LangKeys.ConnectFailed.ToLocalization(), logKey.ToLocalization());
        await action();
        if (token.IsCancellationRequested)
        {
            Stop(MFATask.MFATaskStatus.STOPPED);
            return false;
        }
        other?.Invoke();
        var tuple = await TryConnectAsync(token);
        // 如果不应该重试（Agent启动失败或资源加载失败），直接返回 false
        if (!tuple.Item3)
        {
            return false;
        }
        return tuple.Item1;
    }

    async private Task<(bool, bool, bool)> TryConnectAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var tuple = await GetTaskerAndBoolAsync(token);
        return (tuple.Item1 is { IsInitialized: true }, tuple.Item2, tuple.Item3);
    }

    private void HandleConnectionFailureAsync(MaaControllerTypes controllerType, CancellationToken token)
    {
        // 如果 token 已取消，不需要再调用 Stop，因为已经在其他地方处理了
        if (token.IsCancellationRequested)
        {
            LoggerHelper.Info("处理连接失败时发现令牌已取消，跳过 Stop 调用。");
            return;
        }
        AddLogByKey(LangKeys.ConnectFailed, (IBrush?)null);
        ViewModel?.SetConnected(false);
        var targetKey = controllerType switch
        {
            MaaControllerTypes.Adb => LangKeys.Emulator,
            MaaControllerTypes.Win32 => LangKeys.Window,
            MaaControllerTypes.PlayCover => LangKeys.TabPlayCover,
            _ => LangKeys.Window
        };
        ToastHelper.Warn(LangKeys.Warning_CannotConnect.ToLocalizationFormatted(true, targetKey));
        Stop(MFATask.MFATaskStatus.STOPPED);
    }


    private void AddCoreTasksAsync(List<NodeAndParam> taskAndParams, CancellationToken token)
    {
        for (var i = 0; i < taskAndParams.Count; i++)
        {
            var task = taskAndParams[i];
            TaskQueue.Enqueue(CreateMaaFWTask(task.Name,
                async () =>
                {
                    token.ThrowIfCancellationRequested();
                    // if (task.Tasks != null)
                    //     NodeDictionary = task.Tasks;
                    return await RunCoreTaskAsync(task, token);
                }, task.Count ?? 1, task.SourceItem, task.RunId, isOrdinaryTask: true
            ));

            // 最后一个任务后不插入；MFAA 特殊任务不需要先回本丸；同一任务展开出的后续项之间同样不需要。
            if (i < taskAndParams.Count - 1
                && !taskAndParams[i + 1].IsContinuation
                && TaskQueueContinuationPolicy.ShouldInsertGoHome(taskAndParams[i + 1].Entry))
            {
                TaskQueue.Enqueue(CreateMaaFWTask("回本丸", async () =>
                {
                    // 合并全局选项 override（如卡死重启禁用的兜底节点），
                    // 避免内部任务以 "{}" 启动导致兜底未被禁用、卡死时无限空转
                    return await TryRunTasksAsync(MaaTasker, "GoHome", BuildGoHomeParam(), token);
                }));
            }
        }
    }

    /// <summary>自动活动先完成页面识别，再使用独立快照生成本次执行参数。</summary>
    private async Task<MaaJobStatus> RunCoreTaskAsync(NodeAndParam task, CancellationToken token)
    {
        using var dataScope = HonmaruProfileService.PushScope(
            Volatile.Read(ref _runHonmaruId) ?? HonmaruProfileService.GetBoundHonmaruId(InstanceId));
        var needsWarehouse = task.Entry is "UpdateData" or "Warehouse" or "Warehouse_Start";
        var needsSwordBook = task.Entry is "UpdateData" or "SwordBook" or "SwordBookScan";
        using var warehouseLease = needsWarehouse
            ? HonmaruCollectionLeaseService.TryAcquire(HonmaruProfileService.CurrentId, "warehouse")
                ?? throw new InvalidOperationException("该本丸正在采集仓库数据，请等待采集结束。")
            : null;
        using var swordBookLease = needsSwordBook
            ? HonmaruCollectionLeaseService.TryAcquire(HonmaruProfileService.CurrentId, "swordbook")
                ?? throw new InvalidOperationException("该本丸正在采集刀帐数据，请等待采集结束。")
            : null;

        if (task.AutomaticActivityDefinition == null)
            return await RunOperationAsync(task, token);

        if (task.ResolvedActivity == null)
        {
            var entry = await DetectCurrentActivityAsync(token);
            token.ThrowIfCancellationRequested();
            var definition = ActivityTaskResolver.CreateResolvedTask(task.AutomaticActivityDefinition, entry,
                Interface ?? throw new InvalidOperationException("活动资源未加载。"));
            task.ResolvedActivityDefinition = definition;
            task.ResolvedActivity = CreateNodeAndParam(task.SourceItem!, task.Index, task.RunId, null, definition);
            AddLog($"当前活动：{ActivityTaskResolver.GetActivityName(entry)}，使用该活动已保存的设置。");
        }

        var resolved = task.ResolvedActivity;
        LoggerHelper.Info($"[当前活动识别] 任务=[{task.Name}] 实际活动=[{ActivityTaskResolver.ResolveEntry(task.ResolvedActivityDefinition)}]");
        Volatile.Write(ref _activeRuntimeTaskDefinition, task.ResolvedActivityDefinition);
        try
        {
            return await RunOperationAsync(resolved, token);
        }
        finally
        {
            Volatile.Write(ref _activeRuntimeTaskDefinition, null);
        }
    }

    private async Task<MaaJobStatus> RunOperationAsync(NodeAndParam task, CancellationToken token)
    {
        Volatile.Write(ref _activeFormation, task.InitialFormation);
        try
        {
            return await TryRunTasksAsync(MaaTasker, task.Entry, task.Param, token, task.InitialFormation);
        }
        finally
        {
            Volatile.Write(ref _activeFormation, null);
            if (task.InitialFormation != null || task.Entry == "FormationConfig")
                Formation.Reset();
        }
    }

    /// <summary>只监听纯识别流程的终点，不从框架回调内调用原生接口。</summary>
    private async Task<string> DetectCurrentActivityAsync(CancellationToken token)
    {
        var tasker = MaaTasker ?? throw new InvalidOperationException("控制器尚未连接。");
        string? detectedEntry = null;
        void OnDetected(object? sender, MaaCallbackEventArgs args)
        {
            if (args.Message != "Node.PipelineNode.Succeeded") return;
            try
            {
                var entry = ActivityTaskResolver.GetDetectedEntryFromCallback(args.Details);
                if (entry != null) Interlocked.CompareExchange(ref detectedEntry, entry, null);
            }
            catch (JsonException)
            {
                // 其它回调格式不参与活动识别。
            }
        }

        tasker.Callback += OnDetected;
        try
        {
            AddLog("正在识别当前活动……");
            var status = await TryRunTasksAsync(tasker, "ActivityDetect", BuildGoHomeParam(), token);
            token.ThrowIfCancellationRequested();
            if (status != MaaJobStatus.Succeeded || detectedEntry == null)
                throw new InvalidOperationException("未识别到支持的活动，请关闭「自动选择活动」后手动选择。");
            return detectedEntry;
        }
        finally
        {
            tasker.Callback -= OnDetected;
        }
    }

    /// <summary>
    /// 生成回本丸任务参数：合并全局选项 override（含卡死重启等），
    /// 使任务队列插入的回本丸与正常任务应用一致的兜底禁用策略
    /// </summary>
    private string BuildGoHomeParam()
    {
        var taskModels = JsonConvert.DeserializeObject<Dictionary<string, JToken>>("{}", new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            NullValueHandling = NullValueHandling.Ignore,
            DefaultValueHandling = DefaultValueHandling.Ignore
        })!.ToMaaToken();

        MergeGlobalOptionParams(ref taskModels);
        return SerializeTaskParams(taskModels);
    }

    async private Task<MaaJobStatus> TryRunTasksAsync(MaaTasker? maa, string? task, string? param, CancellationToken token, InitialFormationRun? formation = null)
    {
        if (maa == null || task == null) return MaaJobStatus.Invalid;

        while (true)
        {
            token.ThrowIfCancellationRequested();
            IDisposable? recoveryLease = null;
            var observedVersion = RecoveryGate.Version;
            _recoveryMonitor.Start(_recoveryClock.Elapsed);
            try
            {
                var submissionParam = formation?.PrepareSubmission(param) ?? param ?? "{}";
                if (Custom.Humanization.IsEnabled)
                {
                    var currentResource = ViewModel?.CurrentResources
                        .FirstOrDefault(c => c.Name == ViewModel?.CurrentResource);
                    var resourcePaths = (currentResource?.ResolvedPath ?? currentResource?.Path ?? [])
                        .Where(path => !string.IsNullOrWhiteSpace(path))
                        .Select(Path.GetFullPath)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                    var humanized = Custom.HumanizationPipeline.ApplyIfEnabled(submissionParam, resourcePaths, enabled: true);
                    submissionParam = humanized.Param;
                    // 拟人化状态必须在界面日志可见：首次提交报转换数，失败每次都报
                    if (humanized.Error != null)
                        AddLog($"[拟人化] {humanized.Error}");
                    else if (!_humanizationLogShown)
                    {
                        _humanizationLogShown = true;
                        AddLog($"[拟人化] 已启用，已转换 {humanized.Converted} 个 Click 节点为拟人化点击");
                    }
                }
                else if (!_humanizationLogShown)
                {
                    _humanizationLogShown = true;
                    AddLog("[拟人化] 开关关闭，使用原生点击");
                }
                var job = maa.AppendTask(task, submissionParam);
                TelemetryService.SetActiveTaskId(InstanceId, job.Id);
                var completion = TaskManager.RunTaskAsync(() => job.Wait(), token, (ex) => throw ex,
                    name: "队列任务", catchException: true, shouldLog: false);
                string? reason = null;
                while (!completion.IsCompleted)
                {
                    await Task.WhenAny(completion, Task.Delay(TimeSpan.FromSeconds(5), token));
                    token.ThrowIfCancellationRequested();
                    if (completion.IsCompleted) break;
                    // 重启期间截图失败是预期行为。恢复结束后丢弃旧计数，不影响普通弹窗等待的检测。
                    var version = RecoveryGate.Version;
                    if (IsGameRecoveryRunning) continue;
                    if (version != observedVersion)
                    {
                        _recoveryMonitor.Start(_recoveryClock.Elapsed);
                        observedVersion = version;
                    }
                    ProbeScreenshotHealth();
                    var option = Interface?.GlobalSelectOptions?.FirstOrDefault(o => o.Name == "卡死重启");
                    // 卡死等待时间固定 180 秒，不再提供自定义选项
                    const int stallTimeoutSeconds = 180;
                    reason = _recoveryMonitor.GetReason(_recoveryClock.Elapsed, TimeSpan.FromSeconds(stallTimeoutSeconds),
                        (option?.SelectedCases?.Contains("Yes") == true || option?.Index == 0) && ViewModel?.CurrentController == MaaControllerTypes.Adb
                        && !PlatformControllerFactory.CanInitializeWithoutDevice
                        && !TaskQueueContinuationPolicy.SpecialActionNames.Contains(task),
                        _isWaitingForModal || LogisticsState.Wait.IsInWaitWindow());
                    if (reason == null) continue;
                    recoveryLease = RecoveryGate.TryEnter(version);
                    if (recoveryLease != null) break;
                    reason = null;
                }
                if (reason == null)
                {
                    var completionStatus = await completion;
                    if (completionStatus != MaaJobStatus.Succeeded)
                    {
                        try
                        {
                            if (maa.GetTaskDetail(job.Id, out _, out _, out var nativeStatus)
                                && nativeStatus == MaaJobStatus.Succeeded)
                            {
                                LoggerHelper.Warning(
                                    $"MaaFramework 任务状态不一致：Wait 返回 {completionStatus}，任务详情确认成功，按成功处理。任务={task}，taskId={job.Id}");
                                completionStatus = MaaJobStatus.Succeeded;
                            }
                        }
                        catch (Exception ex)
                        {
                            LoggerHelper.Warning(
                                $"读取 MaaFramework 任务最终状态失败：任务={task}，taskId={job.Id}，原因={ex.Message}");
                        }
                    }

                    // 完成回调和最终状态复核都要读取历史详情，只能在两者结束后清理。
                    if (!token.IsCancellationRequested && ReferenceEquals(maa, MaaTasker))
                        maa.ClearCompletedTaskCache(job);
                    if (completionStatus == MaaJobStatus.Succeeded)
                        _restartRecoveryBudget.Reset();

                    return completionStatus;
                }

                _recoveryMonitor.Stop();
                token.ThrowIfCancellationRequested();
                if (!_restartRecoveryBudget.TryConsume(out var recoveryAttempt))
                {
                    LogRestartRecoveryLimitReached();
                    var limitStopping = Task.Run(() => maa.Stop().Wait());
                    try
                    {
                        if (await limitStopping.WaitAsync(TimeSpan.FromSeconds(30), token) != MaaJobStatus.Succeeded)
                            throw new InvalidOperationException("自动恢复达到上限时底层执行器未能停止。");
                        await completion.WaitAsync(TimeSpan.FromSeconds(30), token);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        LogRestartEvent("自动恢复", $"停止任务失败：{ex.Message}", true);
                    }

                    Stop(MFATask.MFATaskStatus.FAILED);
                    throw new InvalidOperationException(
                        $"连续自动恢复已达上限 {_restartRecoveryBudget.Limit}，停止任务队列");
                }

                LogAutoRecovery(reason);
                LogRestartEvent("自动恢复",
                    $"第 {recoveryAttempt}/{_restartRecoveryBudget.Limit} 次连续自动恢复", false);
                // 停止请求与外部恢复并行：模拟器挂起时不能先等待底层停止完成。
                var stopping = Task.Run(() => maa.Stop().Wait());
                try
                {
                    // 只有「连续无回调」形态才是模拟器整机无响应，需要强制重启；
                    // 画面冻结（动作循环）时模拟器仍在响应，先只重启游戏，失败再升级为重启模拟器
                    var emulatorUnresponsive = TaskRecoveryMonitor.IsEmulatorUnresponsiveReason(reason);
                    await Task.Run(() => Custom.RestartGameAction.RestartAndReloadGame(
                        logAutoRecovery: false, processor: this, token: token,
                        emulatorUnresponsive: emulatorUnresponsive), token);
                    MaaJobStatus? stopStatus = null;
                    try
                    {
                        stopStatus = await stopping.WaitAsync(TimeSpan.FromSeconds(30), token);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        LogRestartEvent("重启游戏", $"旧任务执行器停止异常，继续重建连接：{ex.Message}", true);
                    }

                    if (stopStatus == MaaJobStatus.Succeeded)
                    {
                        try
                        {
                            await completion.WaitAsync(TimeSpan.FromSeconds(30), token);
                        }
                        catch (OperationCanceledException) when (token.IsCancellationRequested)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            LogRestartEvent("重启游戏", $"旧任务完成等待异常，继续重建连接：{ex.Message}", true);
                        }
                    }
                    else
                    {
                        LogRestartEvent("重启游戏",
                            $"旧任务执行器停止返回 {stopStatus?.ToString() ?? "异常"}，跳过旧任务等待并重建连接", true);
                    }

                    token.ThrowIfCancellationRequested();
                    // 模拟器重启后不能复用仍报告已连接的旧控制器。
                    SetTasker();
                    await ReconnectAsync(token);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    LogRestartEvent("重启游戏", $"恢复失败，停止任务：{ex.Message}", true);
                    // 旧执行器未安全退出时，不允许继续向它追加后续任务。
                    CancelOperations();
                    Stop(MFATask.MFATaskStatus.FAILED);
                    throw;
                }
                maa = MaaTasker ?? throw new InvalidOperationException("卡死恢复后未能重建任务执行器。");
                LogRestartEvent("重启游戏", $"重连完成，继续中断任务 {task}", false);
                // 仅重建当前任务，外层队列和已完成轮次保持原位。
            }
            finally
            {
                _recoveryMonitor.Stop();
                recoveryLease?.Dispose();
            }
        }
    }

    async private Task RunScript(string str = "Prescript")
    {
        await ScriptRunner.RunScriptAsync(str, InstanceConfiguration);
    }

    private void AddPostTasksAsync(bool onlyStart, bool checkUpdate, CancellationToken token)
    {
        if (!onlyStart)
        {
            TaskQueue.Enqueue(CreateMFATask(LangKeys.Postscript.ToLocalization(), async () =>
            {
                await TaskManager.RunTaskAsync(async () => await RunScript("Post-script"), token: token, name: "启动附加结束脚本");
            }));
        }
        if (checkUpdate)
        {
            TaskQueue.Enqueue(CreateMFATask(LangKeys.CheckUpdate.ToLocalization(), async () =>
            {
                await VersionChecker.CheckAsync();
            }, isUpdateRelated: true));
        }
    }

    private MFATask CreateMaaFWTask(string? name, Func<Task<MaaJobStatus>> action, int count = 1,
        DragItemViewModel? sourceItem = null, long runId = 0, bool isOrdinaryTask = false)
    {
        return new MFATask
        {
            Name = name,
            Count = count,
            Type = MFATask.MFATaskType.MAAFW,
            IsOrdinaryTask = isOrdinaryTask,
            MaaAction = action,
            OwnerViewModel = ViewModel,
            SourceItem = sourceItem,
            RunId = runId,
            ContinueOnError = InstanceConfiguration.GetValue(ConfigurationKeys.ContinueRunningWhenError, true)
        };
    }

    private MFATask CreateMFATask(string? name, Func<Task> action, bool isUpdateRelated = false)
    {
        return new MFATask
        {
            IsUpdateRelated = isUpdateRelated,
            Name = name,
            Type = MFATask.MFATaskType.MFA,
            Action = action,
            OwnerViewModel = ViewModel
        };
    }

    private static void SetTaskbarProgress(int completed, int total)
    {
        if (!OperatingSystem.IsWindows())
            return;
        try
        {
            TaskbarManager.Instance.SetProgressState(TaskbarProgressBarState.Normal);
            TaskbarManager.Instance.SetProgressValue(completed, total);
        }
        catch
        {
        }
    }

    private static void ClearTaskbarProgress()
    {
        if (!OperatingSystem.IsWindows())
            return;
        try
        {
            TaskbarManager.Instance.SetProgressState(TaskbarProgressBarState.NoProgress);
        }
        catch
        {
        }
    }

    #endregion

    #region 停止任务

    private readonly Lock _stopLock = new();

    public void Stop(MFATask.MFATaskStatus status, bool finished = false, bool onlyStart = false,
        Action? action = null, bool queueCompleted = false)
    {
        if (Interlocked.CompareExchange(ref _isStopInProgress, 1, 0) != 0)
            return;

        if (!EnqueueCommand(() => StopInternal(status, finished, onlyStart, queueCompleted, action)))
            CompleteStopOperation();
    }

    private Task StopInternal(MFATask.MFATaskStatus status, bool finished, bool onlyStart,
        bool queueCompleted, Action? action)
    {
        using var logScope = BeginInstanceLogScope("StopTask", "Worker");
        ResetActionFailedCount();
        ClearTaskbarProgress();
        _taskQueueTotal = 0;

        lock (_stopLock)
        {
            LoggerHelper.Info("停止前状态：" + Status);
            if (Status == MFATask.MFATaskStatus.STOPPING)
            {
                CompleteStopOperation();
                return Task.CompletedTask;
            }
            Status = MFATask.MFATaskStatus.STOPPING;
            ViewModel?.SetAdbRecoverySelectionLock(false);
            DispatcherHelper.PostOnMainThread(() =>
            {
                if (ViewModel != null) ViewModel.ToggleEnable = false;
            });
            try
            {
                var isUpdateRelated = TaskQueue.Any(task => task.IsUpdateRelated);
                ViewModel?.SetCurrentTaskName(string.Empty);
                if (!ShouldProcessStop(finished))
                {
                    ToastHelper.Warn(LangKeys.NoTaskToStop.ToLocalization());

                    TaskQueue.Clear();
                    DispatcherHelper.PostOnMainThread(() =>
                    {
                        if (ViewModel != null) ViewModel.ToggleEnable = true;
                    });
                    CompleteStopOperation();
                    return Task.CompletedTask;
                }

                CancelOperations();

                TaskQueue.Clear();

                return ExecuteStopCore(finished, async () =>
                {
                    var stopResult = MaaJobStatus.Succeeded;

                    if (MaaTasker is { IsRunning: true, IsStopping: false } && status != MFATask.MFATaskStatus.FAILED && status != MFATask.MFATaskStatus.SUCCEEDED)
                    {

                        // 持续尝试停止直到返回 Succeeded
                        const int maxRetries = 10;
                        const int retryDelayMs = 500;

                        for (int i = 0; i < maxRetries; i++)
                        {
                            LoggerHelper.Info($"正在尝试停止任务执行器，第 {i + 1} 次。");
                            stopResult = AbortCurrentTasker();
                            LoggerHelper.Info($"第 {i + 1} 次停止任务执行器返回：{stopResult}，准备重试。");

                            if (stopResult == MaaJobStatus.Succeeded)
                                break;

                            await Task.Delay(retryDelayMs);
                        }

                    }
                    HandleStopResult(status, stopResult, onlyStart, queueCompleted, action, isUpdateRelated);
                    DispatcherHelper.PostOnMainThread(() =>
                    {
                        if (ViewModel != null) ViewModel.ToggleEnable = true;
                    });
                });
            }
            catch (Exception ex)
            {
                DispatcherHelper.PostOnMainThread(() =>
                {
                    if (ViewModel != null) ViewModel.ToggleEnable = true;
                });
                HandleStopException(ex);
                CompleteStopOperation();
            }
        }

        return Task.CompletedTask;
    }


    private void CancelOperations(bool killAgent = false)
    {
        ResetLogisticsState();
        SetWaitingForModal(false);
        _emulatorCancellationTokenSource?.SafeCancel();
        CancellationTokenSource.SafeCancel();
    }

    private bool ShouldProcessStop(bool finished)
    {
        return CancellationTokenSource?.IsCancellationRequested == false
            || finished;
    }

    private Task ExecuteStopCore(bool finished, Func<Task> stopAction)
    {
        return TaskManager.RunTaskAsync(async () =>
        {
            try
            {
                if (!finished) DispatcherHelper.PostOnMainThread(() => AddLogByKey(LangKeys.Stopping, (IBrush?)null));

                await stopAction();

                DispatcherHelper.PostOnMainThread(() => Instances.RootViewModel.IsRunning = Processors.Any(processor =>
                    processor.TaskQueue.Count > 0 || processor.IsTaskRunActive));
            }
            finally
            {
                CompleteStopOperation();
            }
        }, null, "停止maafw任务");
    }

    private void CompleteStopOperation()
    {
        Interlocked.Exchange(ref _isStopInProgress, 0);
        DispatcherHelper.PostOnMainThread(() =>
        {
            if (ViewModel != null)
                ViewModel.IsRunning = TaskQueue.Count > 0 || IsTaskRunActive;

            Instances.RootViewModel.IsRunning = Processors.Any(processor =>
                processor.TaskQueue.Count > 0 || processor.IsTaskRunActive);
        });
    }

    private MaaJobStatus AbortCurrentTasker()
    {
        if (MaaTasker == null)
            return MaaJobStatus.Succeeded;
        var status = MaaTasker.Stop().Wait();

        return status;
    }

    private void HandleStopResult(MFATask.MFATaskStatus status, MaaJobStatus success, bool onlyStart,
        bool queueCompleted = false, Action? action = null, bool isUpdateRelated = false)
    {
        if (success == MaaJobStatus.Succeeded)
        {
            DisplayTaskCompletionMessage(status, onlyStart, queueCompleted, action);
        }
        else if (success == MaaJobStatus.Invalid)
        {
            AddLog(LangKeys.StoppingInternalTask.ToLocalization(), (IBrush?)null);
        }
        else
        {
            ToastHelper.Error(LangKeys.StoppingFailed.ToLocalization());
        }
        if (isUpdateRelated)
        {
            VersionChecker.Check();
        }
        _tempTasks = [];
    }

    private void DisplayTaskCompletionMessage(MFATask.MFATaskStatus status, bool onlyStart = false,
        bool queueCompleted = false, Action? action = null)
    {
        if (Interlocked.Exchange(ref _stopCompletionMessageHandled, 1) == 1)
        {
            action?.Invoke();
            _startTime = null;
            return;
        }

        if (status == MFATask.MFATaskStatus.FAILED)
        {
            ToastNotification.Show(LangKeys.TaskFailed.ToLocalization());
            ToastHelper.Info(LangKeys.TaskFailed.ToLocalization());
            AddLogByKey(LangKeys.TaskFailed, (IBrush?)null);
            var failureMessage = LangKeys.TaskFailed.ToLocalization();
            if (!onlyStart && _externalNotificationRunSummary is { FailedTasks.Count: > 0 } summary)
            {
                var session = _externalNotificationRunSession ?? new ExternalNotificationRunSession(summary.StartedAt);
                session.AddCompletedSegment(summary, DateTime.Now);
                var settings = Instances.ExternalNotificationSettingsUserControlModel;
                failureMessage = ExternalNotificationReportFormatter.Format(session, new ExternalNotificationReportOptions
                {
                    IncludeTaskHarvest = settings.IncludeTaskHarvest,
                    IncludeLogistics = settings.IncludeLogistics,
                    IncludeSpecialCases = settings.IncludeSpecialCases,
                });
            }
            ExternalNotificationHelper.ExternalNotificationAsync(failureMessage);

            if (!onlyStart)
                HandleAfterTaskOperation();
        }
        else if (status == MFATask.MFATaskStatus.STOPPED)
        {
            TaskManager.RunTask(() =>
            {
                Task.Delay(400).ContinueWith(_ =>
                {

                    ToastHelper.Info(LangKeys.TaskStopped.ToLocalization());
                    AddLogByKey(LangKeys.TaskAbandoned, (IBrush?)null);
                });
            });
        }
        else
        {
            if (!onlyStart)
            {
                var list = _tempTasks.Count > 0 ? _tempTasks : ViewModel?.TaskItemViewModels.ToList() ?? new List<DragItemViewModel>();
                list.Where(t => t.IsCheckedWithNull == null && !t.IsTaskSupported).ToList().ForEach(d => d.IsCheckedWithNull = false);

                if (_startTime != null)
                {
                    var elapsedTime = DateTime.Now - (DateTime)_startTime;
                    ToastNotification.Show(LangKeys.TaskCompleted.ToLocalization(), LangKeys.TaskAllCompletedWithTime.ToLocalizationFormatted(false, ((int)elapsedTime.TotalHours).ToString(),
                        ((int)elapsedTime.TotalMinutes % 60).ToString(), ((int)elapsedTime.TotalSeconds % 60).ToString()));
                }
                else
                {
                    ToastNotification.Show(LangKeys.TaskCompleted.ToLocalization());
                }
            }

            if (_startTime != null)
            {
                var elapsedTime = DateTime.Now - (DateTime)_startTime;
                AddLogByKey(LangKeys.TaskAllCompletedWithTime, (IBrush?)null, true, true, ((int)elapsedTime.TotalHours).ToString(),
                    ((int)elapsedTime.TotalMinutes % 60).ToString(), ((int)elapsedTime.TotalSeconds % 60).ToString());
            }
            else
            {
                AddLogByKey(LangKeys.TaskAllCompleted, (IBrush?)null);
            }
            if (!onlyStart)
            {
                var settings = Instances.ExternalNotificationSettingsUserControlModel;
                var session = _externalNotificationRunSession;
                if (_externalNotificationRunSummary != null)
                {
                    var completedAt = DateTime.Now;
                    if (session == null)
                    {
                        session = ExternalNotificationRunSession.FromCompleted(_externalNotificationRunSummary, completedAt);
                    }
                    else
                    {
                        session.AddCompletedSegment(_externalNotificationRunSummary, completedAt);
                    }
                }
                var message = session == null
                    ? LangKeys.TaskAllCompleted.ToLocalization()
                    : ExternalNotificationReportFormatter.Format(session, new ExternalNotificationReportOptions
                    {
                        IncludeTaskHarvest = settings.IncludeTaskHarvest,
                        IncludeLogistics = settings.IncludeLogistics,
                        IncludeSpecialCases = settings.IncludeSpecialCases,
                    });
                ExternalNotificationHelper.ExternalNotificationAsync(message);
                HandleAfterTaskOperation();
            }
        }
        action?.Invoke();
        _startTime = null;
        _externalNotificationRunSummary = null;
        _externalNotificationRunSession = null;
    }

    public void HandleAfterTaskOperation()
    {
        var afterTask = InstanceConfiguration.GetValue(ConfigurationKeys.AfterTask, "None");
        switch (afterTask)
        {
            case "CloseMFA":
                Instances.ShutdownApplication();
                break;
            case "CloseEmulator":
                CloseSoftware(this);
                break;
            case "CloseEmulatorAndMFA":
                CloseSoftwareAndMFA(this);
                break;
            case "ShutDown":
                Instances.ShutdownSystem();
                break;
            case "ShutDownOnce":
                InstanceConfiguration.SetValue(ConfigurationKeys.AfterTask, "None");
                Instances.ShutdownSystem();
                break;
            case "CloseEmulatorAndRestartMFA":
                CloseSoftwareAndRestartMFA(this);
                break;
            case "RestartPC":
                Instances.RestartSystem();
                break;
        }
    }

    public static void CloseSoftwareAndRestartMFA(MaaProcessor? processor = null)
    {
        CloseSoftware(processor);
        Instances.RestartApplication();
    }

    public static void CloseSoftware(MaaProcessor? processor)
    {
        CloseSoftwareInternal(processor, null);
    }

    public static void CloseSoftware(Action? action = null)
    {
        CloseSoftwareInternal(null, action);
    }

    public static void CloseSoftware(MaaProcessor? processor, Action? action)
    {
        CloseSoftwareInternal(processor, action);
    }

    private static void CloseSoftwareInternal(MaaProcessor? processor, Action? action)
    {
        processor ??= MaaProcessorManager.Instance.Current;
        if (processor.ViewModel?.CurrentController == MaaControllerTypes.Adb)
        {
            EmulatorHelper.KillEmulatorModeSwitcher(processor);
        }
        else if (processor.ViewModel?.CurrentController == MaaControllerTypes.Win32)
        {
            if (OperatingSystem.IsWindows())
            {
                var hwnd = processor.Config.DesktopWindow.HWnd;
                var closedByHwnd = ProcessHelper.CloseProcessesByHWnd(hwnd);

                if (!closedByHwnd)
                {
                    if (_softwareProcess != null && !_softwareProcess.HasExited)
                    {
                        _softwareProcess.Kill();
                    }
                    else
                    {
                        ProcessHelper.CloseProcessesByName(processor.Config.DesktopWindow.Name, processor.InstanceConfiguration.GetValue(ConfigurationKeys.EmulatorConfig, string.Empty));
                        _softwareProcess = null;
                    }
                }
            }
        }
        processor.Stop(MFATask.MFATaskStatus.STOPPED);
        action?.Invoke();
    }

    public static void CloseSoftwareAndMFA(MaaProcessor? processor = null)
    {
        CloseSoftware(processor, Instances.ShutdownApplication);
    }

    private void HandleStopException(Exception ex)
    {
        LoggerHelper.Error($"停止操作失败：{ex.Message}");
        ToastHelper.Error(LangKeys.StoppingFailed.ToLocalization());
    }

    #endregion

    #region 启动软件

    public async Task WaitSoftware()
    {
        var beforeTask = InstanceConfiguration.GetValue(ConfigurationKeys.BeforeTask, "None");
        var isStartupMode = beforeTask.Contains("Startup", StringComparison.OrdinalIgnoreCase);

        if (isStartupMode)
        {
            await StartSoftware();
        }

        if (ViewModel?.IsConnected != true)
        {
            var allowAutoDetect = InstanceConfiguration.GetValue(ConfigurationKeys.AutoDetectOnConnectionFailed, true);
            ViewModel?.TryReadAdbDeviceFromConfig(false, false, allowAutoDetect, false, isStartupMode);
        }
    }
    private CancellationTokenSource? _emulatorCancellationTokenSource;
    private static Process? _softwareProcess;

    public async Task StartSoftware()
    {
        _emulatorCancellationTokenSource = new CancellationTokenSource();
        await StartRunnableFile(InstanceConfiguration.GetValue(ConfigurationKeys.SoftwarePath, string.Empty),
            InstanceConfiguration.GetValue(ConfigurationKeys.WaitSoftwareTime, 60.0), _emulatorCancellationTokenSource.Token);
    }

    private bool CanStartSoftware(out string reason)
    {
        var exePath = InstanceConfiguration.GetValue(ConfigurationKeys.SoftwarePath, string.Empty);
        if (string.IsNullOrWhiteSpace(exePath))
        {
            reason = "SoftwarePath is empty";
            return false;
        }

        if (!File.Exists(exePath))
        {
            reason = $"SoftwarePath does not exist: {exePath}";
            return false;
        }

        reason = string.Empty;
        return true;
    }

    async private Task StartRunnableFile(string exePath, double waitTimeInSeconds, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(exePath))
        {
            LoggerHelper.Warning("已跳过启动程序，因为 SoftwarePath 为空。");
            return;
        }

        if (!File.Exists(exePath))
        {
            LoggerHelper.Warning($"已跳过启动程序，因为文件不存在：{exePath}");
            return;
        }

        if (OperatingSystem.IsWindows() && exePath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            var resolved = ResolveShortcut(exePath);
            if (!string.IsNullOrEmpty(resolved) && File.Exists(resolved))
            {
                LoggerHelper.Info($"快捷方式解析结果：{exePath} -> {resolved}");
                exePath = resolved;
            }
        }

        var processName = Path.GetFileNameWithoutExtension(exePath);

        // 检查当前控制器是否需要管理员权限
        var requiresAdmin = ShouldStartWithAdminPrivileges();

        var startInfo = new ProcessStartInfo
        {
            FileName = exePath,
            UseShellExecute = true,
            CreateNoWindow = false
        };

        // 如果需要管理员权限且当前不是管理员，使用 runas 启动
        if (requiresAdmin && OperatingSystem.IsWindows() && !AdminHelper.IsRunningAsAdministrator())
        {
            startInfo.Verb = "runas";
            LoggerHelper.Info("以管理员权限启动软件");
        }

        if (Process.GetProcessesByName(processName).Length == 0)
        {
            if (!string.IsNullOrWhiteSpace(InstanceConfiguration.GetValue(ConfigurationKeys.EmulatorConfig, string.Empty)))
            {
                startInfo.Arguments = InstanceConfiguration.GetValue(ConfigurationKeys.EmulatorConfig, string.Empty);
                _softwareProcess =
                    Process.Start(startInfo);
            }
            else
                _softwareProcess = Process.Start(startInfo);
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(InstanceConfiguration.GetValue(ConfigurationKeys.EmulatorConfig, string.Empty)))
            {
                startInfo.Arguments = InstanceConfiguration.GetValue(ConfigurationKeys.EmulatorConfig, string.Empty);
                _softwareProcess = Process.Start(startInfo);
            }
            else
                _softwareProcess = Process.Start(startInfo);
        }

        await WaitForStartupConnectionWindowAsync(waitTimeInSeconds, token);
    }

    private async Task WaitForStartupConnectionWindowAsync(double waitTimeInSeconds, CancellationToken token)
    {
        var connectionWindow = TimeSpan.FromSeconds(Math.Max(0, waitTimeInSeconds));
        if (connectionWindow <= TimeSpan.Zero)
            return;

        var targetKey = (ViewModel?.CurrentController ?? MaaControllerTypes.Adb) switch
        {
            MaaControllerTypes.Adb => LangKeys.Emulator,
            MaaControllerTypes.Win32 => LangKeys.Window,
            MaaControllerTypes.PlayCover => LangKeys.TabPlayCover,
            _ => LangKeys.Window
        };
        var deadline = DateTime.UtcNow + connectionWindow;
        var attempt = 0;
        var previousSuppressConnectionAttemptErrorToast = _suppressConnectionAttemptErrorToast;

        AddLogByKey(LangKeys.WaitSoftwareTime, (IBrush?)null, true, true, targetKey, Math.Ceiling(connectionWindow.TotalSeconds).ToString("0"));

        _suppressConnectionAttemptErrorToast = true;
        using var countdownCts = CancellationTokenSource.CreateLinkedTokenSource(token);
        var countdownTask = ReportStartupConnectionCountdownAsync(deadline, targetKey, countdownCts.Token);

        try
        {
            while (DateTime.UtcNow <= deadline)
            {
                token.ThrowIfCancellationRequested();
                attempt++;

                if (ViewModel?.CurrentController != MaaControllerTypes.PlayCover)
                {
                    ViewModel?.TryReadAdbDeviceFromConfig(false, true,
                        InstanceConfiguration.GetValue(ConfigurationKeys.AutoDetectOnConnectionFailed, true), false, true);
                }

                var tuple = await TryConnectAsync(token);
                if (tuple.Item1)
                {
                    countdownCts.Cancel();
                    ViewModel?.SetConnected(true);
                    AddLogByKey(LangKeys.StartupConnectSucceededDelay, (IBrush?)null, true, true, targetKey);
                    LoggerHelper.Info($"启动后连接在第 {attempt} 次尝试时成功，继续执行前等待 5 秒。");
                    await Task.Delay(TimeSpan.FromSeconds(5), token);
                    return;
                }

                if (!tuple.Item3)
                {
                    countdownCts.Cancel();
                    LoggerHelper.Warning($"启动后连接在第 {attempt} 次尝试后停止重试，因为当前错误不可重试。");
                    return;
                }

                var remainingSeconds = Math.Max(0, (int)Math.Ceiling((deadline - DateTime.UtcNow).TotalSeconds));
                LoggerHelper.Info($"启动后连接第 {attempt} 次尝试失败，剩余重试窗口：{remainingSeconds} 秒。");

                if (DateTime.UtcNow >= deadline)
                    break;

                await Task.Delay(1000, token);
            }
        }
        finally
        {
            countdownCts.Cancel();
            try
            {
                await countdownTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }

            _suppressConnectionAttemptErrorToast = previousSuppressConnectionAttemptErrorToast;
        }

        LoggerHelper.Warning($"启动后连接等待窗口已超时：{Math.Max(0, waitTimeInSeconds):0.#} 秒。");
    }

    private Task ReportStartupConnectionCountdownAsync(
        DateTime deadline,
        string targetKey,
        CancellationToken token)
    {
        return Task.Run(async () =>
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (ViewModel?.IsConnected == true)
                {
                    return;
                }

                var remainingSeconds = Math.Max(0, (int)Math.Ceiling((deadline - DateTime.UtcNow).TotalSeconds));
                if (remainingSeconds <= 0)
                {
                    return;
                }

                if (remainingSeconds % 5 == 0)
                {
                    AddLogByKey(
                        LangKeys.StartupConnectRetrying,
                        (IBrush?)null,
                        true,
                        true,
                        targetKey,
                        remainingSeconds.ToString());
                }
            }
        }, token);
    }

    [SupportedOSPlatform("windows")]
    private static string? ResolveShortcut(string path)
    {
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type != null)
            {
                dynamic shell = Activator.CreateInstance(type);
                dynamic shortcut = shell.CreateShortcut(path);
                return shortcut.TargetPath;
            }
        }
        catch (Exception ex)
        {
            LoggerHelper.Warning($"解析快捷方式失败：{ex.Message}");
        }
        return null;
    }

    /// <summary>
    /// 检查当前控制器是否需要以管理员权限启动软件
    /// </summary>
    private bool ShouldStartWithAdminPrivileges()
    {
        var controllerType = ViewModel?.CurrentController ?? MaaControllerTypes.Adb;
        if (controllerType != MaaControllerTypes.Win32 && controllerType != MaaControllerTypes.Gamepad)
            return false;

        var controllerConfig = Interface?.Controller?.FirstOrDefault(c =>
            c.Type != null && c.Type.Equals(controllerType.ToJsonKey(), StringComparison.OrdinalIgnoreCase));

        return controllerConfig?.PermissionRequired == true;
    }

    /// <summary>
    /// 检查当前进程是否满足控制器的管理员权限要求
    /// 如果配置了 permission_required，MaaFW 需要以管理员权限运行，
    /// 由于 UI 和 FW 在同一进程，即当前进程必须以管理员身份运行
    /// </summary>
    private bool CheckTargetProcessAdminPermission()
    {
        if (!OperatingSystem.IsWindows())
            return true;

        var controllerType = ViewModel?.CurrentController ?? MaaControllerTypes.Adb;
        if (controllerType != MaaControllerTypes.Win32 && controllerType != MaaControllerTypes.Gamepad)
            return true;

        var controllerConfig = Interface?.Controller?.FirstOrDefault(c =>
            c.Type != null && c.Type.Equals(controllerType.ToJsonKey(), StringComparison.OrdinalIgnoreCase));

        // 如果配置了 permission_required，当前进程（承载 MaaFW）必须以管理员身份运行
        if (controllerConfig?.PermissionRequired == true)
        {
            if (!AdminHelper.IsRunningAsAdministrator())
            {
                LoggerHelper.Warning($"控制器需要管理员权限，但当前进程未提权：controller={controllerType}, permissionRequired=true");
                DispatcherHelper.RunOnMainThread(() =>
                {
                    Instances.DialogManager.CreateDialog()
                        .OfType(NotificationType.Error)
                        .WithContent(LangKeys.AdminPermissionRequiredDetail.ToLocalization())
                        .WithActionButton(LangKeys.Restart.ToLocalization(), _ =>
                        {
                            if (AdminHelper.RestartAsAdministrator())
                                Instances.ShutdownApplication();
                        }, true)
                        .WithActionButton(LangKeys.ButtonCancel.ToLocalization(), _ => { }, true, "Outline")
                        .TryShow();
                });
                return false;
            }
        }

        return true;
    }

    #endregion

    #region 自定义识别和动作注册

    /// <summary>
    /// 注册自定义识别器和动作
    /// </summary>
    /// <param name="tasker">MaaTasker 实例</param>
    private void RegisterCustomRecognitionsAndActions(MaaTasker tasker)
    {
        if (Interface == null) return;

        void RegisterAction(IMaaCustomAction action) => tasker.Resource.Register(
            new InstanceScopedCustomAction(action,
                () => BeginInstanceLogScope(action.Name, "CustomAction"), createInstance: false));
        void RegisterRecognition(IMaaCustomRecognition recognition) => tasker.Resource.Register(
            new InstanceScopedCustomRecognition(recognition,
                () => BeginInstanceLogScope(recognition.Name, "CustomRecognition"), createInstance: false));

        try
        {
            // 注册内置特殊任务 Action
            RegisterAction(new Custom.CountdownAction());
            RegisterAction(new Custom.HumanClickAction());
            RegisterAction(new Custom.TimedWaitAction());
            RegisterAction(new Custom.SystemNotificationAction());
            RegisterAction(new Custom.CustomProgramAction());
            RegisterAction(new Custom.KillProcessAction());
            RegisterAction(new Custom.RestartGameAction(this));
            RegisterAction(new Custom.DragCaptainAction());
            RegisterAction(new Custom.ExpeditionTimerAction());
            RegisterRecognition(new Custom.GoalPtCheckRecognition());
            RegisterRecognition(new Custom.TacticalTargetSwordRecognition());
            RegisterRecognition(new Custom.ExpeditionTimerRecognition());
            RegisterAction(new Custom.ExpeditionTimeTracker());
            RegisterAction(new Custom.SmartWaitAction());
            RegisterAction(new Custom.ComputerOperationAction());
            RegisterAction(new Custom.WebhookAction());
            RegisterRecognition(new Custom.DragCaptainRecognition());
            RegisterRecognition(new Custom.FatigueCheckRecognition());
            RegisterAction(new Custom.PageScrollAndHoldAction());
            RegisterAction(new Custom.SelectFlowerTeamAction());
            RegisterAction(new Custom.ClickTopRepairableSwordAction());
            RegisterAction(new Custom.RepairCooldownCheckAction());
            RegisterAction(new Custom.DailyTaskCompletionCheckAction());
            RegisterRecognition(new Custom.DailyTaskStepRecognition());
            RegisterAction(new Custom.DailyTaskCompletionMarkAction());
            RegisterAction(new Custom.ForgeCapacityCheckAction());
            RegisterAction(new Custom.ForgeDisassembleSelectAction());
            RegisterAction(new Custom.DrillDangerCheckAction());
            RegisterAction(new Custom.DrillResetVictoryAction());
            RegisterAction(new Custom.DrillVictoryAction());
            RegisterRecognition(new Custom.DrillVictoryLimitRecognition());
            RegisterAction(new Custom.MixFindAllowedMaterialAction());
            RegisterAction(new Custom.EdoActionSelectAction());
            RegisterRecognition(new Custom.EdoLastActionRetreatRecognition());
            RegisterAction(new Custom.FormationConfigAction());
            RegisterAction(new Custom.FormationFindSwordAction(
                message => AddLog(message, Brushes.Orange, changeColor: false, recordAsWarning: true)));
            RegisterAction(new Custom.FormationFilterClickAction());
            RegisterAction(new Custom.FormationEquipSelectAction());
            RegisterAction(new Custom.FormationHorseSelectAction());
            RegisterAction(new Custom.FormationEquipStateMachine());
            RegisterAction(new Custom.HeiLiuAction((content, color) => AddLog(content, color)));
            RegisterAction(new Custom.SwitchInstanceAction(this));
            RegisterAction(new Custom.EquipmentFallbackAction());
            LoggerHelper.Info("已注册内置特殊任务动作。");

            // 获取当前资源的自定义目录
            var currentResource = ViewModel?.CurrentResources
                .FirstOrDefault(c => c.Name == ViewModel?.CurrentResource);
            var originalPaths = currentResource?.ResolvedPath ?? currentResource?.Path;

            if (originalPaths == null || originalPaths.Count == 0)
            {
                LoggerHelper.Info("未找到资源路径，跳过自定义类加载。");
                return;
            }

            // 只使用当前资源声明的路径，并按绝对路径去重，避免混入安装目录中的旧资源。
            var resourcePaths = originalPaths
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Select(Path.GetFullPath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            // 遍历当前资源路径，查找 custom 目录
            foreach (var resourcePath in resourcePaths)
            {
                var customDir = Path.Combine(resourcePath, "custom");
                if (!Directory.Exists(customDir))
                {
                    LoggerHelper.Info($"未找到自定义目录：{customDir}");
                    continue;
                }

                var customClasses = CustomClassLoader.GetCustomClasses(customDir, new[]
                {
                    nameof(IMaaCustomRecognition),
                    nameof(IMaaCustomAction)
                });

                foreach (var customClass in customClasses)
                {
                    try
                    {
                        if (customClass.Value is IMaaCustomRecognition recognition)
                        {
                            tasker.Resource.Register(new InstanceScopedCustomRecognition(recognition,
                                () => BeginInstanceLogScope(recognition.Name, "CustomRecognition")));
                            LoggerHelper.Info($"已注册自定义识别器：{customClass.Name}");
                        }
                        else if (customClass.Value is IMaaCustomAction action)
                        {
                            tasker.Resource.Register(new InstanceScopedCustomAction(action,
                                () => BeginInstanceLogScope(action.Name, "CustomAction")));
                            LoggerHelper.Info($"已注册自定义动作：{customClass.Name}");
                        }
                    }
                    catch (Exception ex)
                    {
                        LoggerHelper.Error($"注册自定义类失败：{customClass.Name}，原因：{ex.Message}");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            LoggerHelper.Error($"注册自定义识别器或动作时发生错误：{ex.Message}");
        }
    }

    #endregion
}
