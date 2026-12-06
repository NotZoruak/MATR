using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using MATR.GameLogReaderSdk;

namespace MATR.GameLogReader;

/// <summary>串行读取单个设备的日志，缓存仅驻留内存。</summary>
public sealed class GameOverviewReader : MATR.GameLogReaderSdk.IGameLogReader
{
    public int ApiVersion => 2;
    private const string LogPathFormat = "/data/data/{0}/files/userdata/HttpRequestCollect";
    private const int ReadChunkBytes = 4 * 1024 * 1024;
    private readonly SemaphoreSlim _gate = new(1);
    private GameOverviewLogParser.IncrementalParser _parser = new();
    private string _adb = "";
    private string _serial = "";
    private string _packageName = "";
    private string _logPath = "";
    private bool _ownsRoot;
    private byte[] _boundaryBytes = [];
    private byte[] _pendingBytes = [];
    private long _offset;
    private string _prefix = "";
    private readonly EventHandler _processExitHandler;
    private int _disposed;

    public GameOverviewReader()
    {
        _processExitHandler = (_, _) =>
        {
            if (!_ownsRoot) return;
            try
            {
                var info = new ProcessStartInfo(_adb) { UseShellExecute = false, CreateNoWindow = true };
                foreach (var arg in new[] { "-s", _serial, "unroot" }) info.ArgumentList.Add(arg);
                using var process = Process.Start(info);
                process?.WaitForExit(2000);
            }
            catch { /* 退出时的权限清理不阻止进程结束。 */ }
        };
        AppDomain.CurrentDomain.ProcessExit += _processExitHandler;
    }

    public async Task<GameOverviewSnapshot> ReadAsync(string adb, string serial, string packageName, bool keepRoot)
    {
        if (string.IsNullOrWhiteSpace(packageName)
            || !System.Text.RegularExpressions.Regex.IsMatch(packageName, @"^[A-Za-z0-9_]+(?:\.[A-Za-z0-9_]+)+$"))
            throw new ArgumentException("游戏包名格式无效。", nameof(packageName));

        await _gate.WaitAsync();
        try
        {
            if (_adb != adb || _serial != serial || _packageName != packageName)
            {
                await ReleaseRootAsync();
                _adb = adb;
                _serial = serial;
                _packageName = packageName;
                _logPath = string.Format(System.Globalization.CultureInfo.InvariantCulture, LogPathFormat, packageName);
                _parser = new GameOverviewLogParser.IncrementalParser();
                _boundaryBytes = [];
                _pendingBytes = [];
                _offset = 0;
                _prefix = "";
            }
            var identity = await RunAsync("shell", "id");
            if (!identity.Contains("uid=0", StringComparison.Ordinal))
            {
                await RunAsync("root");
                _ownsRoot = true;
                await RunAsync("wait-for-device");
                identity = await RunAsync("shell", "id");
                if (!identity.Contains("uid=0", StringComparison.Ordinal))
                    throw new InvalidOperationException("模拟器未允许 ADB root，无法读取游戏日志。");
            }
            var sizeText = await RunAsync("shell", "wc -c < " + _logPath);
            if (!long.TryParse(sizeText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var size) || size < 0)
                throw new InvalidOperationException("无法确认游戏日志大小。");
            var prefix = await RunAsync("shell", "head -c 256 " + _logPath);
            // 头部变化或文件缩短视为新会话，重建基线。
            var rebuild = size < _offset || prefix != _prefix;
            if (!rebuild && _offset > 0)
            {
                var count = (int)Math.Min(128, _offset);
                var boundary = await RunAsync("exec-out", "sh", "-c", "tail -c +" + (_offset - count + 1).ToString(CultureInfo.InvariantCulture) + " " + _logPath + " | head -c " + count + " | base64");
                rebuild = !Convert.FromBase64String(boundary).AsSpan().SequenceEqual(_boundaryBytes.AsSpan(_boundaryBytes.Length - count, count));
            }
            if (rebuild)
            {
                _parser = new GameOverviewLogParser.IncrementalParser();
                _boundaryBytes = [];
                _pendingBytes = [];
                _offset = 0;
            }
            while (_offset < size)
            {
                var count = (int)Math.Min(ReadChunkBytes, size - _offset);
                var chunk = await RunBytesAsync("exec-out", "sh", "-c", "tail -c +" + (_offset + 1).ToString(CultureInfo.InvariantCulture) + " " + _logPath + " | head -c " + count.ToString(CultureInfo.InvariantCulture));
                if (chunk.Length == 0) break;

                var combined = new byte[_pendingBytes.Length + chunk.Length];
                _pendingBytes.CopyTo(combined, 0);
                chunk.CopyTo(combined, _pendingBytes.Length);
                var completeLength = Array.LastIndexOf(combined, (byte)'\n') + 1;
                if (completeLength > 0)
                    _parser.Append(System.Text.Encoding.UTF8.GetString(combined, 0, completeLength));
                _pendingBytes = combined.AsSpan(completeLength).ToArray();
                _boundaryBytes = UpdateBoundary(_boundaryBytes, chunk);
                _offset += chunk.Length;
            }
            _prefix = prefix;
            var snapshot = await Task.Run(() => _parser.Append(""));
            if (snapshot.Responses == 0)
                throw new InvalidOperationException("日志中没有可用账号数据，请进入游戏本丸后再次同步。");
            return snapshot;
        }
        finally
        {
            // 自动读取期间复用本服务申请的权限，单次手动读取结束后恢复。
            try
            {
                if (!keepRoot) await ReleaseRootAsync();
            }
            finally { _gate.Release(); }
        }
    }

