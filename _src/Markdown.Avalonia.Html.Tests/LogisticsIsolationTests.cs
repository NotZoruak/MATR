using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using MFAAvalonia.Extensions.MaaFW;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using System.Threading.Tasks;
using MFAAvalonia.Extensions.MaaFW.Custom;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class LogisticsIsolationTests
{
    [Fact]
    public void 两个实例的连续未识别计数互不影响()
    {
        var first = new LogisticsRuntimeState();
        var second = new LogisticsRuntimeState();

        first.ConsecutiveUnrecognized = 2;

        Assert.Equal(2, first.ConsecutiveUnrecognized);
        Assert.Equal(0, second.ConsecutiveUnrecognized);
    }

    [Fact]
    public void 两个实例的后勤倒计时互不影响()
    {
        var first = new LogisticsRuntimeState();
        var second = new LogisticsRuntimeState();
        first.Timer.StartTimer(600);
        Assert.False(first.Timer.IsExpired());
        Assert.True(second.Timer.IsExpired());
        second.Timer.StartTimer(-1);
        Assert.True(second.Timer.IsExpired());
        Assert.False(first.Timer.IsExpired());
    }

    [Fact]
    public void 两个实例的完成时间和重置互不影响()
    {
        var first = new LogisticsRuntimeState();
        var second = new LogisticsRuntimeState();
        first.Returns.SetEarliestReturn(DateTime.Now.AddHours(1));
        second.Returns.SetEarliestReturn(DateTime.Now.AddHours(2));
        Assert.InRange(first.Returns.GetRemainingSeconds(), 3590, 3600);
        Assert.InRange(second.Returns.GetRemainingSeconds(), 7190, 7200);
        first.Returns.Reset();
        Assert.Equal(-1, first.Returns.GetRemainingSeconds());
        Assert.True(second.Returns.HasActiveExpedition());
    }

    [Fact]
    public void 一个实例等待时另一个实例不处于等待窗口()
    {
        var first = new LogisticsRuntimeState();
        var second = new LogisticsRuntimeState();
        first.Wait.BeginWait(DateTime.Now.AddHours(1));
        Assert.True(first.Wait.IsInWaitWindow());
        Assert.False(second.Wait.IsInWaitWindow());
        second.Wait.BeginWait(DateTime.Now.AddHours(1));
        first.Wait.Clear();
        Assert.True(second.Wait.IsInWaitWindow());
    }

    [Fact]
    public void 已过期等待窗口不再屏蔽恢复监控()
    {
        var state = new LogisticsRuntimeState();
        state.Wait.BeginWait(DateTime.Now.AddSeconds(-1));
        Assert.False(state.Wait.IsInWaitWindow());
    }

    [Fact]
    public void 旧运行的迟到写入和清理不会影响新状态()
    {
        var previous = new LogisticsRuntimeState();
        previous.Timer.StartTimer(600);
        var current = new LogisticsRuntimeState();
        Assert.True(current.Timer.IsExpired());
        current.Wait.BeginWait(DateTime.Now.AddHours(1));
        previous.Wait.Clear();
        previous.Timer.StartTimer(1200);
        previous.Returns.SetEarliestReturn(DateTime.Now.AddHours(1));
        Assert.True(current.Timer.IsExpired());
        Assert.Equal(-1, current.Returns.GetRemainingSeconds());
        Assert.True(current.Wait.IsInWaitWindow());
    }

    [Fact]
    public void 并行更新不同实例时状态保持独立()
    {
        var first = new LogisticsRuntimeState();
        var second = new LogisticsRuntimeState();
        Parallel.Invoke(
            () => { for (var i = 0; i < 1000; i++) first.Timer.StartTimer(600); },
            () => { for (var i = 0; i < 1000; i++) Assert.True(second.Timer.IsExpired()); });
        Assert.False(first.Timer.IsExpired());
    }
    [Theory]
    [InlineData("SwordDropLogAction")]
    [InlineData("ResourcePointLogAction")]
    [InlineData("DispatchLogAction")]
    [InlineData("RepairStartLogAction")]
    [InlineData("UpdateDataPrepareAction")]
    [InlineData("UpdateDataSaveAction")]
    [InlineData("WarehouseReadResourceAction")]
    [InlineData("WarehouseScanItemsAction")]
    [InlineData("SwordBookScanAction")]
    public void 资源日志动作可使用实例等待窗口完成动态编译(string name)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "assets", "interface.json")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        var source = File.ReadAllText(Path.Combine(directory.FullName, "assets", "resource", "base", "custom", name + ".cs"));
        var paths = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Concat(AppDomain.CurrentDomain.GetAssemblies().Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location)).Select(a => a.Location))
            .Append(typeof(LogisticsRuntimeState).Assembly.Location)
            .Distinct();
        var references = paths.Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create(name,
            [CSharpSyntaxTree.ParseText(source, cancellationToken: TestContext.Current.CancellationToken)], references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        using var output = new MemoryStream();
        var result = compilation.Emit(output, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
    }

    [Fact]
    public void 处理器重置只替换自身状态且旧清理不影响新运行()
    {
        // 绕过应用初始化，不创建执行器、不读写用户配置。
        var first = (MaaProcessor)RuntimeHelpers.GetUninitializedObject(typeof(MaaProcessor));
        var second = (MaaProcessor)RuntimeHelpers.GetUninitializedObject(typeof(MaaProcessor));
        var reset = typeof(MaaProcessor).GetMethod("ResetLogisticsState", BindingFlags.Instance | BindingFlags.NonPublic)!;
        reset.Invoke(first, null);
        reset.Invoke(second, null);
        var previous = first.LogisticsState;
        previous.Timer.StartTimer(600);
        second.LogisticsState.Timer.StartTimer(600);
        reset.Invoke(first, null);
        first.LogisticsState.Wait.BeginWait(DateTime.Now.AddHours(1));
        previous.Wait.Clear();
        previous.Timer.StartTimer(1200);
        Assert.NotSame(previous, first.LogisticsState);
        Assert.True(first.LogisticsState.Timer.IsExpired());
        Assert.True(first.LogisticsState.Wait.IsInWaitWindow());
        Assert.False(second.LogisticsState.Timer.IsExpired());
    }

}
