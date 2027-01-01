using MaaFramework.Binding;
using MaaFramework.Binding.Buffers;
using MaaFramework.Binding.Custom;
using MFAAvalonia.Extensions.MaaFW;
using MFAAvalonia.Helper;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

#if MATR_ANDROID_AGENT
using EquipCraftTask = MFAAvalonia.Extensions.MaaFW.PortableActivityTask;
#else
using EquipCraftTask = MFAAvalonia.Extensions.MaaFW.MaaInterface.MaaInterfaceTask;
#endif

namespace MFAAvalonia.Extensions.MaaFW.Custom;

/// <summary>读取刀装制作状态，并按参数提供对应识别结果。</summary>
public sealed class EquipCraftRecognition : IMaaCustomRecognition
{
    private static readonly int[][] ResourceRois =
    [
        [399, 15, 84, 27],
        [536, 14, 85, 27],
        [676, 13, 85, 28],
        [817, 14, 84, 27]
    ];

    private static readonly int[][] InventoryRois =
    [
        [782, 104, 68, 34],
        [856, 104, 68, 34]
    ];

#if !MATR_ANDROID_AGENT
    private long _taskRunGeneration = -1;
#endif
    private int _successfulBatches;
    private int? _inventoryBaseline;

    public string Name { get; set; } = nameof(EquipCraftRecognition);

    public bool Analyze<T>(T context, in AnalyzeArgs args, in AnalyzeResults results) where T : IMaaContext
    {
        try
        {
            ActionParamHelper.ThrowIfStopping(context);
            var parameters = ActionParamHelper.Parse(args.RecognitionParam);
            var mode = (string?)parameters["mode"];
            if (string.Equals(mode, "count", StringComparison.OrdinalIgnoreCase))
                return AnalyzeCraftCount(context, parameters);

            if (string.Equals(mode, "resource", StringComparison.OrdinalIgnoreCase))
                return AnalyzeResourceShortage(context, parameters);

            if (string.Equals(mode, "inventory", StringComparison.OrdinalIgnoreCase))
                return AnalyzeInventoryLimit(context);

            if (string.Equals(mode, "success", StringComparison.OrdinalIgnoreCase))
                return AnalyzeCraftSuccess(context);

            LoggerHelper.Warning($"[刀装制作] 不支持的识别模式：{mode ?? "空"}");
            return false;
        }
        catch (MaaStopException)
        {
            return false;
        }
        catch (Exception exception)
        {
            LoggerHelper.Warning($"[刀装制作] 识别失败：{exception.Message}");
            return false;
        }
    }

    /// <summary>判断成功制作批次是否已经达到配置上限。</summary>
    public static bool HasReachedLimit(int successfulBatches, int limit)
        => successfulBatches >= 0 && limit > 0 && successfulBatches >= limit;

    /// <summary>判断四种资源中是否有任一种低于资源下限。</summary>
    public static bool HasResourceShortage(IReadOnlyList<int> resources, int minimum)
        => minimum >= 0
            && resources.Count > 0
            && resources.All(resource => resource >= 0)
            && resources.Min() < minimum;

    /// <summary>判断当前刀装数量是否正好达到持有上限。</summary>
    public static bool HasReachedInventoryLimit(int current, int capacity)
        => current >= 0 && capacity >= 0 && current == capacity;

    private bool AnalyzeCraftCount<T>(T context, JObject parameters) where T : IMaaContext
    {
#if MATR_ANDROID_AGENT
        if (!TryReadIntegerParameter(parameters, "limit", out var limit))
        {
            LoggerHelper.Warning("[刀装制作] 未读取到有效的最多制作次数，次数识别未命中");
            return false;
        }
#else
        var processor = ActionParamHelper.ResolveOwnerProcessor(context);
        if (processor == null)
        {
            LoggerHelper.Warning("[刀装制作] 无法定位执行实例，次数识别未命中");
            return false;
        }

        ResetForNewTaskRun(processor);
        if (!TryReadCraftLimit(processor.GetActiveTaskDefinition(), out var limit))
        {
            LoggerHelper.Warning("[刀装制作] 未读取到有效的最多制作次数，次数识别未命中");
            return false;
        }
#endif

        var reached = HasReachedLimit(_successfulBatches, limit);
        LoggerHelper.Info(
            $"[刀装制作] 已成功制作 {_successfulBatches}/{limit} 批，" +
            (reached ? "已达到制作上限" : "尚未达到制作上限"));
        return reached;
    }

