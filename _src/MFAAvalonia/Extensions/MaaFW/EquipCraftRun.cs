using System;
using System.Globalization;
using Newtonsoft.Json.Linq;

namespace MFAAvalonia.Extensions.MaaFW;

/// <summary>一份状态对应一次队列项运行。跨轮保留成功次数和未结算的库存基准。</summary>
internal sealed class EquipCraftRun
{
    internal enum Decision { Ready, Single, Ten, Success, Limit, Invalid, Full, Insufficient, Abnormal }

    internal int Successes { get; private set; }
    internal int Minimum { get; private set; }
    internal int Row { get; private set; }
    private bool _ten;
    private bool _fallback;
    private (int Count, int Capacity)? _current;
    private (int Count, int Capacity)? _pending;

    internal static bool ReadNumber(string? value, out int result) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result);

    internal Decision Begin(JObject settings)
    {
        _current = null;
        if (!ReadNumber(settings["limit"]?.ToString(), out var limit) || limit < 1
            || !ReadNumber(settings["minimum"]?.ToString(), out var minimum)
            || !ReadNumber(settings["row"]?.ToString(), out var row) || row is < 1 or > 5)
            return Decision.Invalid;

        Minimum = minimum;
        Row = row;
        _ten = settings["ten"]?.Type == JTokenType.Boolean && (bool)settings["ten"]!;
        _fallback = settings["fallback"]?.Type == JTokenType.Boolean && (bool)settings["fallback"]!;
        return Successes >= limit ? Decision.Limit : Decision.Ready;
    }

    internal Decision Observe(string? inventory)
    {
        _current = null;
        var parts = inventory?.Split('/');
        if (parts is not { Length: 2 } || !ReadNumber(parts[0], out var count)
            || !ReadNumber(parts[1], out var capacity) || capacity == 0 || count > capacity)
            return Decision.Abnormal;

        if (_pending is { } before)
        {
            if (capacity != before.Capacity || count < before.Count)
                return Decision.Abnormal;
            if (count > before.Count)
            {
                _pending = null;
                Successes++;
                return Decision.Success;
            }
            // 持有量没变时仍保留基准，后续复核可能读到迟到的成功。
        }

        var remaining = capacity - count;
        if (remaining == 0)
            return Decision.Full;
        if (_ten && remaining < 10 && !_fallback)
            return Decision.Insufficient;
        _current = (count, capacity);
        return _ten && remaining >= 10 ? Decision.Ten : Decision.Single;
    }

    internal bool Prepare()
    {
        if (_current == null || (_pending != null && _pending != _current))
            return false;
        _pending = _current;
        return true;
    }
}
