using System;
using MFAAvalonia.Helper;
using Xunit;

namespace MFAAvalonia.Update.Tests;

public class GitHubRelayTests
{
    [Theory]
    [InlineData("http://relay.example")]
    [InlineData("https://user@relay.example")]
    [InlineData("https://relay.example/?url=")]
    [InlineData("https://relay.example/#path")]
    [InlineData("https://api.github.com/")]
    public void RejectInvalidPrefix(string prefix)
        => Assert.Throws<ArgumentException>(() => VersionChecker.NormalizeGitHubRelay(prefix));

    [Fact]
    public void PreserveDirectUrlAndRelayPath()
    {
        const string url = "https://github.com/owner/repo/releases/download/v1/file.zip";
        var relay = VersionChecker.NormalizeGitHubRelay("https://relay.example/path/");
        Assert.Equal(url, VersionChecker.ApplyGitHubRelay(url, ""));
        Assert.Equal("https://relay.example/path/" + url, VersionChecker.ApplyGitHubRelay(url, relay));
        Assert.Throws<InvalidOperationException>(() => VersionChecker.ApplyGitHubRelay("https://github.com.example/file", relay));
    }

    [Theory]
    [InlineData("<html>error</html>", false)]
    [InlineData("[{}]", false)]
    [InlineData("[{\"tag_name\":\"v1\",\"assets\":[]}]", true)]
    public void ValidateReleaseList(string body, bool expected)
        => Assert.Equal(expected, VersionChecker.IsValidGitHubReleasesJson(body));
}
