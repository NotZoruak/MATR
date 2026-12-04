using System;
using System.Threading;
using System.Threading.Tasks;
using MaaFramework.Binding;
using MaaFramework.Binding.Custom;
using MFAAvalonia.Extensions.MaaFW;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class InstanceScopedCustomActionTests
{
    private static readonly AsyncLocal<string?> CurrentInstance = new();

    [Fact]
    public void 资源动作在并发回调内独立保存状态和实例上下文()
    {
        var prototype = new ProbeAction { Name = "保留动作名" };
        var first = new InstanceScopedCustomAction(prototype, () => new Scope("A"));
        var second = new InstanceScopedCustomAction(prototype, () => new Scope("B"));
        Assert.Equal(prototype.Name, first.Name);
        Parallel.Invoke(
            () => { for (var i = 0; i < 20; i++) Assert.True(Invoke(first, "A")); },
            () => { for (var i = 0; i < 20; i++) Assert.True(Invoke(second, "B")); });
        Assert.Null(CurrentInstance.Value);
        Assert.Equal(0, prototype.Calls);
    }

    [Fact]
    public void 动作抛出异常时恢复原有上下文()
    {
        var action = new InstanceScopedCustomAction(new ProbeAction(), () => new Scope("A"));
        using var outer = new Scope("外部");
        Assert.Throws<InvalidOperationException>(() => Invoke(action, "异常"));
        Assert.Equal("外部", CurrentInstance.Value);
    }

    [Fact]
    public void 内置动作保留已有对象与构造状态()
    {
        var original = new ProbeAction();
        var action = new InstanceScopedCustomAction(original, () => new Scope("A"), createInstance: false);
        Assert.True(Invoke(action, "A"));
        Assert.Equal(1, original.Calls);
    }

    [Fact]
    public void 识别回调独立绑定实例并恢复上下文()
    {
        var prototype = new ProbeRecognition();
        var first = new InstanceScopedCustomRecognition(prototype, () => new Scope("A"));
        var second = new InstanceScopedCustomRecognition(prototype, () => new Scope("B"));
        AnalyzeResults results = default;
        var args = new AnalyzeArgs { RecognitionParam = "A" };
        Assert.True(first.Analyze<IMaaContext>(null!, in args, in results));
        args = new AnalyzeArgs { RecognitionParam = "B" };
        Assert.True(second.Analyze<IMaaContext>(null!, in args, in results));
        Assert.Null(CurrentInstance.Value);
        Assert.Equal(0, prototype.Calls);
    }

    public sealed class ProbeRecognition : IMaaCustomRecognition
    {
        public string Name { get; set; } = "测试识别";
        public int Calls { get; private set; }
        public bool Analyze<T>(T context, in AnalyzeArgs args, in AnalyzeResults results) where T : IMaaContext
        {
            Calls++;
            return CurrentInstance.Value == args.RecognitionParam;
        }
    }

    private static bool Invoke(IMaaCustomAction action, string expected)
    {
        var args = new RunArgs { ActionParam = expected };
        RunResults results = default;
        return action.Run<IMaaContext>(null!, in args, in results);
    }

    private sealed class Scope : IDisposable
    {
        private readonly string? _previous = CurrentInstance.Value;
        public Scope(string instance) => CurrentInstance.Value = instance;
        public void Dispose() => CurrentInstance.Value = _previous;
    }

    public sealed class ProbeAction : IMaaCustomAction
    {
        public string Name { get; set; } = "测试动作";
        public int Calls { get; private set; }
        private string? _owner;
        public bool Run<T>(T context, in RunArgs args, in RunResults results) where T : IMaaContext
        {
            if (args.ActionParam == "异常") throw new InvalidOperationException("测试异常");
            _owner ??= CurrentInstance.Value;
            Calls++;
            Thread.Yield();
            return _owner == args.ActionParam && CurrentInstance.Value == args.ActionParam;
        }
    }
}
