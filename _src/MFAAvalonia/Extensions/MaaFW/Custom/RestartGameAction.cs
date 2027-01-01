using MaaFramework.Binding;
using MaaFramework.Binding.Custom;
using MFAAvalonia.Configuration;
using MFAAvalonia.Helper;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json;
using System.Threading;

namespace MFAAvalonia.Extensions.MaaFW.Custom;

public class RestartGameAction : IMaaCustomAction
{
    private readonly MaaProcessor? _owner;

    public string Name { get; set; } = nameof(RestartGameAction);

    public RestartGameAction(MaaProcessor? owner = null)
    {
        _owner = owner;
    }

    /// <summary>模拟器无响应或游戏重启期间 ADB 超时时，必须跳过温和重启并强制重启实例。</summary>
    public static bool ShouldForceEmulatorRestart(bool emulatorUnresponsive, bool gameRestartAdbTimedOut)
        => emulatorUnresponsive || gameRestartAdbTimedOut;

    /// <summary>只有观察到旧 ADB 连接断开且随后恢复可用，才能确认模拟器已经重启。</summary>
    public static bool IsEmulatorRestartConfirmed(bool observedOldConnectionUnavailable, bool adbReady)
        => observedOldConnectionUnavailable && adbReady;

    private string? _adbPath;
    private string? _adbSerial;
    private string? _deviceName;
    private EmulatorKind _emulatorKind;
    private string? _emulatorInstallRoot;
    private string? _emulatorConsoleExe;
    private string? _emulatorLaunchExe;
    private string[] _emulatorProcessNames = [];
    private (string Shutdown, string Launch)? _emulatorConsoleCommands;
    private string _configuredLaunchArguments = string.Empty;
    private bool _mumuConsoleUsesVmIndexFlag;
    private int? _instanceIndex;
    private string _emulatorRecoveryFailure = "模拟器恢复未完成，请检查控制台命令和实例状态";

    // 模拟器重启的等待策略：挂死的实例不会响应控制命令，过长的轮询只会拖慢恢复
    private const int AdbReadyAttemptsPerRound = 40;
    private const int AdbReadyAttemptTimeoutMs = 3000;
    private const int AdbReadyIntervalMs = 2000;
    private const int EmulatorStartRounds = 2;
    private const int KillProcessWaitMs = 10000;
    private const int GracefulCloseWaitMs = 8000;
    private const int AdbReadyWindowMs = 90000;
    private const int MuMuCloseWindowMs = 45000;

    private CancellationToken _recoveryToken;

    private string InstanceText => _instanceIndex?.ToString() ?? "默认";

    private void WaitForRecovery(int milliseconds)
    {
        if (_recoveryToken.WaitHandle.WaitOne(milliseconds))
            _recoveryToken.ThrowIfCancellationRequested();
    }

