using MFAAvalonia.Helper;
using Xunit;

namespace MFAAvalonia.Update.Tests;

public class GitHubAssetPriorityTests
{
    [Fact]
    public void 精确匹配系统的MATR发布包优先于不兼容资产()
    {
        var windows = GitHubAssetPriority.Rank("MATR-v1.1.0-win-x64.zip", "win", "win", "x64");
        var macos = GitHubAssetPriority.Rank("MATR-v1.1.0-macos-arm64.zip", "win", "win", "x64");

        Assert.True(windows > 0);
        Assert.Equal(-1, macos);
    }

    [Fact]
    public void MATR标签优先于通用包和其他宿主标签()
    {
        var matr = GitHubAssetPriority.Rank("MATR-v1.1.0-win-x64.zip", "win", "win", "x64");
        var generic = GitHubAssetPriority.Rank("resource-win-x64.zip", "win", "win", "x64");
        var mfa = GitHubAssetPriority.Rank("MFAAvalonia-win-x64.zip", "win", "win", "x64");
        var mxu = GitHubAssetPriority.Rank("MXU-win-x64.zip", "win", "win", "x64");

        Assert.True(matr > generic);
        Assert.True(generic > mfa);
        Assert.True(generic > mxu);
    }

    [Theory]
    [InlineData("MATR-v1.1.0-win-x86_64.zip", "win", "win", "x64")]
    [InlineData("MATR-v1.1.0-windows-amd64.zip", "win", "win", "x64")]
    [InlineData("MATR-v1.1.0-macos-arm64.zip", "osx", "unix", "arm64")]
    [InlineData("MATR-v1.1.0-osx-aarch64.zip", "osx", "unix", "arm64")]
    [InlineData("MATR-v1.1.0-linux-armv7.zip", "linux", "unix", "arm")]
    public void 系统架构别名能够匹配目标平台(string name, string os, string family, string arch)
    {
        Assert.True(GitHubAssetPriority.Rank(name, os, family, arch) > 0);
    }

    [Theory]
    [InlineData("MATR-v1.1.0-win-arm64.zip")]
    [InlineData("MATR-v1.1.0-win-x64.zip.sha256")]
    [InlineData("MATR-v1.1.0-win-x64.zip.sig")]
    [InlineData("MATR-v1.1.0-win-x64.zip.sha512")]
    [InlineData("MATR-v1.1.0-win-x64.zip.asc")]
    public void 错误架构和校验文件不得入选(string name)
    {
        Assert.Equal(-1, GitHubAssetPriority.Rank(name, "win", "win", "x64"));
    }

    [Fact]
    public void 安卓与桌面安装包采用不同扩展名约束()
    {
        Assert.Equal(-1, GitHubAssetPriority.Rank("MATR-v1.1.0-android-arm64.apk", "win", "win", "x64"));
        Assert.True(GitHubAssetPriority.Rank("MATR-v1.1.0-android-arm64.apk", "android", "android", "arm64") > 0);
        Assert.Equal(-1, GitHubAssetPriority.Rank("MATR-v1.1.0-android-arm64.zip", "android", "android", "arm64"));
    }

    [Fact]
    public void 桌面资源包允许无平台标签但安卓资源包必须标注()
    {
        Assert.True(GitHubAssetPriority.Rank("resource.zip", "win", "win", "x64") > 0);
        Assert.Equal(-1, GitHubAssetPriority.Rank("resource.zip", "android", "android", "arm64"));
    }

    [Fact]
    public void 项目名中的普通片段不会被误识别为宿主标签()
    {
        var matr = GitHubAssetPriority.Rank("MATR-v1.1.0-win-x64.zip", "win", "win", "x64");
        var smart = GitHubAssetPriority.Rank("smart-win-x64.zip", "win", "win", "x64");

        Assert.True(matr > smart);
    }
}
