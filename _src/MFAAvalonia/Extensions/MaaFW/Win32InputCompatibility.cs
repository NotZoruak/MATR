using MaaFramework.Binding;
using MFAAvalonia.Configuration;
using System;

namespace MFAAvalonia.Extensions.MaaFW;

internal static class Win32InputCompatibility
{
    internal static Win32InputMethod? Parse(object? value, bool keyboard)
    {
        var text = value?.ToString()?.Trim();
        // 旧版配置使用枚举名称或数值 16，均改用 PostMessage。
        if (string.Equals(text, "PostThreadMessage", StringComparison.OrdinalIgnoreCase))
            return Win32InputMethod.PostMessage;

        if (!Enum.TryParse<Win32InputMethod>(text, ignoreCase: true, out var method))
            return null;

        if (method == (Win32InputMethod)16)
            return Win32InputMethod.PostMessage;

        if (!Enum.IsDefined(method) || (keyboard && method == Win32InputMethod.AnchoredTouch))
            return null;

        return method;
    }

    internal static Win32InputMethod Read(InstanceConfiguration config, bool keyboard)
    {
        var key = keyboard ? ConfigurationKeys.Win32ControlKeyboardType : ConfigurationKeys.Win32ControlMouseType;
        var value = config.GetValue<object?>(key, defaultValue: null);
        var method = Parse(value, keyboard);
        return method is null or Win32InputMethod.None ? Win32InputMethod.SendMessage : method.Value;
    }
}
