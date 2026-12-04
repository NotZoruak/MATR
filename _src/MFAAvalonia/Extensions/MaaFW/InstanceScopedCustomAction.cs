using System;
using MaaFramework.Binding;
using MaaFramework.Binding.Custom;

namespace MFAAvalonia.Extensions.MaaFW;

/// <summary>为每个执行实例创建独立的资源动作，并在回调线程内绑定日志上下文。</summary>
public sealed class InstanceScopedCustomAction : IMaaCustomAction
{
    private readonly IMaaCustomAction _action;
    private readonly Func<IDisposable> _beginScope;

    public InstanceScopedCustomAction(IMaaCustomAction prototype, Func<IDisposable> beginScope, bool createInstance = true)
    {
        _action = createInstance
            ? Activator.CreateInstance(prototype.GetType()) as IMaaCustomAction
                ?? throw new InvalidOperationException($"无法创建资源动作：{prototype.Name}")
            : prototype;
        _action.Name = prototype.Name;
        _beginScope = beginScope;
    }

    public string Name { get => _action.Name; set => _action.Name = value; }

    public bool Run<T>(T context, in RunArgs args, in RunResults results) where T : IMaaContext
    {
        using var scope = _beginScope();
        return _action.Run(context, in args, in results);
    }
}
