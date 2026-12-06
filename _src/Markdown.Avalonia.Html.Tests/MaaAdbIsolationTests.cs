using MFAAvalonia.Extensions.MaaFW;
using Newtonsoft.Json.Linq;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class MaaAdbIsolationTests
{
    [Fact]
    public void 重连覆盖只操作目标设备并保留其他配置()
    {
        var config = JObject.Parse(MaaAdbConnectionFallback.WithIsolatedRecovery(
            "{\"extras\":{\"mumu\":{\"index\":1}},\"command\":{\"Connect\":[\"custom\"],\"KillServer\":[\"adb\",\"kill-server\"]}}",
            "127.0.0.1:16416"));
        Assert.Equal(1, (int)config["extras"]!["mumu"]!["index"]!);
        Assert.Equal("custom", (string?)config["command"]!["Connect"]![0]);
        Assert.Equal(new[] { "{ADB}", "disconnect", "{ADB_SERIAL}" }, config["command"]!["KillServer"]!.ToObject<string[]>());
    }

    [Fact]
    public void USB设备重连也不能停止共享服务()
    {
        var config = JObject.Parse(MaaAdbConnectionFallback.WithIsolatedRecovery("", "USB123"));
        Assert.Equal(new[] { "{ADB}", "-s", "{ADB_SERIAL}", "reconnect" }, config["command"]!["KillServer"]!.ToObject<string[]>());
    }
}
