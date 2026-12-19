using MFAAvalonia.Helper;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MFAAvalonia.Extensions.MaaFW.Custom;

/// <summary>
/// 任务提交前把 Pipeline 中的 Click 节点运行时转换成 HumanClickAction。
/// 不改动任何 pipeline JSON 文件：转换结果合并进任务的 pipeline_override 参数，
/// 选项已有的 action/target override 优先于转换，尊重任务设置。
/// </summary>
public static class HumanizationPipeline
{
    private static readonly object CacheLock = new();
    private static string _cacheSignature = string.Empty;
    private static Dictionary<string, JToken?> _clickTargets = new();

    /// <summary>
    /// 将拟人化转换合并进任务参数。任何异常都回退到原始参数，
    /// 拟人化绝不能成为任务跑不起来的原因。
    /// </summary>
    /// <summary>拟人化开关关闭时原样返回任务参数（原生点击），开启时执行转换。</summary>
    internal static (string Param, int Converted, string? Error) ApplyIfEnabled(
        string param, IReadOnlyList<string> resourcePaths, bool enabled)
        => enabled ? Apply(param, resourcePaths) : (param, 0, null);

    public static (string Param, int Converted, string? Error) Apply(string param, IReadOnlyList<string> resourcePaths)
    {
        try
        {
            var clickTargets = LoadClickTargets(resourcePaths);
            if (clickTargets.Count == 0)
                return (param, 0, "未找到 pipeline 资源，拟人化未生效");

            // 任务参数有两种形态：单个 override 对象，或 override 对象数组
            // （MaaToken 序列化为数组，MaaFramework 按顺序依次应用，后者覆盖前者）。
            var parsed = string.IsNullOrWhiteSpace(param) ? new JObject() : JToken.Parse(param);
            var layers = parsed switch
            {
                JArray array => array.OfType<JObject>().ToList(),
                JObject obj => new List<JObject> { obj },
                _ => throw new InvalidOperationException($"任务参数形态不支持：{parsed.Type}"),
            };

            // 汇总各层 override 的生效值：同一节点的 action/target 以最后一层为准
            var effective = new Dictionary<string, (JToken? Action, JToken? Target)>();
            foreach (var layer in layers)
            {
                foreach (var property in layer.Properties())
                {
                    if (property.Value is not JObject node)
                        continue;
                    effective.TryGetValue(property.Name, out var current);
                    effective[property.Name] = (
                        node["action"] ?? current.Action,
                        node["target"] ?? current.Target);
                }
            }

            var conversions = new JObject();
            var converted = 0;
            foreach (var (nodeName, pipelineTarget) in clickTargets)
            {
                if (TryConvertNode(conversions, effective, nodeName, pipelineTarget, isPipelineClick: true))
                    converted++;
            }
            // 选项 override 中新建的 Click 节点（不在 pipeline 文件里）同样转换
            foreach (var nodeName in effective.Keys.ToList())
            {
                if (!clickTargets.ContainsKey(nodeName)
                    && TryConvertNode(conversions, effective, nodeName, null, isPipelineClick: false))
                    converted++;
            }

            if (converted > 0)
                LoggerHelper.Info($"[拟人化] 已转换 {converted} 个 Click 节点为拟人化点击");

            string result;
            if (parsed is JArray rootArray)
            {
                // 转换作为最后一层追加，优先级最高，但不覆盖选项改掉的动作（已在判定中跳过）
                rootArray.Add(conversions);
                result = rootArray.ToString(Newtonsoft.Json.Formatting.None);
            }
            else
            {
                var root = (JObject)parsed;
                foreach (var property in conversions.Properties())
                {
                    var node = root[property.Name] as JObject ?? new JObject();
                    node["action"] = property.Value["action"]!.DeepClone();
                    root[property.Name] = node;
                }
                result = root.ToString(Newtonsoft.Json.Formatting.None);
            }
            return (result, converted, null);
        }
        catch (Exception ex)
        {
            LoggerHelper.Warning($"[拟人化] Pipeline 转换失败，使用原始参数：{ex.Message}");
            return (param, 0, $"Pipeline 转换失败，使用原始参数：{ex.Message}");
        }
    }

    private static bool TryConvertNode(
        JObject conversions,
        Dictionary<string, (JToken? Action, JToken? Target)> effective,
        string nodeName,
        JToken? pipelineTarget,
        bool isPipelineClick)
    {
        effective.TryGetValue(nodeName, out var over);
        var action = over.Action;
        JToken? target = null;

        if (action != null)
        {
            var actionType = action is JObject actionObject
                ? (string?)actionObject["type"]
                : (string?)action;
            // 选项已把动作改成 DoNothing/Custom 等，尊重设置不转换；
            // 无 type 的部分 override（如只改 custom_action_param）同样跳过。
            if (!string.Equals(actionType, "Click", StringComparison.Ordinal))
                return false;
            target = (action as JObject)?["param"]?["target"];
        }
        else if (!isPipelineClick)
        {
            // 参数中存在但 pipeline 里不是 Click 节点、且选项没给 action，不转换
            return false;
        }

        // 选项的 target override 优先于 pipeline 文件中的 target
        target ??= over.Target ?? pipelineTarget;

        var customParam = new JObject();
        if (target != null)
            customParam["target"] = target.DeepClone();
        // custom_action/custom_action_param 直接放在 action 下，与项目现有 pipeline 约定一致
        conversions[nodeName] = new JObject
        {
            ["action"] = new JObject
            {
                ["type"] = "Custom",
                ["custom_action"] = nameof(HumanClickAction),
                ["custom_action_param"] = customParam,
            },
        };
        return true;
    }

    /// <summary>
    /// 读取资源目录下全部 pipeline JSON，收集 Click 节点及其 target。
    /// 按文件路径+长度+修改时间签名缓存，资源更新后自动失效。
    /// </summary>
    private static Dictionary<string, JToken?> LoadClickTargets(IReadOnlyList<string> resourcePaths)
    {
        var files = resourcePaths
            .Select(path => Path.Combine(path, "pipeline"))
            .Where(Directory.Exists)
            .SelectMany(dir => Directory.EnumerateFiles(dir, "*.json"))
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (files.Count == 0)
            return new Dictionary<string, JToken?>();

        var signature = string.Join("|", files.Select(path =>
        {
            var info = new FileInfo(path);
            return $"{path}:{info.Length}:{info.LastWriteTimeUtc.Ticks}";
        }));

        lock (CacheLock)
        {
            if (signature == _cacheSignature)
                return _clickTargets;

            var result = new Dictionary<string, JToken?>();
            foreach (var file in files)
            {
                JObject pipeline;
                try
                {
                    pipeline = JObject.Parse(File.ReadAllText(file));
                }
                catch (Exception ex)
                {
                    LoggerHelper.Warning($"[拟人化] 读取 pipeline 失败 {Path.GetFileName(file)}：{ex.Message}");
                    continue;
                }

                foreach (var property in pipeline.Properties())
                {
                    if (property.Value is not JObject node)
                        continue;
                    var action = node["action"];
                    var actionType = action is JObject actionObject
                        ? (string?)actionObject["type"]
                        : (string?)action;
                    if (!string.Equals(actionType, "Click", StringComparison.Ordinal))
                        continue;
                    var target = (action as JObject)?["param"]?["target"] ?? node["target"];
                    result[property.Name] = target?.DeepClone();
                }
            }

            _cacheSignature = signature;
            _clickTargets = result;
            return result;
        }
    }
}
