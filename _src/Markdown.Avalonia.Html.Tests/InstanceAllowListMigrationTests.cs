using MFAAvalonia.Configuration;
using MFAAvalonia.Helper;
using MFAAvalonia.Services;
using MFAAvalonia.Extensions.MaaFW;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

[Collection("实例配置迁移")]
public sealed class InstanceAllowListMigrationTests
{
    [Fact]
    public void TryGetValue将旧全局名单迁入实例且保留来源()
    {
        var configDirectory = Path.Combine(Path.GetTempPath(), $"MATR-allowlist-{Guid.NewGuid():N}");
        Directory.CreateDirectory(configDirectory);
        var configDirectoryField = typeof(AppPaths).GetField("_configDirectory", BindingFlags.Static | BindingFlags.NonPublic)!;
        var previousConfigDirectory = (string)configDirectoryField.GetValue(null)!;
        var previousGlobalConfiguration = ConfigurationManager.Current;

        try
        {
            configDirectoryField.SetValue(null, configDirectory);
            ConfigurationManager.Current = new MFAConfiguration(
                "Default",
                "config",
                new Dictionary<string, object>
                {
                    [ConfigurationKeys.AllowListSwords] = new List<string> { "乱藤四郎", "加州清光" },
                });

            var instance = new InstanceConfiguration("migration-test");
            var manager = (MaaProcessorManager)RuntimeHelpers.GetUninitializedObject(typeof(MaaProcessorManager));
            typeof(MaaProcessorManager).GetMethod("MigratePlainKeysToDefaultInstance", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(manager, [Path.Combine(configDirectory, "instances")]);
            Assert.True(ConfigurationManager.Current.ContainsKey(ConfigurationKeys.AllowListSwords));
            Assert.False(File.Exists(Path.Combine(configDirectory, "instances", "default.json")));
            Assert.True(instance.TryGetValue(ConfigurationKeys.AllowListSwords, out List<string>? migrated));
            Assert.Equal(new[] { "乱藤四郎", "加州清光" }, migrated);

            var instancePath = Path.Combine(configDirectory, "instances", "migration-test.json");
            using var instanceDocument = JsonDocument.Parse(File.ReadAllText(instancePath));
            var savedNames = instanceDocument.RootElement.GetProperty(ConfigurationKeys.AllowListSwords)
                .EnumerateArray().Select(item => item.GetString()).ToArray();
            Assert.Equal(new[] { "乱藤四郎", "加州清光" }, savedNames);
            Assert.True(ConfigurationManager.Current.ContainsKey(ConfigurationKeys.AllowListSwords));

            instance.SetValue(ConfigurationKeys.AllowListSwords, new List<string>());
            var defaults = SwordAllowListService.GetOrInitialize(instance);
            Assert.Equal(16, defaults.Count);
            Assert.Contains("乱藤四郎", defaults);
            var reloaded = new InstanceConfiguration("migration-test");
            Assert.True(reloaded.TryGetValue(ConfigurationKeys.AllowListSwords, out List<string>? persisted));
            Assert.Equal(defaults, persisted);

            instance.SetValue(ConfigurationKeys.AllowListSwords, new List<string> { "今剑" });
            Assert.Equal(new[] { "今剑" }, SwordAllowListService.GetOrInitialize(instance));
        }
        finally
        {
            ConfigurationManager.Current = previousGlobalConfiguration;
            configDirectoryField.SetValue(null, previousConfigDirectory);
            Directory.Delete(configDirectory, recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void 启动迁移恢复全局或默认实例名单且不覆盖实例选择(bool fromDefault)
    {
        var directory = Path.Combine(Path.GetTempPath(), $"MATR-migration-{Guid.NewGuid():N}");
        var instances = Path.Combine(directory, "instances");
        Directory.CreateDirectory(instances);
        try
        {
            var global = Path.Combine(directory, "config.json");
            var original = "{\"AllowListSwords\":[\"乱藤四郎\",\"乱藤四郎\",\"今剑\"]}";
            File.WriteAllText(global, fromDefault ? "{}" : original);
            if (fromDefault)
                File.WriteAllText(Path.Combine(instances, "default.json"), original);
            var target = Path.Combine(instances, "account.json");
            File.WriteAllText(target, "{\"InstanceName\":\"大号\"}");
            var existing = Path.Combine(instances, "existing.json");
            File.WriteAllText(existing, "{\"AllowListSwords\":[\"加州清光\"]}");
            var empty = Path.Combine(instances, "empty.json");
            File.WriteAllText(empty, "{\"AllowListSwords\":[]}");
            var backup = Path.Combine(directory, "backup");

            // 备份目录无法创建时，原文件与旧名单必须保持完整；修复条件后可重试。
            File.WriteAllText(backup, "阻止创建目录");
            Assert.ThrowsAny<IOException>(() => SwordAllowListService.MigrateLegacyLists(global, instances, backup));
            Assert.Equal("{\"InstanceName\":\"大号\"}", File.ReadAllText(target));
            Assert.Equal(fromDefault ? "{}" : original, File.ReadAllText(global));
            File.Delete(backup);
            SwordAllowListService.MigrateLegacyLists(global, instances, backup);
            var migrated = JObject.Parse(File.ReadAllText(target));
            Assert.Equal("大号", (string?)migrated["InstanceName"]);
            Assert.Equal(new[] { "乱藤四郎", "今剑" }, migrated["AllowListSwords"]!.ToObject<string[]>());
            Assert.Equal(new[] { "加州清光" }, JObject.Parse(File.ReadAllText(existing))["AllowListSwords"]!.ToObject<string[]>());
            Assert.Empty(JObject.Parse(File.ReadAllText(empty))["AllowListSwords"]!);
            Assert.Equal(fromDefault ? "{}" : original, File.ReadAllText(global));
            Assert.Single(Directory.GetFiles(backup));
            SwordAllowListService.MigrateLegacyLists(global, instances, backup);
            Assert.Single(Directory.GetFiles(backup));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}

[CollectionDefinition("实例配置迁移", DisableParallelization = true)]
public sealed class InstanceConfigurationMigrationCollection
{
}