    public async Task StopAsync()
    {
        await _gate.WaitAsync();
        try { await ReleaseRootAsync(); }
        finally { _gate.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        try { await StopAsync(); }
        finally
        {
            AppDomain.CurrentDomain.ProcessExit -= _processExitHandler;
            _gate.Dispose();
        }
    }

    private async Task ReleaseRootAsync()
    {
        if (!_ownsRoot) return;
        try { await RunAsync("unroot"); }
        catch { /* 设备已断开时无法恢复，不能阻止应用退出。 */ }
        _ownsRoot = false;
    }

    private async Task<string> RunAsync(params string[] arguments)
    {
        var info = new ProcessStartInfo(_adb)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8
        };
        info.ArgumentList.Add("-s");
        info.ArgumentList.Add(_serial);
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("无法启动 ADB。");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var error = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            var text = await output;
            await error;
            if (process.ExitCode != 0) throw new InvalidOperationException("ADB 读取失败，请确认设备连接、root 权限及游戏日志是否存在。");
            return text;
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(true); } catch (InvalidOperationException) { }
            throw new InvalidOperationException("ADB 读取超时，请检查模拟器连接。");
        }
    }

    private async Task<byte[]> RunBytesAsync(params string[] arguments)
    {
        var info = new ProcessStartInfo(_adb)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        info.ArgumentList.Add("-s");
        info.ArgumentList.Add(_serial);
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("无法启动 ADB。");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        using var output = new System.IO.MemoryStream();
        var copy = process.StandardOutput.BaseStream.CopyToAsync(output, timeout.Token);
        var error = process.StandardError.ReadToEndAsync(timeout.Token);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            await copy;
            await error;
            if (process.ExitCode != 0) throw new InvalidOperationException("ADB 读取失败，请确认设备连接、root 权限及游戏日志是否存在。");
            return output.ToArray();
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(true); } catch (InvalidOperationException) { }
            throw new InvalidOperationException("ADB 读取超时，请检查模拟器连接或游戏日志大小。");
        }
    }

    private static byte[] UpdateBoundary(byte[] previous, byte[] chunk)
    {
        var length = Math.Min(128, previous.Length + chunk.Length);
        var fromChunk = Math.Min(length, chunk.Length);
        var fromPrevious = length - fromChunk;
        var boundary = new byte[length];
        if (fromPrevious > 0)
            Array.Copy(previous, previous.Length - fromPrevious, boundary, 0, fromPrevious);
        if (fromChunk > 0)
            Array.Copy(chunk, chunk.Length - fromChunk, boundary, fromPrevious, fromChunk);
        return boundary;
    }
}
