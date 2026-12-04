using System;
using System.IO;
using MFAAvalonia.Services;
using Xunit;
namespace Markdown.Avalonia.Html.Tests;
public sealed class HonmaruCollectionTests
{
    [Fact]
    public void 插件读取期间禁止改绑且释放后允许改绑()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var instance = Guid.NewGuid().ToString("N");
        try
        {
            var registry = new HonmaruProfileRegistry(root, HonmaruCollectionLeaseService.IsInstanceBusy);
            var profile = registry.Create("另一本丸");
            using (var lease = HonmaruCollectionLeaseService.TryAcquireInstance(instance))
            {
                Assert.NotNull(lease);
                Assert.Null(HonmaruCollectionLeaseService.TryAcquireInstance(instance));
                Assert.Throws<InvalidOperationException>(() => registry.BindInstance(instance, profile.Id));
                Assert.Equal("default", registry.GetBoundHonmaruId(instance));
            }
            registry.BindInstance(instance, profile.Id);
            Assert.Equal(profile.Id, registry.GetBoundHonmaruId(instance));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void 同本丸同类互斥且释放幂等()
    {
        var id = Guid.NewGuid().ToString("N");
        var first = HonmaruCollectionLeaseService.TryAcquire(id, "warehouse");
        Assert.NotNull(first);
        Assert.Null(HonmaruCollectionLeaseService.TryAcquire(id, "warehouse"));
        using var sword = HonmaruCollectionLeaseService.TryAcquire(id, "swordbook");
        using var other = HonmaruCollectionLeaseService.TryAcquire(id + "2", "warehouse");
        Assert.NotNull(sword);
        Assert.NotNull(other);
        first!.Dispose();
        using var next = HonmaruCollectionLeaseService.TryAcquire(id, "warehouse");
        Assert.NotNull(next);
        first.Dispose();
        Assert.Null(HonmaruCollectionLeaseService.TryAcquire(id, "warehouse"));
    }
    [Fact]
    public void 草稿固定到绑定本丸与实例()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            var registry = new HonmaruProfileRegistry(root);
            var profile = registry.Create("采集本丸");
            registry.BindInstance("scan", profile.Id);
            var path = registry.GetDraftPath("warehouse_scan.json", "scan");
            registry.Select(profile.Id);
            Assert.Equal(path, registry.GetDraftPath("warehouse_scan.json", "scan"));
            registry.BindInstance("other", profile.Id);
            Assert.NotEqual(path, registry.GetDraftPath("warehouse_scan.json", "other"));
            registry.Select("default");
            Assert.Equal(path, registry.GetDraftPath("warehouse_scan.json", "scan"));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
