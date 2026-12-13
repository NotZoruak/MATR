using MFAAvalonia.Extensions.MaaFW.Custom;
using Xunit;

namespace MFAAvalonia.DragCaptain.Tests;

public sealed class DragGestureTests
{
    [Fact]
    public void 排序校验失败时最多只允许重试一次()
    {
        Assert.True(SortRetryPolicy.ShouldRetry(0));
        Assert.False(SortRetryPolicy.ShouldRetry(1));
    }

    [Theory]
    [InlineData(163, 637)]
    [InlineData(637, 163)]
    public void 拖动跨越多个位置时应保持触点连续且准确到达终点(int sourceY, int targetY)
    {
        var events = DragGesture.Build(477, sourceY, 477, targetY);
        Assert.Equal(new DragGestureEvent(DragGestureEventType.TouchDown, 477, sourceY), events[0]);
        Assert.Equal(new DragGestureEvent(DragGestureEventType.TouchUp, 0, 0), events[^1]);
        Assert.Equal(new DragGestureEvent(DragGestureEventType.TouchMove, 477, targetY), events[^2]);
        var previousY = sourceY;
        for (var i = 1; i < events.Count - 1; i++)
        {
            Assert.Equal(DragGestureEventType.TouchMove, events[i].Type);
            Assert.Equal(477, events[i].X);
            Assert.InRange(System.Math.Abs(events[i].Y - previousY), 1, 24);
            Assert.Equal(System.Math.Sign(targetY - sourceY), System.Math.Sign(events[i].Y - previousY));
            previousY = events[i].Y;
        }
    }
}
