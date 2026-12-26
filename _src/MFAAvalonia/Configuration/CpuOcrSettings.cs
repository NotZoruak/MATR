using System;
using System.Globalization;
using System.Runtime.InteropServices;

namespace MFAAvalonia.Configuration;

internal static class CpuOcrSettings
{
    public static bool IsSupported => OperatingSystem.IsWindows() && RuntimeInformation.ProcessArchitecture == Architecture.X64;

    public static int Read()
    {
        var value = GlobalConfiguration.GetValue(ConfigurationKeys.CpuOcrThreads);
        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var threads)
            && threads is >= 1 and <= 8 ? threads : 4;
    }

    public static void ApplyAtStartup()
    {
        if (IsSupported)
            Environment.SetEnvironmentVariable("MATR_OCR_THREADS", Read().ToString(CultureInfo.InvariantCulture));
    }
}
