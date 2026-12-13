using MFAAvalonia.Extensions.MaaFW.Custom;
using System;
using System.Collections.Generic;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class ExpeditionRosterReaderTests
{
    [Fact]
    public void 名条被截断时应拒绝整帧结果()
    {
        var resolver = CreateResolver(
            ("信浓藤四郎", "信浓藤四郎"),
            ("毛利藤四郎", "毛利藤四郎"),
            ("今剑", "今剑"));

        var resolved = ExpeditionRosterReader.TryResolveMembers(
            ["信浓藤四郎", "毛利藤四郎", "今"],
            resolver,
            out _,
            out var unreadable);

        Assert.False(resolved);
        Assert.Equal(["今"], unreadable);
    }

    [Fact]
    public void 后续完整名条应允许继续校验()
    {
        var resolver = CreateResolver(
            ("信浓藤四郎", "信浓藤四郎"),
            ("毛利藤四郎", "毛利藤四郎"),
            ("今剑", "今剑"));

        var resolved = ExpeditionRosterReader.TryResolveMembers(
            ["信浓藤四郎", "毛利藤四郎", "今剑"],
            resolver,
            out var roster,
            out var unreadable);

        Assert.True(resolved);
        Assert.Empty(unreadable);
        Assert.Equal(["信浓藤四郎", "毛利藤四郎", "今剑"], roster);
    }

    [Fact]
    public void 读取应在首次完整结果出现时停止重试()
    {
        var attempts = 0;

        var result = ExpeditionRosterReader.RetryUntilAvailable<string>(
            ExpeditionRosterReader.MaxReadAttempts,
            _ =>
            {
                attempts++;
                return attempts < 3 ? null : "完整名条";
            });

        Assert.Equal(3, attempts);
        Assert.Equal("完整名条", result);
    }

    [Fact]
    public void 读取应达到最大次数后安全放弃()
    {
        var attempts = 0;

        var result = ExpeditionRosterReader.RetryUntilAvailable<string>(
            ExpeditionRosterReader.MaxReadAttempts,
            _ =>
            {
                attempts++;
                return null;
            });

        Assert.Equal(ExpeditionRosterReader.MaxReadAttempts, attempts);
        Assert.Null(result);
    }

    [Fact]
    public void 前三次OCR失败不应写入警告第四次才写入()
    {
        Assert.False(ExpeditionRosterReader.ShouldReportOcrFailure(0));
        Assert.False(ExpeditionRosterReader.ShouldReportOcrFailure(1));
        Assert.False(ExpeditionRosterReader.ShouldReportOcrFailure(2));
        Assert.True(ExpeditionRosterReader.ShouldReportOcrFailure(3));
    }

    private static Func<string, string?> CreateResolver(params (string Text, string Name)[] entries)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (text, name) in entries)
            names[text] = name;

        return text => names.TryGetValue(text, out var name) ? name : null;
    }
}
