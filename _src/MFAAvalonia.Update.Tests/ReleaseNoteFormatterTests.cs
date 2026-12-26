using MFAAvalonia.Helper;
using Xunit;

namespace MFAAvalonia.Update.Tests;

public class ReleaseNoteFormatterTests
{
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
