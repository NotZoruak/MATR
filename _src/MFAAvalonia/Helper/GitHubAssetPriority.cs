using System;
using System.Text.RegularExpressions;

namespace MFAAvalonia.Helper;

internal static class GitHubAssetPriority
{
    // 按完整标签匹配系统和架构，避免把项目名或版本号中的片段误当成目标标识。
    private static readonly Regex Labels = new(@"[a-z0-9]+", RegexOptions.CultureInvariant);

    internal static int Rank(string? name, string os, string family, string arch)
    {
        if (string.IsNullOrWhiteSpace(name))
            return -1;

        var file = name.ToLowerInvariant();
        if (file.EndsWith(".apk", StringComparison.Ordinal) != (os == "android")
            || file.EndsWith(".sha256", StringComparison.Ordinal)
            || file.EndsWith(".sig", StringComparison.Ordinal)
            || file.EndsWith(".sha512", StringComparison.Ordinal)
            || file.EndsWith(".asc", StringComparison.Ordinal))
        {
            return -1;
        }

        var platform = 0;
        var architectureMatched = false;
        var host = 2;
        foreach (Match match in Labels.Matches(file.Replace("x86_64", "x64")))
        {
            var label = match.Value switch
            {
                "windows" => "win",
                "macos" or "mac" or "darwin" => "osx",
                "debian" or "ubuntu" => "linux",
                "amd64" => "x64",
                "aarch64" => "arm64",
                "i386" or "i686" => "x86",
                "armv7" or "armv7a" or "armeabi" => "arm",
                _ => match.Value
            };

            switch (label)
            {
                case "win" or "osx" or "linux" or "android" or "unix" or "bsd" or "freebsd":
                    if (label == os)
                        platform = 2;
                    else if (label == family)
                        platform = Math.Max(platform, 1);
                    else
                        return -1;
                    break;
                case "x64" or "x86" or "arm64" or "arm":
                    if (label != arch)
                        return -1;
                    architectureMatched = true;
                    break;
                case "matr":
                    host = 4;
                    break;
                case "mfa" or "mfaavalonia" or "mxu" when host < 4:
                    host = 0;
                    break;
            }
        }

        // 桌面端允许无系统标签的通用资源包；安卓包必须明确标注目标平台或架构。
        if (os == "android" && platform == 0 && !architectureMatched)
            return -1;

        return platform * 6 + (architectureMatched ? 3 : 0) + host;
    }
}
