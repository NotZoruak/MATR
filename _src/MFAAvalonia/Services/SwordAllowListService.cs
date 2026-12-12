using MFAAvalonia.Configuration;
using MFAAvalonia.Helper;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace MFAAvalonia.Services;

/// <summary>统一许可名单的默认值、旧名单恢复与实例持久化。</summary>
public static class SwordAllowListService
{
    private static readonly Lazy<List<string>> DefaultSwords = new(() =>
    {
        using var stream = typeof(SwordAllowListService).Assembly
            .GetManifestResourceStream("MFAAvalonia.SwordAllowListDefaults.json")
            ?? throw new InvalidOperationException("缺少默认刀剑许可名单");
        using var reader = new StreamReader(stream);
        return Normalize(JsonConvert.DeserializeObject<List<string>>(reader.ReadToEnd()));
    });

    /// <summary>名单缺失或为空时初始化；已存在的非空实例名单始终优先。</summary>
    public static List<string> GetOrInitialize(InstanceConfiguration configuration)
    {
        if (configuration.TryGetValue(ConfigurationKeys.AllowListSwords, out List<string>? saved)
            && Normalize(saved) is { Count: > 0 } names)
            return names;

        var defaults = DefaultSwords.Value.ToList();
        configuration.SetValue(ConfigurationKeys.AllowListSwords, defaults);
        LoggerHelper.Info($"[许可名单] 实例={configuration.InstanceId}，名单缺失或为空，已使用默认名单");
        return defaults;
    }

    /// <summary>在普通配置迁移前复制旧共享名单；保留来源和已有实例名单，写入失败可再次执行。</summary>
    public static void MigrateLegacyLists(string globalPath, string instancesDirectory, string backupDirectory)
    {
        Directory.CreateDirectory(instancesDirectory);
        var source = ReadNames(globalPath);
        if (source.Count == 0)
            source = ReadNames(Path.Combine(instancesDirectory, "default.json"));
        if (source.Count == 0)
            return;

        foreach (var path in Directory.EnumerateFiles(instancesDirectory, "*.json"))
        {
            var data = JObject.Parse(File.ReadAllText(path));
            // 空列表也是已保存的实例选择，由运行时按默认名单处理，不以旧名单覆盖。
            if (data.ContainsKey(ConfigurationKeys.AllowListSwords))
                continue;

            Directory.CreateDirectory(backupDirectory);
            var stamp = DateTime.UtcNow.ToString("yyyyMMddHHmmssfffffff");
            File.Copy(path, Path.Combine(backupDirectory, $"allow-list-{stamp}-{Path.GetFileName(path)}"));
            data[ConfigurationKeys.AllowListSwords] = JArray.FromObject(source);
            var temporary = path + ".allow-list.tmp";
            try
            {
                File.WriteAllText(temporary, data.ToString(Formatting.Indented));
                var written = ReadNames(temporary);
                if (!written.SequenceEqual(source))
                    throw new IOException("许可名单写入校验失败");
                File.Move(temporary, path, overwrite: true);
                if (!ReadNames(path).SequenceEqual(source))
                    throw new IOException("许可名单替换后校验失败");
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }
        }
    }

    private static List<string> ReadNames(string path)
    {
        if (!File.Exists(path))
            return [];
        var token = JObject.Parse(File.ReadAllText(path))[ConfigurationKeys.AllowListSwords];
        return token is JArray array ? Normalize(array.ToObject<List<string>>()) : [];
    }

    private static List<string> Normalize(IEnumerable<string>? names) =>
        names?.Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.Ordinal).ToList() ?? [];
}
