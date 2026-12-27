using MFAAvalonia.Helper;
using Xunit;

namespace MFAAvalonia.Update.Tests;

public class ReleaseNoteFormatterTests
{
    [Theory]
    [InlineData("## What's Changed\n\n### 新增\n- 内容", "### 新增\n- 内容")]
    [InlineData("\r\n## What’s Changed\r\n### 修复", "### 修复")]
    [InlineData("## What's Changed in MATR", "## What's Changed in MATR")]
    [InlineData("说明\n## What's Changed\n正文", "说明\n## What's Changed\n正文")]
    public void HideOnlyDefaultHeading(string input, string expected)
    {
        Assert.Equal(expected, ReleaseNoteFormatter.Format(input));
    }

    [Fact]
    public void CompactGeneratedLinks()
    {
        const string url = "https://github.com/NotZoruak/MATR/pull/109";
        const string input = "* 新增中转 by @sbakm0114-arch in " + url + "\r\n\r\n## 修复\n- 修复同步 by @NotZoruak in " + url;
        var result = ReleaseNoteFormatter.Format(input);
        Assert.Equal("* 新增中转（@sbakm0114-arch · [#109](" + url + ")）\r\n\r\n## 修复\n- 修复同步（@NotZoruak · [#109](" + url + ")）", result);
        Assert.Equal(result, ReleaseNoteFormatter.Format(result));
    }
}
