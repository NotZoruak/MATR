using System;
using System.IO;
using System.Linq;
using MFAAvalonia.Services;
using Newtonsoft.Json.Linq;
using Xunit;
using MATR.GameLogReader;
using MATR.GameLogReaderSdk;

namespace Markdown.Avalonia.Html.Tests;

public class GameOverviewDataStoreTests
{
    [Fact]
    public void 未打开页面时去重保存并在游戏重启后保留历史()
    {
        var root = Directory.CreateTempSubdirectory("MATR-history-");
        try
        {
            var store = new GameOverviewDataStore(root.FullName);
            var history = new HarvestHistoryStore(Path.Combine(root.FullName, "honmaru", "default", "harvest"), "1");
            var snapshot = new GameOverviewSnapshot { Account = "1" };
            snapshot.HarvestRecords.Add(new("资源", "resource", "2026-12-15 22:12:38", "冷却材", 65, null, null, null, "资源点"));
            snapshot.DutyRecords.Add(new("结算", "2026-12-15 22:12:38", "耕作", "1", "2", 1, 1, true, false, new JObject()));
            store.Save(snapshot);
            store.Save(snapshot);
            var next = new GameOverviewSnapshot { Account = "1" };
            next.HarvestRecords.Add(new("掉落", "sword", "2026-12-16 10:42:27", "刀剑", 1, "2", null, null, "战斗"));
            store.Save(next);
            Assert.Single(store.LoadLatest()!.Snapshot.HarvestRecords);
            Assert.Equal(2, history.LoadHarvest().Count);
            Assert.Single(history.LoadDuties());
            history.Clear("sword");
            Assert.Equal(65, Assert.Single(history.LoadHarvest()).Amount);
            var path = Directory.GetFiles(Path.Combine(root.FullName, "honmaru", "default", "harvest"), "harvest-*.json").Single();
            File.WriteAllText(path, "{");
            Assert.ThrowsAny<Newtonsoft.Json.JsonException>(() => store.Save(next));
            Assert.Equal("{", File.ReadAllText(path));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void 收获暂停只影响指定本丸且不影响快照()
    {
        var root = Directory.CreateTempSubdirectory("MATR-paused-");
        try
        {
            var settings = new HonmaruUiSettings(root.FullName);
            settings.Write("PausedPages:second", new[] { "harvest" });
            var snapshot = new GameOverviewSnapshot { Account = "1" };
            snapshot.HarvestRecords.Add(new("奖励", "resource", "2026-12-16 10:16:07", "委托符", 1, null, null, null, "资源点"));
            var store = new GameOverviewDataStore(root.FullName, "second");
            store.Save(snapshot);
            new GameOverviewDataStore(root.FullName).Save(snapshot);
            HarvestHistoryStore History(string id, string account) => new(Path.Combine(root.FullName, "honmaru", id, "harvest"), account);
            Assert.Single(store.LoadLatest()!.Snapshot.HarvestRecords);
            Assert.Empty(History("second", "1").LoadHarvest());
            Assert.Single(History("default", "1").LoadHarvest());
            Assert.Empty(History("default", "2").LoadHarvest());
            settings.Write("PausedPages:second", Array.Empty<string>());
            store.Save(snapshot);
            Assert.Single(History("second", "1").LoadHarvest());
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void 快照在本丸目录按账号隔离并保留字段时间()
    {
        var root = Path.Combine(Path.GetTempPath(), "MATR-overview-store-" + Guid.NewGuid().ToString("N"));
        var store = new GameOverviewDataStore(root);
        var first = new GameOverviewSnapshot { Account = "1" };
        first.Values["Charcoal"] = new("100", "2026-11-17 10:00:00");
        store.Save(first);
        store.Save(first);
        store.Save(new() { Account = "2" });
        first.Values["Charcoal"] = new("200", "2026-11-17 11:00:00");
        first.WorkItems["Forge"] = [new("锻冶所 1", "2026-11-17 12:00:00")];
        first.DutyMembers["horse"] = ["166", "168"];
        first.HasFullSwordPool = true;
        first.HeldSwords["11"] = JObject.Parse("{\"sword_id\":3,\"level\":99}");
        first.Teams["2"] = new("2", "2026-11-17 10:00:00");
        store.Save(first);
        var restored = store.LoadLatest();
        Assert.NotNull(restored);
        Assert.Equal("1", restored.Snapshot.Account);
        Assert.Equal("200", restored.Snapshot.Values["Charcoal"].Text);
        Assert.Equal("2026-11-17 11:00:00", restored.Snapshot.Values["Charcoal"].ObservedAt);
        Assert.Single(restored.Snapshot.WorkItems["Forge"]);
        Assert.True(restored.Snapshot.HasFullSwordPool);
        Assert.Equal("99", restored.Snapshot.HeldSwords["11"]["level"]?.ToString());
        Assert.Equal(new[] { "166", "168" }, restored.Snapshot.DutyMembers["horse"]);
        Assert.True(restored.CollectedAt <= DateTimeOffset.Now);
        Assert.True(GameOverviewWorkStatus.FormatExpedition(restored.Snapshot.Teams["2"], "远征中，2-1",
            new DateTimeOffset(2026, 11, 17, 11, 0, 0, TimeSpan.FromHours(8))).Completed);
        var directory = Path.Combine(root, "honmaru", "default", "snapshots");
        var files = Directory.GetFiles(directory, "*.json", SearchOption.AllDirectories);
        Assert.Equal(2, files.Length);
        Assert.Empty(Directory.GetDirectories(directory));
        var document = files.Select(path => JObject.Parse(File.ReadAllText(path)))
            .First(x => x["Snapshot"]?["Values"]?["Charcoal"] != null);
        Assert.Equal("2026-11-17 11:00:00", document["Snapshot"]?["Values"]?["Charcoal"]?["ObservedAt"]?.ToString());
        Assert.Empty(Directory.GetFiles(directory, "*.tmp", SearchOption.AllDirectories));
        foreach (var file in files) File.Delete(file);
        Directory.Delete(directory);
        Directory.Delete(Path.Combine(root, "honmaru", "default"));
        Directory.Delete(Path.Combine(root, "honmaru"));
        Directory.Delete(root);
    }
    [Fact]
    public void 不同本丸仅加载自己的快照()
    {
        var root = Path.Combine(Path.GetTempPath(), "MATR-profile-snapshots-" + Guid.NewGuid().ToString("N"));
        try
        {
            var first = new GameOverviewDataStore(root, "first");
            var second = new GameOverviewDataStore(root, "second");
            first.Save(new() { Account = "100" });
            Assert.Null(second.LoadLatest());
            second.Save(new() { Account = "200" });
            Assert.Equal("100", first.LoadLatest()!.Snapshot.Account);
            Assert.Equal("200", second.LoadLatest()!.Snapshot.Account);
            Assert.Null(new GameOverviewDataStore(root).LoadLatest());
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData("../other")]
    [InlineData("..")]
    [InlineData("a/b")]
    public void 快照目录拒绝越界标识(string id)
    {
        var store = new GameOverviewDataStore(Path.GetTempPath(), id);
        Assert.Throws<ArgumentException>(() => store.LoadLatest());
    }
}
