using MFAAvalonia.Helper;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class RestartRecoveryBudgetTests
{
    [Fact]
    public void 默认连续恢复上限为三次()
    {
        Assert.Equal(3, RestartRecoveryBudget.DefaultLimit);
    }

    [Fact]
    public void 连续自动恢复允许三次并在第四次拒绝()
    {
        var budget = new RestartRecoveryBudget(3);

        Assert.True(budget.TryConsume(out var first));
        Assert.True(budget.TryConsume(out var second));
        Assert.True(budget.TryConsume(out var third));
        Assert.False(budget.TryConsume(out var fourth));

        Assert.Equal(1, first);
        Assert.Equal(2, second);
        Assert.Equal(3, third);
        Assert.Equal(3, fourth);
        Assert.True(budget.IsExhausted);
    }

    [Fact]
    public void 有效推进后重置恢复预算()
    {
        var budget = new RestartRecoveryBudget(3);
        budget.TryConsume(out _);
        budget.TryConsume(out _);

        budget.Reset();

        Assert.False(budget.IsExhausted);
        Assert.True(budget.TryConsume(out var attempt));
        Assert.Equal(1, attempt);
    }
}
