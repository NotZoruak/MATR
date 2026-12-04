using System;
using MaaFramework.Binding;
using MaaFramework.Binding.Custom;

namespace MFAAvalonia.Extensions.MaaFW;

/// <summary>在识别回调线程内绑定所属实例，资源识别器另行创建独立对象。</summary>
public sealed class InstanceScopedCustomRecognition : IMaaCustomRecognition
{
    private readonly IMaaCustomRecognition _recognition;
    private readonly Func<IDisposable> _beginScope;

    public InstanceScopedCustomRecognition(IMaaCustomRecognition prototype, Func<IDisposable> beginScope,
        bool createInstance = true)
    {
        _recognition = createInstance
            ? Activator.CreateInstance(prototype.GetType()) as IMaaCustomRecognition
                ?? throw new InvalidOperationException($"无法创建资源识别器：{prototype.Name}")
            : prototype;
        _recognition.Name = prototype.Name;
        _beginScope = beginScope;
    }

    public string Name { get => _recognition.Name; set => _recognition.Name = value; }

    public bool Analyze<T>(T context, in AnalyzeArgs args, in AnalyzeResults results) where T : IMaaContext
    {
        using var scope = _beginScope();
        return _recognition.Analyze(context, in args, in results);
    }
}
