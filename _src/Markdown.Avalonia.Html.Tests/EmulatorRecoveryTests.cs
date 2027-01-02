using System.Collections.Generic;
using MFAAvalonia.Extensions.MaaFW.Custom;
using MFAAvalonia.Helper;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class EmulatorRecoveryTests
{
    [Fact]
    public void 同一实例恢复期间拒绝重复请求且不阻塞其他实例()
    {
        var gate = new GameRecoveryGate();
        var other = new GameRecoveryGate();
        var snapshot = gate.Version;
        using (var pipeline = gate.TryEnter(snapshot))
        {
            Assert.NotNull(pipeline);
            Assert.True(gate.IsRunning);
            Assert.Null(gate.TryEnter(snapshot));
            Assert.Null(gate.TryEnter(gate.Version));
            using var independent = other.TryEnter(other.Version);
            Assert.NotNull(independent);
        }
        Assert.False(gate.IsRunning);
        Assert.Null(gate.TryEnter(snapshot));
        using var monitor = gate.TryEnter(gate.Version);
        Assert.NotNull(monitor);
    }

    [Theory]
    [InlineData("0", "127.0.0.1:16384", 29352, true, 29352)]
    [InlineData("1", "127.0.0.1:16384", 29352, true, null)]
    [InlineData("0", "127.0.0.1:16416", 29352, true, null)]
    [InlineData("0", "127.0.0.1:16384", 0, true, null)]
    [InlineData("0", "127.0.0.1:16384", 29352, false, null)]
    public void 仅允许核对成功的目标实例进程(string index, string serial, int pid, bool started, int? expected)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new
        {
            index, pid, error_code = 0, adb_host_ip = "127.0.0.1", adb_port = 16384, is_process_started = started
        });
        Assert.Equal(expected, RestartGameAction.GetMuMuDevicePid(json, 0, serial));
    }

    [Fact]
    public void 网络设备失联后应先重连再检查响应()
    {
        var commands = new List<string>();
        var ready = RestartGameAction.ProbeAdbRecovery("127.0.0.1:16416", command =>
        {
            commands.Add(command);
            return commands.Count > 1;
        });
        Assert.True(ready);
        Assert.Equal(new[] { "-s 127.0.0.1:16416 shell echo ready", "disconnect 127.0.0.1:16416", "connect 127.0.0.1:16416", "-s 127.0.0.1:16416 shell echo ready" }, commands);
    }

    [Theory]
    [InlineData("USB123")]
    [InlineData("")]
    public void 非网络设备不应执行网络重连(string serial)
    {
        var commands = new List<string>();
        Assert.False(RestartGameAction.ProbeAdbRecovery(serial, command => { commands.Add(command); return false; }));
        Assert.Single(commands);
    }

    [Theory]
    [InlineData("{\"is_process_started\":false,\"error_code\":0}", true)]
    [InlineData("{\"is_process_started\":true,\"error_code\":0}", false)]
    [InlineData("{\"error_code\":1}", false)]
    [InlineData("{}", false)]
    [InlineData("invalid", false)]
    [InlineData("\uFEFF{\"is_process_started\":false,\"error_code\":0}", true)]
    public void 关闭实例必须确认进程状态而非仅凭命令提交(string json, bool expected)
        => Assert.Equal(expected, RestartGameAction.IsMuMuInstanceStopped(json));

    [Fact]
    public void offline旧连接必须清理后才能恢复()
    {
        var disconnected = false;
        var connected = false;
        Assert.True(RestartGameAction.ProbeAdbRecovery("127.0.0.1:16384", command =>
        {
            if (command == "disconnect 127.0.0.1:16384") { disconnected = true; return true; }
            if (command == "connect 127.0.0.1:16384") { connected = disconnected; return true; }
            return connected;
        }));
    }

    [Fact]
    public void connect返回成功但设备仍offline不能判为就绪()
        => Assert.False(RestartGameAction.ProbeAdbRecovery("127.0.0.1:16384", command => !command.Contains("shell")));

    [Theory]
    [InlineData("{\"error_code\":0,\"is_process_started\":true}", true)]
    [InlineData("{\"error_code\":0,\"is_process_started\":false}", false)]
    [InlineData("{\"error_code\":\"错误\",\"is_process_started\":false}", null)]
    [InlineData("{\"error_code\":1,\"is_process_started\":false}", null)]
    [InlineData("{\"error_code\":0}", null)]
    public void 状态查询失败不能冒充运行或退出(string output, bool? expected)
        => Assert.Equal(expected, RestartGameAction.ParseMuMuProcessState(output));
}