    private void EnsureEmulatorEnvironment(MaaProcessor? owner = null)
    {
        if (_adbPath != null) return;

        var processor = owner ?? MaaProcessorManager.Instance.Current;
        int? configuredIndex = null;
        string? configuredEmulatorPath = null;
        var configuredSoftwarePath = string.Empty;
        if (processor != null)
        {
            _adbPath = processor.Config.AdbDevice.AdbPath;
            _adbSerial = processor.Config.AdbDevice.AdbSerial;
            _deviceName = processor.Config.AdbDevice.Name;

            // 启动设置里的软件路径与启动参数是用户显式配置，优先级高于任何自动探测
            configuredSoftwarePath = processor.InstanceConfiguration.GetValue(ConfigurationKeys.SoftwarePath, string.Empty);
            _configuredLaunchArguments = processor.InstanceConfiguration.GetValue(ConfigurationKeys.EmulatorConfig, string.Empty);

            var configStr = processor.Config.AdbDevice.Config;
            if (!string.IsNullOrWhiteSpace(configStr))
            {
                try
                {
                    using var doc = JsonDocument.Parse(configStr);
                    if (doc.RootElement.TryGetProperty("extras", out var extras) &&
                        extras.TryGetProperty("mumu", out var mumu))
                    {
                        if (mumu.TryGetProperty("path", out var path))
                            configuredEmulatorPath = path.GetString();
                        if (mumu.TryGetProperty("index", out var index) &&
                            index.ValueKind == JsonValueKind.Number &&
                            index.TryGetInt32(out var parsedIndex))
                            configuredIndex = parsedIndex;
                    }
                }
                catch { }
            }
        }
        _adbPath ??= "adb";
        _adbSerial ??= "";

        var softwareExePath = ResolveConfiguredExecutable(configuredSoftwarePath);
        var (runningKind, runningExePath) = EmulatorEnvironmentHelper.DetectRunningEmulator();

        // 类型识别顺序：启动设置的软件路径 → 设备名 → 连接配置里的 MuMu 环境 → 运行中的模拟器进程
        _emulatorKind = EmulatorEnvironmentHelper.DetectKindByExecutablePath(softwareExePath);
        if (_emulatorKind == EmulatorKind.Unknown)
            _emulatorKind = EmulatorEnvironmentHelper.DetectKindByDeviceName(Path.GetFileName(configuredSoftwarePath));
        if (_emulatorKind == EmulatorKind.Unknown)
            _emulatorKind = EmulatorEnvironmentHelper.DetectKindByDeviceName(_deviceName);
        if (_emulatorKind == EmulatorKind.Unknown && !string.IsNullOrWhiteSpace(configuredEmulatorPath))
            _emulatorKind = EmulatorKind.MuMu;
        if (_emulatorKind == EmulatorKind.Unknown)
            _emulatorKind = runningKind;

        _emulatorProcessNames = EmulatorEnvironmentHelper.GetProcessNames(_emulatorKind);
        _emulatorConsoleCommands = EmulatorEnvironmentHelper.GetConsoleCommands(_emulatorKind);

        var probeRoots = BuildProbeRoots(softwareExePath, configuredEmulatorPath, runningExePath);
        foreach (var root in probeRoots)
        {
            _emulatorConsoleExe = EmulatorEnvironmentHelper.FindConsole(_emulatorKind, root, runningExePath);
            if (_emulatorConsoleExe == null) continue;
            _emulatorInstallRoot = root;
            break;
        }

        _emulatorLaunchExe = ResolveLaunchExecutable(softwareExePath, configuredSoftwarePath, probeRoots, runningExePath);
        if (_emulatorInstallRoot == null)
        {
            foreach (var root in probeRoots)
            {
                if (EmulatorEnvironmentHelper.FindLaunchExecutable(_emulatorKind, root, runningExePath) == null) continue;
                _emulatorInstallRoot = root;
                break;
            }
        }
        _emulatorInstallRoot ??= probeRoots.FirstOrDefault();

        // 没有控制入口时只能靠结束主程序进程，MuMu 旧版需要连带结束 MuMuPlayer.exe
        if (_emulatorKind == EmulatorKind.MuMu && _emulatorConsoleExe == null)
            _emulatorProcessNames = [.. _emulatorProcessNames, EmulatorEnvironmentHelper.MuMuLegacyProcessName];

        _mumuConsoleUsesVmIndexFlag = _emulatorConsoleExe != null
                                      && Path.GetFileName(_emulatorConsoleExe)
                                          .Equals("mumu-cli.exe", StringComparison.OrdinalIgnoreCase);

        // 实例序号优先取启动设置的启动参数，其次连接配置，最后按 ADB 端口反推
        _instanceIndex = EmulatorEnvironmentHelper.ResolveInstanceIndexFromArguments(_configuredLaunchArguments)
                         ?? configuredIndex
                         ?? EmulatorEnvironmentHelper.ResolveInstanceIndex(_emulatorKind, _adbSerial);

        LoggerHelper.Info(
            $"[RestartGameAction] 模拟器环境：类型={_emulatorKind}，设备名={_deviceName ?? "未知"}，" +
            $"安装目录={_emulatorInstallRoot ?? "未解析"}，实例={InstanceText}，" +
            $"控制台={_emulatorConsoleExe ?? "无"}，主程序={_emulatorLaunchExe ?? "无"}，" +
            $"启动设置路径={configuredSoftwarePath ?? string.Empty}，启动参数={_configuredLaunchArguments}");
    }

    /// <summary>启动设置的软件路径可能为空或指向快捷方式，这里只接受真实存在的可执行文件。</summary>
    private static string? ResolveConfiguredExecutable(string? configuredSoftwarePath)
        => !string.IsNullOrWhiteSpace(configuredSoftwarePath)
           && File.Exists(configuredSoftwarePath)
           && configuredSoftwarePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? configuredSoftwarePath
            : null;

    /// <summary>收集候选安装目录：启动设置的软件路径 → 连接配置中的模拟器路径 → 运行中进程反推。</summary>
    private List<string> BuildProbeRoots(string? softwareExePath, string? configuredEmulatorPath, string? runningExePath)
    {
        var roots = new List<string>();
        AddProbeRoot(roots, string.IsNullOrWhiteSpace(softwareExePath)
            ? null
            : EmulatorEnvironmentHelper.ResolveInstallRoot(_emulatorKind, softwareExePath));
        AddProbeRoot(roots, string.IsNullOrWhiteSpace(softwareExePath) ? null : Path.GetDirectoryName(softwareExePath));
        AddProbeRoot(roots, configuredEmulatorPath);
        AddProbeRoot(roots, EmulatorEnvironmentHelper.ResolveInstallRoot(_emulatorKind, runningExePath));
        return roots;
    }

