using System.Text.RegularExpressions;

namespace MFAAvalonia.Helper;

internal static partial class ReleaseNoteFormatter
{
    // 仅处理自动生成的列表署名，保留链接目标及公告原文。
    [GeneratedRegex(@"(?m)^([ \t]*[-*+] +[^\r\n]+?) by (@[\w-]+(?:\[bot\])?) in (https://github\.com/[\w.-]+/[\w.-]+/pull/([0-9]+))[ \t]*(?=\r?$)")]
    private static partial Regex PullRequestLine();

    internal static string Format(string markdown) =>
        PullRequestLine().Replace(markdown, "$1（$2 · [#$4]($3)）");
}
