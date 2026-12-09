using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MFAAvalonia.Services;
using Xunit;
namespace Markdown.Avalonia.Html.Tests;
public sealed class HonmaruProfileTests
{
    [Fact]
    public async Task 档案隔离与上下文恢复()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var registry = new HonmaruProfileRegistry(root);
            var profile = registry.Create("第二本丸");
            Assert.Equal("default", registry.SelectedId);
            Assert.True(registry.TryBindAccount(profile.Id, "123"));
            Assert.False(registry.TryBindAccount("default", "123"));
            Assert.False(registry.TryBindAccount(profile.Id, "456"));
            registry.BindInstance("test", profile.Id);
            Assert.Equal(profile.Id, registry.GetExplicitBoundHonmaruId("test"));
            Assert.Contains(profile.Id, registry.GetDraftPath("draft.json", "test"));
            Assert.Throws<ArgumentException>(() => registry.GetDataDirectory("../bad"));
            await Task.WhenAll(Task.Run(async () => { using var scope = registry.PushScope(profile.Id); await Task.Yield(); Assert.Equal(profile.Id, registry.CurrentId); }), Task.Run(() => Assert.Equal("default", registry.CurrentId)));
            try { using var scope = registry.PushScope(profile.Id); throw new Exception(); } catch { }
            Assert.Equal("default", registry.CurrentId);
            Assert.Equal(profile.Id, new HonmaruProfileRegistry(root).GetBoundHonmaruId("test"));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
    [Fact]
    public void 运行实例不能改绑且多个注册表不会互相覆盖()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var registry = new HonmaruProfileRegistry(root, _ => true);
            var profile = registry.Create("测试");
            Assert.Throws<InvalidOperationException>(() => registry.BindInstance("running", profile.Id));
            var second = new HonmaruProfileRegistry(root);
            registry.Rename(profile.Id, "改名");
            second.Create("另一个");
            var loaded = new HonmaruProfileRegistry(root);
            Assert.Equal(3, loaded.Profiles.Count);
            Assert.Equal("改名", loaded.Profiles[1].Name);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
    [Fact]
    public void 损坏索引禁止覆盖()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "honmaru"));
        var path = Path.Combine(root, "honmaru", "profiles.json");
        File.WriteAllText(path, "损坏内容");
        try { Assert.ThrowsAny<Exception>(() => new HonmaruProfileRegistry(root)); Assert.Equal("损坏内容", File.ReadAllText(path)); }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void 支持实例解绑账号解绑及删除本丸数据()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var registry = new HonmaruProfileRegistry(root);
            var profile = registry.Create("待删除");
            var profileDirectory = registry.GetDataDirectory(profile.Id);
            registry.BindInstance("test", profile.Id);
            Assert.True(registry.TryBindAccount(profile.Id, "123"));
            Directory.CreateDirectory(profileDirectory);
            File.WriteAllText(Path.Combine(profileDirectory, "data.json"), "{}");
            registry.UnbindInstance("test", profile.Id);
            Assert.Equal("default", registry.GetBoundHonmaruId("test"));
            Assert.Null(registry.GetExplicitBoundHonmaruId("test"));
            registry.BindInstance("test", profile.Id);
            registry.UnbindAccount(profile.Id);
            Assert.Null(new HonmaruProfileRegistry(root).Profiles.Single(value => value.Id == profile.Id).AccountUid);
            registry.Delete(profile.Id);
            Assert.DoesNotContain(new HonmaruProfileRegistry(root).Profiles, value => value.Id == profile.Id);
            Assert.False(Directory.Exists(profileDirectory));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void 默认本丸和运行期间的本丸不能删除()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var registry = new HonmaruProfileRegistry(root);
            var profile = registry.Create("运行中");
            registry.BindInstance("test", profile.Id);
            var runningRegistry = new HonmaruProfileRegistry(root, _ => true);
            Assert.Throws<InvalidOperationException>(() => runningRegistry.Delete(profile.Id));
            Assert.Throws<InvalidOperationException>(() => runningRegistry.Delete("default"));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
    [Fact]
    public void 非默认存储不迁移旧配置()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "config.json"), "{}");
        try
        {
            var first = new HonmaruDataStore(root, Path.Combine(root, "backup"), "other");
            Assert.True(first.EnsureMigrated());
            first.SaveWarehouseLastUpdatedAt("独立数据");
            Assert.False(File.Exists(Path.Combine(root, "honmaru", "manifest.json")));
            var second = new HonmaruDataStore(root, Path.Combine(root, "backup"));
            Assert.True(second.EnsureMigrated());
            Assert.Equal("", second.GetWarehouseLastUpdatedAt());
            Assert.Equal("独立数据", first.GetWarehouseLastUpdatedAt());
        }
        finally { Directory.Delete(root, true); }
    }
}