    private static void AddProbeRoot(List<string> roots, string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate) || !Directory.Exists(candidate)) return;
        if (!roots.Contains(candidate, StringComparer.OrdinalIgnoreCase)) roots.Add(candidate);
    }

    private string? ResolveLaunchExecutable(string? softwareExePath, string configuredSoftwarePath,
        List<string> probeRoots, string? runningExePath)
    {
        if (!string.IsNullOrWhiteSpace(softwareExePath))
            return softwareExePath;

        foreach (var root in probeRoots)
        {
            var launchExe = EmulatorEnvironmentHelper.FindLaunchExecutable(_emulatorKind, root, runningExePath);
            if (launchExe != null)
                return launchExe;
        }

        // 启动设置允许填快捷方式，直接交给 ShellExecute 启动
        return File.Exists(configuredSoftwarePath)
               && configuredSoftwarePath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
            ? configuredSoftwarePath
            : null;
    }

    private static string GetPackageName()
    {
        var globalOpts = MaaProcessor.Interface?.GlobalSelectOptions;
        var clientTypeOption = globalOpts?.FirstOrDefault(o => o.Name == "客户端类型");
        var customPackageOption = clientTypeOption?.SubOptions?.FirstOrDefault(o => o.Name == "其它客户端包名");
        string? customPackageName = null;
        if (customPackageOption?.Data != null)
            customPackageOption.Data.TryGetValue("package_name", out customPackageName);
        var clientType = clientTypeOption?.Index == 1 ? ClientPackageType.Other : ClientPackageType.Official;
        return ClientPackageSettings.ResolvePackageName(clientType, customPackageName);
    }

    /// <summary>
    /// 重启模拟器。force 为 true 表示模拟器已判定无响应（挂起形态），
    /// 此时不做温和重启：挂起的实例不会响应控制命令，直接强杀进程后重新拉起。
    /// </summary>
    private bool RestartEmulator(bool force)
    {
        _recoveryToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows())
        {
            LoggerHelper.Warning("[RestartGameAction] 当前平台不支持模拟器重启命令");
            return false;
        }

        switch (_emulatorKind)
        {
            case EmulatorKind.MuMu:
                return RestartMuMuEmulator(force);
            case EmulatorKind.LDPlayer:
            case EmulatorKind.Nox:
            case EmulatorKind.MEmu:
                return RestartConsoleEmulator(force);
            case EmulatorKind.BlueStacks:
                return RestartProcessLevelEmulator();
            default:
                LoggerHelper.Error(
                    $"[RestartGameAction] 未识别模拟器类型（设备名={_deviceName ?? "未知"}），无法自动重启模拟器；" +
                    "请手动重启模拟器后继续任务");
                return false;
        }
    }

    /// <summary>MuMu：mumu-cli 走温和重启，MuMuManager 与无响应形态直接强制重启。</summary>
    private bool RestartMuMuEmulator(bool force)
    {
        if (_emulatorConsoleExe == null && _emulatorLaunchExe == null)
        {
            LoggerHelper.Error("[RestartGameAction] 未找到 MuMu 控制入口与主程序，无法重启模拟器");
            return false;
        }

        if (force || !_mumuConsoleUsesVmIndexFlag)
        {
            if (!force)
                LoggerHelper.Info("[RestartGameAction] 控制入口为 MuMuManager，直接走强制重启路径");
            return RestartMuMuForce();
        }

        LoggerHelper.Info($"[RestartGameAction] 通过控制台重启模拟器实例 {InstanceText}...");
        if (RunConsoleCommand(BuildMuMuArguments("restart"), 30000))
        {
            LoggerHelper.Info("[RestartGameAction] 控制命令已提交，等待旧 ADB 连接断开...");
            var oldConnectionUnavailable = WaitForAdbDisconnected(
                12, AdbReadyAttemptTimeoutMs, AdbReadyIntervalMs);
            if (oldConnectionUnavailable)
            {
                LoggerHelper.Info("[RestartGameAction] 已观察到旧 ADB 连接断开，等待模拟器重新就绪...");
                var adbReady = WaitForAdbReady(
                    AdbReadyAttemptsPerRound, AdbReadyAttemptTimeoutMs, AdbReadyIntervalMs);
                if (IsEmulatorRestartConfirmed(oldConnectionUnavailable, adbReady))
                {
                    LoggerHelper.Info("[RestartGameAction] 已确认模拟器重启完成");
                    return true;
                }
            }
            else if (IsAdbReady(AdbReadyAttemptTimeoutMs))
            {
                LoggerHelper.Info("[RestartGameAction] 未捕获重启期间的短暂断连，但目标 ADB 当前可用，继续恢复游戏");
                return true;
            }

            // 已提交重启后，ADB 不可用不能证明模拟器没有启动，禁止再次将其关闭。
            var state = QueryMuMuProcessState();
            _emulatorRecoveryFailure = $"MuMu 重启命令已提交，进程状态={state?.ToString() ?? "未知"}，但 ADB {_adbSerial} 未恢复；保留实例运行状态，停止任务";
            LoggerHelper.Error($"[RestartGameAction] {_emulatorRecoveryFailure}");
            return false;
        }
        else
        {
            LoggerHelper.Warning("[RestartGameAction] 控制命令重启未成功，转为强制重启");
        }

        return RestartMuMuForce();
    }

    /// <summary>
    /// MuMu 实例恢复：按索引关闭，确认目标进程退出后再拉起实例，
    /// 并以 ADB 就绪作为唯一判定标准；一次未就绪会再提交一次启动命令。
    /// </summary>
    private bool RestartMuMuForce()
    {
        // 控制台按实例关闭，禁止按进程名结束所有 MuMu 实例。
        if (_emulatorConsoleExe == null || _instanceIndex == null)
        {
            _emulatorRecoveryFailure = "无法确定 MuMu 控制入口或实例索引，停止恢复以免影响其他实例";
            LoggerHelper.Error($"[RestartGameAction] {_emulatorRecoveryFailure}");
            return false;
        }
        // 关闭前绑定目标进程，超时后不得结束新拉起的实例。
        var beforeShutdown = DateTime.UtcNow;
        QueryMuMuProcessState(out var originalPid);
        RunConsoleCommand(BuildMuMuArguments("shutdown"), 15000);
        var deadline = Environment.TickCount64 + MuMuCloseWindowMs;
        var stopped = false;
        while (Environment.TickCount64 < deadline)
        {
            _recoveryToken.ThrowIfCancellationRequested();
            if (QueryMuMuProcessState() == false)
            {
                stopped = true;
                break;
            }
            WaitForRecovery(500);
        }
        if (!stopped && originalPid.HasValue && OperatingSystem.IsWindows())
            stopped = TryStopMuMuDevice(originalPid.Value, beforeShutdown);
        if (!stopped)
        {
            _emulatorRecoveryFailure = $"未确认 MuMu 实例 {InstanceText} 已退出，停止恢复；不结束其他实例进程";
            LoggerHelper.Error($"[RestartGameAction] {_emulatorRecoveryFailure}");
            return false;
        }
        return LaunchAndWaitReady();
    }

    /// <summary>控制台必须明确报告实例进程已退出，缺失或异常数据不视为关闭成功。</summary>
    public static bool IsMuMuInstanceStopped(string json)
        => ParseMuMuProcessState(json) == false;

    /// <summary>区分运行、退出与未知，避免把查询失败当作进程仍在运行。</summary>
    public static bool? ParseMuMuProcessState(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json.Trim().TrimStart('\uFEFF'));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("error_code", out var error) || !error.TryGetInt32(out var code) || code != 0
                || !root.TryGetProperty("is_process_started", out var started)) return null;
            return started.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null };
        }
        catch (JsonException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    // 只接受控制台明确绑定到本机目标设备的运行中进程。
    internal static int? GetMuMuDevicePid(string json, int index, string? serial)
    {
        if (index < 0 || ParseMuMuProcessState(json) != true) return null;
        using var document = JsonDocument.Parse(json.Trim().TrimStart('\uFEFF'));
        var root = document.RootElement;
        if (!root.TryGetProperty("index", out var id) || id.ToString() != index.ToString(CultureInfo.InvariantCulture)
            || !root.TryGetProperty("adb_host_ip", out var host) || host.ToString() != "127.0.0.1"
            || !root.TryGetProperty("adb_port", out var port) || port.ValueKind != JsonValueKind.Number
            || !port.TryGetInt32(out var number) || number is < 1 or > 65535 || serial != $"127.0.0.1:{number}"
            || !root.TryGetProperty("pid", out var pid) || pid.ValueKind != JsonValueKind.Number
            || !pid.TryGetInt32(out var value) || value <= 0) return null;
        return value;
    }

    private bool TryStopMuMuDevice(int pid, DateTime beforeShutdown)
    {
        try
        {
            if (_emulatorConsoleExe == null || IsAdbReady(AdbReadyAttemptTimeoutMs)) return false;
            using var device = Process.GetProcessById(pid);
            // 持有句柄直到复核及退出完成，避免 PID 被重用。只允许同一安装目录的设备进程。
            _ = device.Handle;
            var path = device.MainModule?.FileName;
            var root = Directory.GetParent(_emulatorConsoleExe)?.Parent?.FullName;
            if (path == null || root == null || device.StartTime.ToUniversalTime() >= beforeShutdown
                || !Path.GetFileName(path).Equals(EmulatorEnvironmentHelper.MuMuDeviceProcessName + ".exe", StringComparison.OrdinalIgnoreCase)
                || !path.StartsWith(Path.Combine(root, "nx_device") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return false;
            var state = QueryMuMuProcessState(out var currentPid);
            if (state == false) return true;
            if (currentPid != pid || device.HasExited) return false;
            _recoveryToken.ThrowIfCancellationRequested();
            LoggerHelper.Warning($"[RestartGameAction] 控制台关闭超时，仅结束已核实的 MuMu 实例 {InstanceText} 设备进程 {pid}");
            device.Kill(entireProcessTree: false);
            if (!device.WaitForExit(KillProcessWaitMs)) return false;
            var deadline = Environment.TickCount64 + KillProcessWaitMs;
            while (Environment.TickCount64 < deadline)
            {
                if (QueryMuMuProcessState() == false) return true;
                WaitForRecovery(500);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or IOException)
        {
            LoggerHelper.Warning($"[RestartGameAction] 无法确认或关闭 MuMu 设备进程 {pid}：{ex.Message}");
        }
        return false;
    }

    private bool? QueryMuMuProcessState() => QueryMuMuProcessState(out _);

    private bool? QueryMuMuProcessState(out int? pid)
    {
        pid = null;
        if (_emulatorConsoleExe == null || _instanceIndex == null) return null;
        _recoveryToken.ThrowIfCancellationRequested();
        var result = RunHiddenProcess(_emulatorConsoleExe,
            $"info {(_mumuConsoleUsesVmIndexFlag ? "--vmindex" : "-v")} {_instanceIndex}", 3000);
        var state = !result.TimedOut && result.ExitCode == 0 ? ParseMuMuProcessState(result.StandardOutput) : null;
        if (state == true) pid = GetMuMuDevicePid(result.StandardOutput, _instanceIndex.Value, _adbSerial);
        LoggerHelper.Info($"[RestartGameAction] MuMu 实例 {InstanceText} 状态查询：运行={state?.ToString() ?? "未知"}，超时={result.TimedOut}，退出码={result.ExitCode}，输出={result.StandardOutput}，错误={result.StandardError}");
        return state;
    }

    /// <summary>
    /// 雷电、夜神、逍遥：优先用各自控制台关闭实例，控制台不可用或未生效时强制结束进程，
    /// 再通过控制台拉起实例。
    /// </summary>
    private bool RestartConsoleEmulator(bool force)
    {
        var closed = false;
        if (!force && _emulatorConsoleExe != null && _emulatorConsoleCommands != null)
        {
            LoggerHelper.Info($"[RestartGameAction] 通过控制台关闭模拟器实例 {InstanceText}...");
            closed = RunConsoleCommand(BuildConsoleArguments(_emulatorConsoleCommands.Value.Shutdown), 20000)
                     && WaitForEmulatorProcessesExit(GracefulCloseWaitMs);
            if (!closed)
                LoggerHelper.Warning("[RestartGameAction] 控制台关闭未生效，改为强制结束模拟器进程");
        }

        if (!closed)
            StopAndWaitEmulatorExit(KillProcessWaitMs);

        return LaunchAndWaitReady();
    }

    /// <summary>蓝叠没有按实例控制的稳定接口，只能结束主程序再重新启动，不保证只影响目标实例。</summary>
    private bool RestartProcessLevelEmulator()
    {
        LoggerHelper.Warning("[RestartGameAction] 蓝叠不支持按实例控制，按进程级别重启模拟器");
        StopAndWaitEmulatorExit(KillProcessWaitMs);
        return LaunchAndWaitReady();
    }

    private bool LaunchAndWaitReady()
    {
        for (var round = 0; round < EmulatorStartRounds; round++)
        {
            if (round > 0)
                LoggerHelper.Warning("[RestartGameAction] 模拟器仍未就绪，重新提交一次启动命令");

            if (!LaunchEmulatorInstance())
                LoggerHelper.Warning("[RestartGameAction] 模拟器启动命令未成功提交，继续等待 ADB 就绪");

            if (WaitForAdbReady(AdbReadyAttemptsPerRound, AdbReadyAttemptTimeoutMs, AdbReadyIntervalMs))
            {
                LoggerHelper.Info("[RestartGameAction] 模拟器已重新就绪");
                return true;
            }
        }

        _emulatorRecoveryFailure = $"模拟器启动流程结束，但 ADB 连接 {_adbSerial} 未恢复；请检查设备地址和启动状态";
        LoggerHelper.Error($"[RestartGameAction] {_emulatorRecoveryFailure}");
        return false;
    }

    /// <summary>拉起模拟器实例：优先控制台命令，控制台不可用时启动主程序。</summary>
    private bool LaunchEmulatorInstance()
    {
        var arguments = BuildLaunchArguments();
        if (arguments != null && RunConsoleCommand(arguments, 15000))
            return true;

        if (_emulatorLaunchExe == null)
            return false;

        LoggerHelper.Info($"[RestartGameAction] 启动模拟器主程序（{_emulatorLaunchExe}）...");
        try
        {
            Process.Start(new ProcessStartInfo(_emulatorLaunchExe, BuildLaunchExecutableArguments())
            {
                UseShellExecute = true,
            });
            return true;
        }
        catch (Exception e)
        {
            LoggerHelper.Info($"[RestartGameAction] 启动模拟器主程序异常: {e.Message}");
            return false;
        }
    }

    private string? BuildLaunchArguments()
    {
        if (_emulatorConsoleExe == null)
            return null;
        if (_emulatorKind == EmulatorKind.MuMu)
            return BuildMuMuArguments("launch");

        var template = _emulatorConsoleCommands?.Launch;
        return template == null ? null : BuildConsoleArguments(template);
    }

    /// <summary>
    /// 主程序启动参数：优先用启动设置里的启动参数（用户配置的实例选择），
    /// 其次为 MuMu 旧版补 -v，其余模拟器主程序不带实例参数。
    /// </summary>
    private string BuildLaunchExecutableArguments()
    {
        if (!string.IsNullOrWhiteSpace(_configuredLaunchArguments))
            return _configuredLaunchArguments;

        return _emulatorKind == EmulatorKind.MuMu && (_instanceIndex ?? 0) > 0 ? $"-v {_instanceIndex}" : "";
    }

    private string BuildMuMuArguments(string command)
    {
        var index = _instanceIndex ?? 0;
        return _mumuConsoleUsesVmIndexFlag
            ? $"control --vmindex {index} {command}"
            : $"control -v {index} {command}";
    }

    private string BuildConsoleArguments(string template)
        => string.Format(CultureInfo.InvariantCulture, template, _instanceIndex ?? 0);

    /// <summary>结束该模拟器的全部相关进程；进程不存在时跳过。</summary>
    private void ForceStopEmulatorProcesses()
    {
        foreach (var processName in _emulatorProcessNames)
        {
            if (!IsProcessRunning(processName)) continue;
            LoggerHelper.Info($"[RestartGameAction] 强制结束 {processName}.exe...");
            RunHiddenProcess("taskkill", $"/F /IM {processName}.exe /T", 8000);
        }
    }

    private void StopAndWaitEmulatorExit(int waitMs)
    {
        ForceStopEmulatorProcesses();
        if (!WaitForEmulatorProcessesExit(waitMs))
            LoggerHelper.Warning(
                $"[RestartGameAction] 模拟器进程在 {waitMs / 1000} 秒内仍未退出，继续尝试启动实例");
        WaitForRecovery(2000);
    }

    private bool WaitForEmulatorProcessesExit(int timeoutMs)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (!AnyEmulatorProcessRunning())
                return true;
            WaitForRecovery(500);
        }

        return !AnyEmulatorProcessRunning();
    }

    private bool AnyEmulatorProcessRunning() => _emulatorProcessNames.Any(IsProcessRunning);

    private static bool IsProcessRunning(string processName)
    {
        try
        {
            return Process.GetProcessesByName(processName).Length > 0;
        }
        catch
        {
            // 查询进程失败时按已退出处理，避免重启流程被查询异常打断
            return false;
        }
    }

    /// <summary>执行模拟器控制台命令，返回是否成功（退出码 0）。</summary>
    private bool RunConsoleCommand(string arguments, int timeoutMs)
    {
        if (_emulatorConsoleExe == null)
            return false;

        LoggerHelper.Info($"[RestartGameAction] 执行 {Path.GetFileName(_emulatorConsoleExe)} {arguments}");
        var (timedOut, exitCode, standardOutput, standardError) =
            RunHiddenProcess(_emulatorConsoleExe, arguments, timeoutMs);
        if (timedOut)
        {
            LoggerHelper.Info($"[RestartGameAction] 控制台命令超时（{timeoutMs / 1000} 秒），按失败处理");
            return false;
        }
        if (exitCode == 0)
            return true;

        var detail = string.Join(' ', new[] { standardOutput, standardError }
            .Where(text => !string.IsNullOrWhiteSpace(text)));
        LoggerHelper.Info($"[RestartGameAction] 控制台命令返回异常: code={exitCode} {detail}".TrimEnd());
        return false;
    }

    /// <summary>轮询 ADB，确认控制命令提交后旧连接曾经不可用。</summary>
    private bool WaitForAdbDisconnected(int maxAttempts, int attemptTimeoutMs, int intervalMs)
    {
        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            _recoveryToken.ThrowIfCancellationRequested();
            if (!IsAdbReady(attemptTimeoutMs))
                return true;

            WaitForRecovery(intervalMs);
        }

        return false;
    }

    /// <summary>轮询 ADB 判断模拟器是否恢复响应，返回是否就绪。</summary>
    private bool WaitForAdbReady(int maxAttempts, int attemptTimeoutMs, int intervalMs)
    {
        var deadline = Environment.TickCount64 + AdbReadyWindowMs;
        for (var attempt = 0; attempt < maxAttempts && Environment.TickCount64 < deadline; attempt++)
        {
            _recoveryToken.ThrowIfCancellationRequested();

            if (ProbeAdbRecovery(_adbSerial ?? "", arguments =>
                {
                    _recoveryToken.ThrowIfCancellationRequested();
                    var result = RunHiddenProcess(_adbPath!, arguments, attemptTimeoutMs);
                    if (result.TimedOut || result.ExitCode != 0)
                        LoggerHelper.Info($"[RestartGameAction] ADB 恢复检查未就绪：设备={_adbSerial}，命令={arguments}，超时={result.TimedOut}，退出码={result.ExitCode}，输出={result.StandardOutput} {result.StandardError}");
                    return !result.TimedOut && result.ExitCode == 0;
                }))
            {
                LoggerHelper.Info("[RestartGameAction] 模拟器已就绪");
                return true;
            }

            WaitForRecovery(intervalMs);
        }

        return false;
    }

    /// <summary>仅对网络设备重建连接，连接命令成功后仍须验证设备响应。</summary>
    public static bool ProbeAdbRecovery(string serial, Func<string, bool> execute)
    {
        var probe = string.IsNullOrWhiteSpace(serial) ? "shell echo ready" : $"-s {serial} shell echo ready";
        if (execute(probe))
            return true;
        if (!IPEndPoint.TryParse(serial, out _))
            return false;
        // connect 对 offline 设备可能只返回已连接，先清除该设备的旧传输连接。
        execute($"disconnect {serial}");
        execute($"connect {serial}");
        return execute(probe);
    }

    private bool IsAdbReady(int timeoutMs)
    {
        var arguments = string.IsNullOrWhiteSpace(_adbSerial)
            ? "shell echo ready"
            : $"-s {_adbSerial} shell echo ready";
        var (timedOut, exitCode, _, _) = RunHiddenProcess(_adbPath!, arguments, timeoutMs);
        return !timedOut && exitCode == 0;
    }

    /// <summary>
    /// 运行外部命令并等待退出：异步读取输出，避免子进程因管道写满而挂住；
    /// 超时后结束进程并返回 TimedOut=true。
    /// </summary>
    private static (bool TimedOut, int ExitCode, string StandardOutput, string StandardError) RunHiddenProcess(
        string fileName, string arguments, int timeoutMs)
    {
        var startInfo = new ProcessStartInfo(fileName, arguments)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        Process? process = null;
        try
        {
            process = Process.Start(startInfo);
            if (process == null)
                return (false, -1, "", "无法启动进程");

            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(timeoutMs))
            {
                try
                {
                    process.Kill(true);
                    process.WaitForExit(2000);
                }
                catch { }
                return (true, -1, outputTask.GetAwaiter().GetResult(), errorTask.GetAwaiter().GetResult());
            }

            return (false, process.ExitCode,
                outputTask.GetAwaiter().GetResult().Trim(),
                errorTask.GetAwaiter().GetResult().Trim());
        }
        catch (Exception e)
        {
            return (false, -1, "", e.Message);
        }
        finally
        {
            process?.Dispose();
        }
    }

    /// <summary>
    /// 执行一条 adb 命令，并返回命令是否成功
    /// </summary>
    private bool RunAdbCommand(string adbPath, string adbSerial, string args, out string output, out bool timedOut)
    {
        _recoveryToken.ThrowIfCancellationRequested();
        var arguments = string.IsNullOrWhiteSpace(adbSerial) ? args : $"-s {adbSerial} {args}";
        var (commandTimedOut, exitCode, standardOutput, standardError) = RunHiddenProcess(adbPath, arguments, 10000);
        output = standardOutput;
        timedOut = commandTimedOut;

        if (commandTimedOut)
        {
            LoggerHelper.Error($"[RestartGameAction] ADB 命令执行超时: {args}");
            return false;
        }

        if (exitCode != 0)
        {
            LoggerHelper.Error($"[RestartGameAction] ADB 命令执行失败: code={exitCode} out={standardOutput} err={standardError}");
            return false;
        }

        if (!string.IsNullOrWhiteSpace(standardError))
            LoggerHelper.Warning($"[RestartGameAction] ADB 命令返回警告: {standardError}");
        return true;
    }

    private bool RunAdbCommand(string adbPath, string adbSerial, string args, out string output)
        => RunAdbCommand(adbPath, adbSerial, args, out output, out _);

    private bool RunAdbCommand(string adbPath, string adbSerial, string args)
    {
        return RunAdbCommand(adbPath, adbSerial, args, out _);
    }

    private bool TryResolveLaunchActivity(string package, out string launchActivity, out bool adbTimedOut)
    {
        launchActivity = "";
        adbTimedOut = false;
        if (!RunAdbCommand(
                _adbPath!,
                _adbSerial ?? "",
                $"shell cmd package resolve-activity --brief -a android.intent.action.MAIN -c android.intent.category.LAUNCHER {package}",
                out var output,
                out adbTimedOut))
            return false;

        var component = output
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .LastOrDefault(line => line.StartsWith($"{package}/", StringComparison.Ordinal));
        if (string.IsNullOrWhiteSpace(component))
            return false;

        launchActivity = component;
        LoggerHelper.Info($"[RestartGameAction] 已解析游戏启动 Activity: {launchActivity}");
        return true;
    }

    private bool IsGameRunning(string package)
    {
        if (RunAdbCommand(_adbPath!, _adbSerial ?? "", $"shell pidof {package} || true", out var processIds))
        {
            var processId = processIds
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault(value => int.TryParse(value, out _));
            if (processId != null)
            {
                LoggerHelper.Info($"[RestartGameAction] pidof 检测到游戏进程：{processId}");
                return true;
            }
        }

        if (!RunAdbCommand(_adbPath!, _adbSerial ?? "", "shell ps -A", out var processList)
            || string.IsNullOrWhiteSpace(processList))
        {
            LoggerHelper.Warning("[RestartGameAction] 无法确认游戏进程状态，将继续重启游戏");
            return false;
        }

        var matchingProcess = processList
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(line =>
            {
                var processName = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
                return processName != null
                    && (string.Equals(processName, package, StringComparison.OrdinalIgnoreCase)
                        || processName.StartsWith($"{package}:", StringComparison.OrdinalIgnoreCase));
            });

        if (matchingProcess != null)
        {
            LoggerHelper.Info($"[RestartGameAction] ps 检测到游戏进程：{matchingProcess.Trim()}");
            return true;
        }

        LoggerHelper.Info($"[RestartGameAction] pidof 与 ps 均未发现游戏进程：{package}");
        return false;
    }

    private bool TryRestartGame(string package, out bool adbTimedOut)
    {
        adbTimedOut = false;
        _recoveryToken.ThrowIfCancellationRequested();
        LoggerHelper.Info($"[RestartGameAction] 强制停止游戏进程: {package}");
        if (!RunAdbCommand(_adbPath!, _adbSerial ?? "", $"shell am force-stop {package}", out _, out var stopTimedOut))
            LoggerHelper.Info("[RestartGameAction] 强制停止游戏失败，继续尝试启动游戏");
        adbTimedOut |= stopTimedOut;
        WaitForRecovery(2000);

        LoggerHelper.Info($"[RestartGameAction] 重新启动游戏: {package}");
        if (TryResolveLaunchActivity(package, out var launchActivity, out var resolveTimedOut))
        {
            if (!RunAdbCommand(_adbPath!, _adbSerial ?? "", $"shell am start -n {launchActivity}", out _, out var startTimedOut))
            {
                adbTimedOut |= startTimedOut;
                LoggerHelper.Info("[RestartGameAction] 使用已解析的 Activity 启动游戏失败");
                return false;
            }
        }
        else
        {
            adbTimedOut |= resolveTimedOut;
            if (!RunAdbCommand(
                    _adbPath!,
                    _adbSerial ?? "",
                    $"shell am start -a android.intent.action.MAIN -c android.intent.category.LAUNCHER -p {package}",
                    out _,
                    out var startTimedOut))
            {
                adbTimedOut |= startTimedOut;
                LoggerHelper.Info("[RestartGameAction] 游戏启动失败");
                return false;
            }
        }

        LoggerHelper.Info("[RestartGameAction] 游戏重启完成");
        return true;
    }

    /// <summary>
    /// 从当前处理器收集模拟器环境，优先重启游戏；仅在游戏重启失败时重启模拟器后重试。
    /// 供 pipeline node 与 MATR 层卡死循环检测恢复复用。
    /// emulatorUnresponsive 为 true 表示模拟器已判定无响应（Maa 回调静默超时），
    /// 先尝试恢复 ADB，仍离线时再强制重启模拟器。调用方须持有当前实例的恢复权限。
    /// skipIfRunning 为 true 时，检测到游戏进程已运行则跳过重启。
    /// </summary>
    internal static void RestartAndReloadGame(bool logAutoRecovery, MaaProcessor processor,
        CancellationToken token = default, bool emulatorUnresponsive = false, bool skipIfRunning = false)
    {
        token.ThrowIfCancellationRequested();
        if (!token.CanBeCanceled && processor.CancellationTokenSource != null)
            token = processor.CancellationTokenSource.Token;
        token.ThrowIfCancellationRequested();
        if (logAutoRecovery)
            processor.LogRestartEvent("重启游戏", "检测到游戏疑似卡死", true);
        var action = new RestartGameAction { _recoveryToken = token };
        action.EnsureEmulatorEnvironment(processor);

        var package = GetPackageName();

        if (skipIfRunning && !emulatorUnresponsive && action.IsGameRunning(package))
        {
            LoggerHelper.Info("[RestartGameAction] 游戏已运行，根据设置跳过重启");
            return;
        }

        // 无回调也可能只是传输连接失效，先检查并恢复目标设备的 ADB。
        var adbRecovered = action.IsAdbReady(AdbReadyAttemptTimeoutMs)
            || action.WaitForAdbReady(AdbReadyAttemptsPerRound, AdbReadyAttemptTimeoutMs, AdbReadyIntervalMs);
        emulatorUnresponsive = emulatorUnresponsive && !adbRecovered;

        if (emulatorUnresponsive)
        {
            processor.LogRestartEvent("重启模拟器", "模拟器无响应，强制重启模拟器", true);
            if (!action.RestartEmulator(force: true))
            {
                processor.LogRestartEvent("重启模拟器", action._emulatorRecoveryFailure, true);
                throw new InvalidOperationException(action._emulatorRecoveryFailure);
            }

            if (action.TryRestartGame(package, out _))
                processor.LogRestartEvent("重启游戏", "模拟器重启完成，游戏已重新启动", false);
            else
            {
                processor.LogRestartEvent("重启游戏", "模拟器已恢复，但游戏启动失败，停止任务", true);
                throw new InvalidOperationException("模拟器恢复后无法启动游戏");
            }
            return;
        }

        if (action.TryRestartGame(package, out var gameRestartAdbTimedOut))
        {
            processor.LogRestartEvent("重启游戏", "游戏重启完成", false);
            return;
        }

        var forceRestart = ShouldForceEmulatorRestart(emulatorUnresponsive, gameRestartAdbTimedOut);
        processor.LogRestartEvent("重启模拟器",
            forceRestart ? "游戏重启期间 ADB 超时，强制重启模拟器" : "游戏重启失败，重启模拟器", true);
        if (!action.RestartEmulator(force: forceRestart))
        {
            processor.LogRestartEvent("重启模拟器", action._emulatorRecoveryFailure, true);
            throw new InvalidOperationException(action._emulatorRecoveryFailure);
        }

        if (!action.TryRestartGame(package, out _))
        {
            processor.LogRestartEvent("重启游戏", "模拟器已恢复，但游戏启动失败，停止任务", true);
            throw new InvalidOperationException("模拟器恢复后无法启动游戏");
        }

        processor.LogRestartEvent("重启游戏", "游戏重启完成", false);
    }

    public bool Run<T>(T context, in RunArgs args, in RunResults results) where T : IMaaContext
    {
        try
        {
            ActionParamHelper.ThrowIfStopping(context);
            var parameters = ActionParamHelper.Parse(args.ActionParam);
            var logAutoRecovery = (bool?)parameters["log_auto_recovery"] ?? true;
            var skipIfRunning = (bool?)parameters["skip_if_running"] ?? false;
            if (skipIfRunning)
                LoggerHelper.Info("[RestartGameAction] 已启用游戏运行检测");
            var processor = _owner ?? ActionParamHelper.ResolveOwnerProcessor(context)
                ?? MaaProcessorManager.Instance.Current;
            if (processor == null) return false;
            using var lease = processor.RecoveryGate.TryEnter(processor.RecoveryGate.Version);
            if (lease == null)
            {
                LoggerHelper.Info("[RestartGameAction] 当前实例正在恢复，跳过重复请求");
                return false;
            }
            ActionParamHelper.ThrowIfStopping(context);
            if (logAutoRecovery)
            {
                if (!processor.TryConsumeRestartRecoveryBudget(out var recoveryAttempt))
                {
                    processor.LogRestartRecoveryLimitReached();
                    processor.RequestStopAfterActiveTask("连续自动恢复已达上限");
                    return false;
                }

                processor.LogRestartEvent("自动恢复",
                    $"第 {recoveryAttempt}/{processor.RestartRecoveryLimit} 次连续自动恢复", false);
            }

            RestartAndReloadGame(logAutoRecovery, processor: processor, skipIfRunning: skipIfRunning);
            return true;
        }
        catch (MaaStopException)
        {
            LoggerHelper.Info("[RestartGameAction] 检测到手动停止，已取消执行");
            return false;
        }
        catch (Exception e)
        {
            LoggerHelper.Error($"[RestartGameAction] 错误: {e.Message}");
            return false;
        }
    }
}
