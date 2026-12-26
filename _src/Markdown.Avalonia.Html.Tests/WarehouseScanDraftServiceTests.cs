using MFAAvalonia.Services;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class WarehouseScanDraftServiceTests
{
    [Theory]
    [InlineData("套纸笔", "一套纸笔")]
    [InlineData("狮子螺钾鞍", "狮子螺钿鞍")]
    [InlineData("口团子", "一口团子")]
    public void NormalizeOtherItemName_修正已知物品名称误识别(string ocrName, string expectedName)
    {
        Assert.Equal(expectedName, WarehouseScanDraftService.NormalizeOtherItemName(ocrName));
    }

    [Theory]
    [InlineData("笛", "笛")]
    [InlineData("口团子", "一口团子")]
    [InlineData("御守·桃", "御守·桃")]
    public void 标准名称不调用第二路(string text, string expected)
    {
        Assert.Equal(expected, WarehouseScanDraftService.ResolveScannedName(text, () => throw new System.Exception("不应调用第二路")));
    }

    [Theory]
    [InlineData("", "琴", "琴")]
    [InlineData("", "", "")]
    [InlineData("品红", "一红", "一品红")]
    [InlineData("南蛮洞具足碎片", "南蛮具足碎片", "南蛮胴具足碎片")]
    [InlineData("御札·甲", "御札·乙", "御札·甲")]
    [InlineData("新道具", "", "新道具")]
    public void 未命中时仅调用一次第二路(string first, string second, string expected)
    {
        var calls = 0;
        Assert.Equal(expected, WarehouseScanDraftService.ResolveScannedName(first, () => { calls++; return second; }));
        Assert.Equal(1, calls);
    }
}
