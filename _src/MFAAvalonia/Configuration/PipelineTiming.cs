using System;
using System.IO;
using System.Text;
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
    // 资源包内 default_pipeline.json 的初始值；重启写入覆盖后仍以这里作为“恢复默认”的基线。
    private static readonly PipelineTiming PackagedDefaults = new(100, 100, 500);
    private static volatile PipelineTiming _current = Load();
    public static PipelineTiming Current => _current;
    public static PipelineTiming Defaults => PackagedDefaults;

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

    /// <summary>
    /// 仅在应用启动、MaaFramework 加载资源前调用。把用户保存在全局配置中的覆盖值
    /// 写入实际资源目录的 default_pipeline.json；运行中修改设置不会触发本方法。
    /// </summary>
    public void ApplyToDefaultPipeline()
    {
        try
        {
            AppPaths.Initialize();
            var path = Path.Combine(AppPaths.ResourceDirectory, "base", "default_pipeline.json");
            if (!File.Exists(path))
            {
                LoggerHelper.Warning($"未找到默认时间配置：{path}");
                return;
            }

            var root = JObject.Parse(File.ReadAllText(path));
            if (root["Default"] is not JObject defaults)
            {
                defaults = new JObject();
                root["Default"] = defaults;
            }

            // 没有用户覆盖时恢复资源包的初始值，避免把上次写入的值当成默认值。
            if ((PreDelay ?? PackagedDefaults.PreDelay) is int preDelay)
                defaults["pre_delay"] = preDelay;
            if ((PostDelay ?? PackagedDefaults.PostDelay) is int postDelay)
                defaults["post_delay"] = postDelay;
            if ((RateLimit ?? PackagedDefaults.RateLimit) is int rateLimit)
                defaults["rate_limit"] = rateLimit;

            var tempPath = path + ".tmp";
            try
            {
                File.WriteAllText(tempPath, root.ToString(Formatting.Indented) + Environment.NewLine, new UTF8Encoding(false));
                File.Move(tempPath, path, true);
            }
            finally
            {
                if (File.Exists(tempPath))
                    File.Delete(tempPath);
            }
            LoggerHelper.Info($"默认时间配置已应用：pre_delay={defaults["pre_delay"]}, post_delay={defaults["post_delay"]}, rate_limit={defaults["rate_limit"]}");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            LoggerHelper.Warning($"写入默认时间配置失败，将沿用资源文件中的现值：{exception.Message}");
        }
    }
}
