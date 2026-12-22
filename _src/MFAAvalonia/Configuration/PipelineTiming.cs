using System;
using System.Collections.Generic;
using System.IO;
using MFAAvalonia.Helper;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MFAAvalonia.Configuration;

public sealed record PipelineTiming(
    [property: JsonProperty("pre_delay")] int? PreDelay = null,
    [property: JsonProperty("post_delay")] int? PostDelay = null,
    [property: JsonProperty("rate_limit")] int? RateLimit = null)
{
    public const int Maximum = 60000;
    public static readonly PipelineTiming Empty = new();
    private static volatile PipelineTiming _current = Load();
    public static PipelineTiming Current => _current;

    public static PipelineTiming ReadDefaults()
    {
        try
        {
            AppPaths.Initialize();
            var path = Path.Combine(AppPaths.ResourceDirectory, "base", "default_pipeline.json");
            return JObject.Parse(File.ReadAllText(path))["Default"]?.ToObject<PipelineTiming>() ?? Empty;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            LoggerHelper.Warning($"读取资源默认识别与操作时间失败：{ex.Message}");
            return Empty;
        }
    }

    private static PipelineTiming Load()
    {
        var json = GlobalConfiguration.GetValue(ConfigurationKeys.PipelineTiming);
        if (string.IsNullOrWhiteSpace(json))
            return Empty;

        try
        {
            var timing = JsonConvert.DeserializeObject<PipelineTiming>(json);
            return timing is { PreDelay: null or >= 0 and <= Maximum, PostDelay: null or >= 0 and <= Maximum,
                RateLimit: null or >= 0 and <= Maximum } ? timing : Empty;
        }
        catch (JsonException)
        {
            return Empty;
        }
    }

    public void Save()
    {
        if (this == Empty)
            GlobalConfiguration.RemoveValues([ConfigurationKeys.PipelineTiming]);
        else
            GlobalConfiguration.SetValue(ConfigurationKeys.PipelineTiming, JsonConvert.SerializeObject(this, new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore }));
        _current = this;
    }

    // 加载后框架已填充缺省值，必须从原始定义判断哪些字段由任务显式指定。
    public string? BuildOverride(IEnumerable<string> resources)
    {
        if (this == Empty)
            return null;

        var defaults = new JObject();
        if (PreDelay.HasValue) defaults["pre_delay"] = PreDelay.Value;
        if (PostDelay.HasValue) defaults["post_delay"] = PostDelay.Value;
        if (RateLimit.HasValue) defaults["rate_limit"] = RateLimit.Value;

        var result = new JObject();
        foreach (var path in resources)
        {
            var directory = Path.Combine(path, "pipeline");
            if (!Directory.Exists(directory)) continue;
            foreach (var file in Directory.EnumerateFiles(directory, "*.json", SearchOption.AllDirectories))
            {
                foreach (var entry in JObject.Parse(File.ReadAllText(file)).Properties())
                {
                    if (entry.Value is not JObject definition || entry.Name.StartsWith('$')) continue;
                    // 同名定义可能来自多个资源包，任意一处显式设置都要保留，包括零延迟。
                    var fields = (JObject)(result[entry.Name] ??= defaults.DeepClone());
                    foreach (var field in defaults.Properties())
                        if (definition.ContainsKey(field.Name)) fields.Remove(field.Name);
                }
            }
        }

        foreach (var entry in new List<JProperty>(result.Properties()))
            if (!entry.Value.HasValues) entry.Remove();
        return result.HasValues ? result.ToString(Formatting.None) : null;
    }
}
