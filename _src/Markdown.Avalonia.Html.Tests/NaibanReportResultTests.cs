using MFAAvalonia.Extensions.MaaFW.Custom;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public sealed class NaibanReportResultTests
{
    [Fact]
    public void 金色背景识别应容忍渐变与数字遮挡()
    {
        var pixels = new byte[100 * 4];
        FillBgra(pixels, 0, 28, 253, 238, 186);
        FillBgra(pixels, 28, 44, 199, 172, 120);
        FillBgra(pixels, 44, 58, 225, 204, 154);
        FillBgra(pixels, 58, 100, 43, 43, 43);

        Assert.True(NaibanReportColorDetector.IsGoldenBackground(
            pixels,
            [170, 145, 90],
            [255, 252, 220],
            0.5));
    }

    [Fact]
    public void 白色背景不能被识别为金色()
    {
        var pixels = new byte[100 * 4];
        FillBgra(pixels, 0, 90, 255, 255, 252);
        FillBgra(pixels, 90, 100, 43, 43, 43);

        Assert.False(NaibanReportColorDetector.IsGoldenBackground(
            pixels,
            [170, 145, 90],
            [255, 252, 220],
            0.5));
    }

    [Theory]
    [InlineData("", false, NaibanReportGrowthKind.None)]
    [InlineData("+1", false, NaibanReportGrowthKind.Increased)]
    [InlineData("+", false, NaibanReportGrowthKind.Increased)]
    [InlineData("[+", false, NaibanReportGrowthKind.Increased)]
    [InlineData("+1", true, NaibanReportGrowthKind.IncreasedAndMaximum)]
    [InlineData("最大", true, NaibanReportGrowthKind.Maximum)]
    [InlineData("最大", false, NaibanReportGrowthKind.Maximum)]
    [InlineData("", true, NaibanReportGrowthKind.None)]
    [InlineData("+一", false, NaibanReportGrowthKind.Increased)]
    [InlineData("十丨", false, NaibanReportGrowthKind.Increased)]
    public void 应根据增长标记与金色背景区分四种状态(
        string marker,
        bool goldenBackground,
        NaibanReportGrowthKind expected)
    {
        Assert.Equal(expected, NaibanReportResultParser.Classify(marker, goldenBackground));
    }

    [Theory]
    [InlineData("防御", "", false, "防御-")]
    [InlineData("防御", "+1", false, "防御+1")]
    [InlineData("防御", "+", false, "防御+1")]
    [InlineData("生存", "[+", false, "生存+1")]
    [InlineData("防御", "+1", true, "防御+1（MAX）")]
    [InlineData("防御", "最大", true, "防御MAX")]
    [InlineData("防御", "", true, "防御-")]
    [InlineData("生存", "十丨", false, "生存+1")]
    public void 应使用不同文本展示四种内番状态(
        string attribute,
        string marker,
        bool goldenBackground,
        string expected)
    {
        Assert.Equal(expected, NaibanReportResultParser.FormatStat(attribute, marker, goldenBackground));
    }

    private static void FillBgra(byte[] pixels, int start, int end, byte red, byte green, byte blue)
    {
        for (var index = start; index < end; index++)
        {
            var offset = index * 4;
            pixels[offset] = blue;
            pixels[offset + 1] = green;
            pixels[offset + 2] = red;
            pixels[offset + 3] = 255;
        }
    }
}