    private static bool AnalyzeResourceShortage<T>(T context, JObject parameters) where T : IMaaContext
    {
#if MATR_ANDROID_AGENT
        if (!TryReadIntegerParameter(parameters, "minimum", out var minimum))
        {
            LoggerHelper.Warning("[刀装制作] 未读取到有效的资源下限，资源识别未命中");
            return false;
        }
#else
        var processor = ActionParamHelper.ResolveOwnerProcessor(context);
        if (processor == null)
        {
            LoggerHelper.Warning("[刀装制作] 无法定位执行实例，资源识别未命中");
            return false;
        }

        if (!TryReadResourceMinimum(processor.GetActiveTaskDefinition(), out var minimum))
        {
            LoggerHelper.Warning("[刀装制作] 未读取到有效的资源下限，资源识别未命中");
            return false;
        }
#endif

        using var image = context.GetImage();
        if (image == null)
        {
            LoggerHelper.Warning("[刀装制作] 无法获取资源页面截图，资源识别未命中");
            return false;
        }

        var resources = new int[ResourceRois.Length];
        for (var index = 0; index < ResourceRois.Length; index++)
        {
            var text = ReadOcrText(context, image, ResourceRois[index], index + 1);
            if (!TryParseResourceValue(text, out resources[index]))
            {
                LoggerHelper.Warning($"[刀装制作] 第{index + 1}种资源 OCR 无有效数字，资源识别未命中");
                return false;
            }
        }

        var lowest = resources.Min();
        var shortage = HasResourceShortage(resources, minimum);
        LoggerHelper.Info(
            $"[刀装制作] 当前资源 {string.Join("/", resources)}，最小值 {lowest}，资源下限 {minimum}，" +
            (shortage ? "低于下限" : "满足下限"));
        return shortage;
    }

    private bool AnalyzeInventoryLimit<T>(T context) where T : IMaaContext
    {
#if MATR_ANDROID_AGENT
        ResetForNewTaskRun();
#else
        var processor = ActionParamHelper.ResolveOwnerProcessor(context);
        if (processor == null)
        {
            LoggerHelper.Warning("[刀装制作] 无法定位执行实例，刀装位识别未命中");
            return false;
        }

        ResetForNewTaskRun(processor);
#endif
        using var image = context.GetImage();
        if (image == null)
        {
            LoggerHelper.Warning("[刀装制作] 无法获取刀装位截图，刀装位识别未命中");
            return false;
        }

        var currentText = ReadOcrText(context, image, InventoryRois[0], 5);
        var capacityText = ReadOcrText(context, image, InventoryRois[1], 6);
        if (!TryParseResourceValue(currentText, out var current)
            || !TryParseResourceValue(capacityText, out var capacity))
        {
            LoggerHelper.Warning("[刀装制作] 刀装位 OCR 无有效数字，刀装位识别未命中");
            return false;
        }

        var reached = HasReachedInventoryLimit(current, capacity);
        _inventoryBaseline = current;
        LoggerHelper.Info(
            $"[刀装制作] 当前刀装位 {current}/{capacity}，" +
            (reached ? "已达到持有上限" : "尚未达到持有上限"));
        return reached;
    }

