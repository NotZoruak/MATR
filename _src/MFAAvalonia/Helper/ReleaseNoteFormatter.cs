using System.Text.RegularExpressions;

namespace MFAAvalonia.Helper;

internal static partial class ReleaseNoteFormatter
{
    // 仅隐藏公告开头的 GitHub 默认标题及相邻空行。
    [GeneratedRegex(@"\A(?:[ \t]*\r?\n)*[ \t]*##[ \t]+What['’]s Changed[ \t]*(?:\r?\n|\z)(?:[ \t]*\r?\n)*")]
    private static partial Regex DefaultHeading();

    [GeneratedRegex(@"(?m)^([ \t]*[-*+] +[^\r\n]+?) by (@[\w-]+(?:\[bot\])?) in (https://github\.com/[\w.-]+/[\w.-]+/pull/([0-9]+))[ \t]*(?=\r?$)")]
    private static partial Regex PullRequestLine();

    internal static string Format(string markdown) =>
        PullRequestLine().Replace(DefaultHeading().Replace(markdown, ""), "$1（$2 · [#$4]($3)）");
}
