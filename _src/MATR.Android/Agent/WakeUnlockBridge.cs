using System.Net.Sockets;
using System.Text;

internal static class WakeUnlockBridge
{
    private const string PortVariable = "PI_MATR_WAKE_UNLOCK_PORT";
    private const string TokenVariable = "PI_MATR_WAKE_UNLOCK_TOKEN";
    private const int NoKeyguardResult = 4;
    private const int SuccessResult = 0;
    private const int ConnectTimeoutMs = 5000;
    private const int ReceiveTimeoutMs = 180000;

    internal static bool TryWakeUnlock(nint tasker) =>
        TryRequest(tasker, "wake", "唤醒解锁");

    internal static bool TryLockAndSleep(nint tasker) =>
        TryRequest(tasker, "sleep", "锁屏熄屏");

    private static bool TryRequest(nint tasker, string operation, string operationName)
    {
        if (Program.LogisticsTaskIsStopping(tasker))
            return false;

        var portText = Environment.GetEnvironmentVariable(PortVariable);
        var token = Environment.GetEnvironmentVariable(TokenVariable);
        if (!int.TryParse(portText, out var port) || port is <= 0 or > 65535 || string.IsNullOrWhiteSpace(token))
        {
            Console.Error.WriteLine($"[安卓后勤] 未找到设备桥接配置，无法执行{operationName}。");
            return false;
        }

        try
        {
            using var client = new TcpClient();
            var connect = client.ConnectAsync("127.0.0.1", port);
            while (!connect.Wait(500))
            {
                if (Program.LogisticsTaskIsStopping(tasker))
                    return false;
            }
            if (!connect.IsCompletedSuccessfully || !client.Connected)
            {
                Console.Error.WriteLine("[安卓后勤] 连接唤醒解锁桥接超时。");
                return false;
            }

            client.SendTimeout = ConnectTimeoutMs;
            client.ReceiveTimeout = ReceiveTimeoutMs;
            using var stream = client.GetStream();
            using var writer = new StreamWriter(stream, new UTF8Encoding(false), 1024, leaveOpen: true)
            {
                AutoFlush = true,
            };
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, 1024, leaveOpen: true);
            writer.WriteLine(token);
            writer.WriteLine(operation);
            var response = reader.ReadLineAsync();
            while (!response.Wait(500))
            {
                if (Program.LogisticsTaskIsStopping(tasker))
                    return false;
            }
            var resultText = response.GetAwaiter().GetResult();
            if (!int.TryParse(resultText, out var result))
            {
                Console.Error.WriteLine("[安卓后勤] 唤醒解锁桥接返回了无效结果。");
                return false;
            }

            if (result is not (SuccessResult or NoKeyguardResult))
            {
                Console.Error.WriteLine($"[安卓后勤] {operationName}失败，返回码：{result}。");
                return false;
            }

            Console.Error.WriteLine($"[安卓后勤] {operationName}完成。");
            return true;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"[安卓后勤] {operationName}请求失败：{error.Message}");
            return false;
        }
    }

}
