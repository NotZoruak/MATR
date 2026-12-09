using MFAAvalonia.ViewModels.Pages;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class SwordExpCurveTests
{
    [Fact]
    public void 极化前累计经验包含各刀种修行扣减()
    {
        Assert.Equal(445_888, SwordExpCurves.GetPreKiwameCumulativeExp("短刀", 2));
        Assert.Equal(540_800 + 588, SwordExpCurves.GetPreKiwameCumulativeExp("胁差", 2));
        Assert.Equal(648_800 + 588, SwordExpCurves.GetPreKiwameCumulativeExp("三花打", 2));
        Assert.Equal(648_800 + 588, SwordExpCurves.GetPreKiwameCumulativeExp("四花打", 2));
        Assert.Equal(770_800 + 588, SwordExpCurves.GetPreKiwameCumulativeExp("太刀", 2));
        Assert.Equal(907_800 + 588, SwordExpCurves.GetPreKiwameCumulativeExp("大太刀", 2));
        Assert.Equal(540_800 + 588, SwordExpCurves.GetPreKiwameCumulativeExp("枪", 2));
        Assert.Equal(540_800 + 588, SwordExpCurves.GetPreKiwameCumulativeExp("薙刀", 2));
        Assert.Equal(907_800 + 588, SwordExpCurves.GetPreKiwameCumulativeExp("剑", 2));
    }

    [Fact]
    public void 普通短刀九十九级经验对应极三十五级()
    {
        const long preKiwameExp = 1_927_800;

        Assert.Equal(35, SwordExpCurves.GetKiwameLevel("短刀", preKiwameExp));
        Assert.Equal(127_845, SwordExpCurves.GetPreKiwameCumulativeExp("短刀", 36) - preKiwameExp);
    }

    [Fact]
    public void 极化前经验达到一级门槛时对应极一级且未满级()
    {
        var levelOneThreshold = SwordExpCurves.GetPreKiwameCumulativeExp("太刀", 1);

        Assert.Equal(1, SwordExpCurves.GetKiwameLevel("太刀", levelOneThreshold));
        Assert.True(SwordExpCurves.GetKiwameLevel("太刀", levelOneThreshold) < SwordExpCurves.MaximumLevel);
    }

    [Fact]
    public void 极化前经验达到一九九级门槛时对应极一九九级()
    {
        var maximumThreshold = SwordExpCurves.GetPreKiwameCumulativeExp("剑", SwordExpCurves.MaximumLevel);

        Assert.Equal(SwordExpCurves.MaximumLevel,
            SwordExpCurves.GetKiwameLevel("剑", maximumThreshold + 1_000_000));
    }

    [Theory]
    [InlineData(11, "短刀")]
    [InlineData(12, "胁差")]
    [InlineData(13, "三花打")]
    [InlineData(18, "四花打")]
    [InlineData(14, "太刀")]
    [InlineData(15, "大太刀")]
    [InlineData(16, "枪")]
    [InlineData(17, "薙刀")]
    [InlineData(110, "剑")]
    public void 静态资料生长类型映射到正确极后曲线(long growType, string swordType)
    {
        Assert.Equal(swordType, SwordExpCurves.GetSwordTypeByGrowType(growType));
    }

    [Theory]
    [InlineData(1, 1, "短刀")]
    [InlineData(2, 2, "胁差")]
    [InlineData(3, 3, "三花打")]
    [InlineData(3, 8, "四花打")]
    [InlineData(4, 4, "太刀")]
    [InlineData(5, 5, "大太刀")]
    [InlineData(6, 6, "枪")]
    [InlineData(7, 7, "薙刀")]
    [InlineData(10, 10, "剑")]
    public void 普通形态刀种能够推导极后曲线(long type, long typeReal, string swordType)
    {
        Assert.Equal(swordType, SwordExpCurves.GetSwordTypeByPreKiwameType(type, typeReal));
    }
}
