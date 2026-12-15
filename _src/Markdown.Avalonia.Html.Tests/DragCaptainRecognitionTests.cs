using MFAAvalonia.Extensions.MaaFW.Custom;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class DragCaptainRecognitionTests
{
    [Fact]
    public void 换队长只在可选位置存在更低值时命中()
    {
        Assert.Equal(3, DragCaptainAction.FindCaptainSource([0, 2, 3], [50, 60, 20], 0));
        Assert.True(DragCaptainAction.NeedsAdjustment([0, 2, 3], [50, 60, 20], 0, false));
        Assert.False(DragCaptainAction.NeedsAdjustment([0, 2, 3], [20, 60, 50], 0, false));
        Assert.False(DragCaptainAction.NeedsAdjustment([0, 1], [20, 20], 0, false));
        Assert.False(DragCaptainAction.NeedsAdjustment([], [], 0, false));
        Assert.False(DragCaptainAction.NeedsAdjustment([1, 2], [50, 20], 0, false));
        Assert.Equal(2, DragCaptainAction.FindCaptainSource([1, 2], [50, 20], 0, requireTarget: false));
        Assert.True(DragCaptainAction.NeedsAdjustment([1, 2], [50, 20], 1, false));
    }

    [Fact]
    public void 全队排序在队长已最低时仍检查其余位置()
    {
        Assert.True(DragCaptainAction.NeedsAdjustment([0, 2, 3], [20, 60, 50], 0, true));
        Assert.False(DragCaptainAction.NeedsAdjustment([0, 2, 3], [20, 50, 60], 0, true));
        Assert.False(DragCaptainAction.NeedsAdjustment([1, 4], [50, 50], 0, true));
    }
}