    private bool AnalyzeCraftSuccess<T>(T context) where T : IMaaContext
    {
#if MATR_ANDROID_AGENT
        ResetForNewTaskRun();
#else
        var processor = ActionParamHelper.ResolveOwnerProcessor(context);
        if (processor == null)
        {
            LoggerHelper.Warning("[刀装制作] 无法定位执行实例，制作成功识别未命中");
            return false;
        }

        ResetForNewTaskRun(processor);
#endif
        if (!_inventoryBaseline.HasValue)
        {
            LoggerHelper.Warning("[刀装制作] 未读取到制作前刀装数量，制作成功识别未命中");
            return false;
        }

        using var image = context.GetImage();
        if (image == null)
        {
            LoggerHelper.Warning("[刀装制作] 无法获取制作结果截图，制作成功识别未命中");
            return false;
        }

        var currentText = ReadOcrText(context, image, InventoryRois[0], 7);
        if (!TryParseResourceValue(currentText, out var current))
        {
            LoggerHelper.Warning("[刀装制作] 制作结果刀装数量 OCR 无有效数字，制作成功识别未命中");
            return false;
        }

        var previous = _inventoryBaseline.Value;
        if (current <= previous)
        {
            LoggerHelper.Info($"[刀装制作] 制作后刀装位 {current} 未超过制作前 {previous}，制作未成功");
            return false;
        }

        _inventoryBaseline = current;
        _successfulBatches++;
        LoggerHelper.Info(
            $"[刀装制作] 制作成功，刀装位 {previous}->{current}，成功批次 +1（当前 {_successfulBatches}）");
        return true;
    }

    private static string? ReadOcrText<T>(
        T context,
        IMaaImageBuffer image,
        IReadOnlyList<int> roi,
        int index) where T : IMaaContext
    {
        var node = new MaaNode
        {
            Name = $"EquipCraftResourceOCR{index}",
            Recognition = "OCR",
            OnlyRec = true,
            Roi = new List<int>(roi)
        };
        using var detail = context.RunRecognition(node, image);
        if (string.IsNullOrWhiteSpace(detail?.Detail))
            return null;

        var query = JsonConvert.DeserializeObject<MaaExtensions.RecognitionQuery>(detail.Detail);
        if (query?.All is { Count: > 0 })
            return string.Join("", query.All.Select(item => item.Text));

        return query?.Best?.Text;
    }

    private static bool TryParseResourceValue(string? text, out int value)
    {
        var digits = Regex.Replace(text ?? string.Empty, @"\D", string.Empty);
        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out value)
            && value >= 0;
    }

    private static bool TryReadResourceMinimum(
        EquipCraftTask? task,
        out int minimum)
    {
        minimum = 0;
        var option = ActivityTaskResolver.GetActiveOptions(task)
            .FirstOrDefault(item => item.Name?.EndsWith("资源下限", StringComparison.Ordinal) == true);
        var value = option?.Data != null && option.Data.TryGetValue("minimum", out var configuredMinimum)
            ? configuredMinimum
            : null;
        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out minimum)
            && minimum >= 0;
    }

#if MATR_ANDROID_AGENT
    private void ResetForNewTaskRun()
    {
    }
#else
    private void ResetForNewTaskRun(MaaProcessor processor)
    {
        if (_taskRunGeneration == processor.TaskRunGeneration)
            return;

        _taskRunGeneration = processor.TaskRunGeneration;
        _successfulBatches = 0;
        _inventoryBaseline = null;
    }

    private static bool TryReadCraftLimit(
        EquipCraftTask? task,
        out int limit)
    {
        limit = 0;
        var option = ActivityTaskResolver.GetActiveOptions(task)
            .FirstOrDefault(item => item.Name?.EndsWith("最多制作次数", StringComparison.Ordinal) == true);
        var value = option?.Data != null && option.Data.TryGetValue("limit", out var configuredLimit)
            ? configuredLimit
            : null;
        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out limit)
            && limit > 0;
    }
#endif

    private static bool TryReadIntegerParameter(JObject parameters, string name, out int value)
    {
        value = 0;
        var token = parameters[name];
        if (token == null)
            return false;

        try
        {
            var number = (int?)token;
            if (number is >= 0)
            {
                value = number.Value;
                return true;
            }
        }
        catch
        {
            // 字符串参数由后续解析处理。
        }

        var text = (string?)token;
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= 0;
    }
}
