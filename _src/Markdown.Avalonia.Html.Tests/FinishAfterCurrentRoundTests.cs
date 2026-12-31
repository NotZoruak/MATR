using System.Threading;
using System.Threading.Tasks;
using MaaFramework.Binding;
using MFAAvalonia.Helper.ValueType;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class FinishAfterCurrentRoundTests
{
    [Theory]
    [InlineData(4)]
    [InlineData(-1)]
    public async Task FinishAfterCurrentRoundKeepsTheSuccessfulRound(int repeatCount)
    {
        var calls = 0;
        var task = new MFATask { Count = repeatCount };
        task.MaaAction = () =>
        {
            if (++calls == 2)
            {
                Assert.True(task.RequestFinishAfterCurrentRound());
                Assert.False(task.RequestFinishAfterCurrentRound());
            }
            Assert.InRange(calls, 1, 2);
            return Task.FromResult(MaaJobStatus.Succeeded);
        };

        var result = await task.Run(CancellationToken.None);

        Assert.Equal(MFATask.MFATaskStatus.SUCCEEDED, result.Status);
        Assert.Equal(2, calls);
        Assert.Equal(2, task.StopQueueAfterRoundCount);
    }

    [Fact]
    public async Task FailedRoundKeepsTheExistingFailurePolicy()
    {
        var calls = 0;
        var task = new MFATask { Count = 3, ContinueOnError = true };
        task.MaaAction = () =>
        {
            if (++calls != 1)
                return Task.FromResult(MaaJobStatus.Succeeded);

            Assert.True(task.RequestFinishAfterCurrentRound());
            return Task.FromResult(MaaJobStatus.Failed);
        };

        var result = await task.Run(CancellationToken.None);

        Assert.Equal(MFATask.MFATaskStatus.FAILED, result.Status);
        Assert.True(result.ContinueQueue);
        Assert.Equal(3, calls);
        Assert.Null(task.StopQueueAfterRoundCount);
    }
}
