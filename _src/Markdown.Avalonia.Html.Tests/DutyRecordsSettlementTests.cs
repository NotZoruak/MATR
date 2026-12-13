using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using MFAAvalonia.Services;
using MFAAvalonia.Views.Pages;
using Newtonsoft.Json.Linq;
using Xunit;
using MATR.GameLogReader;
using MATR.GameLogReaderSdk;

namespace Markdown.Avalonia.Html.Tests;

public sealed class DutyRecordsSettlementTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task 内番显示最大时应视为增长且不依赖成功标志(bool success)
    {
        await ExtensionUiTests.Session.Dispatch(() =>
        {
            var directory = Path.Combine(Path.GetTempPath(), "MATR-duty-max-" + Guid.NewGuid().ToString("N"));
            try
            {
                var data = new JObject { ["def_up"] = 0, ["mobile_up"] = 37 };
                var record = new GameOverviewDutyRecord("maximum", "2026-12-10 09:44:38", "饲马", "71002005", "121", 2, 0, success, true, data);
                var view = new DutyRecordsView(directory);
                view.AddRecords("测试账号", [record]);
                var grid = view.FindControl<Grid>("GroupsPanel")!.Children.OfType<DataGrid>().Single();
                var row = Assert.Single(grid.ItemsSource!.Cast<object>());
                var first = row.GetType().GetProperty("First")!.GetValue(row)!;

                Assert.Equal("防御MAX（38/38）", first.GetType().GetProperty("Text")!.GetValue(first));
                Assert.Equal(true, first.GetType().GetProperty("Increased")!.GetValue(first));
            }
            finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task 内番实际增长后达到最大值时保留加一与MAX()
    {
        await ExtensionUiTests.Session.Dispatch(() =>
        {
            var directory = Path.Combine(Path.GetTempPath(), "MATR-duty-grow-max-" + Guid.NewGuid().ToString("N"));
            try
            {
                var data = new JObject { ["def_up"] = 0, ["mobile_up"] = 37 };
                var record = new GameOverviewDutyRecord("growth-maximum", "2026-12-10 09:44:38", "饲马", "71002005", "121", 2, 1, true, true, data);
                var view = new DutyRecordsView(directory);
                view.AddRecords("测试账号", [record]);
                var grid = view.FindControl<Grid>("GroupsPanel")!.Children.OfType<DataGrid>().Single();
                var row = Assert.Single(grid.ItemsSource!.Cast<object>());
                var first = row.GetType().GetProperty("First")!.GetValue(row)!;

                Assert.Equal("防御+1（38/38）", first.GetType().GetProperty("Text")!.GetValue(first));
                Assert.Equal(true, first.GetType().GetProperty("Increased")!.GetValue(first));
            }
            finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task 内番满值增长不应计入未增长统计()
    {
        await ExtensionUiTests.Session.Dispatch(() =>
        {
            var directory = Path.Combine(Path.GetTempPath(), "MATR-duty-max-summary-" + Guid.NewGuid().ToString("N"));
            try
            {
                var data = new JObject { ["def_up"] = 0, ["mobile_up"] = 37 };
                var record = new GameOverviewDutyRecord("maximum", "2026-12-10 09:44:38", "饲马", "71002005", "121", 2, 0, true, true, data);
                var view = new DutyRecordsView(directory);
                view.AddRecords("测试账号", [record]);

                Assert.Equal(0, view.CreateSummary().NoGrowthCount);
            }
            finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
        }, CancellationToken.None);
    }

    [Fact]
    public async Task 内番两列分别显示变化符号与提升比例且映射六种结算类型()
    {
        await ExtensionUiTests.Session.Dispatch(() =>
        {
            var directory = Path.Combine(Path.GetTempPath(), "MATR-duty-results-" + Guid.NewGuid().ToString("N"));
            try
            {
                var catalog = HeldSwordTableData.LoadCatalog();
                var sword = (JObject)catalog["swords"]!["3"]!;
                var hpTotal = sword.Value<int>("hp_up");
                var scoutTotal = sword.Value<int>("scout_up");
                var view = new DutyRecordsView(directory);
                var data = new JObject { ["hp_up"] = hpTotal - 3, ["scout_up"] = scoutTotal - 1 };
                var record = new GameOverviewDutyRecord("test", "2026-11-23 15:59:57", "耕作", "1", "3", 4, 1, true, false, data);
                view.AddRecords("测试账号", [record]);
                var grid = view.FindControl<Grid>("GroupsPanel")!.Children.OfType<DataGrid>().Single();
                Assert.Contains(grid.Columns, column => Equals(column.Header, "结算结果 1"));
                Assert.Contains(grid.Columns, column => Equals(column.Header, "结算结果 2"));
                var row = Assert.Single(grid.ItemsSource!.Cast<object>());
                var first = row.GetType().GetProperty("First")!.GetValue(row)!;
                var second = row.GetType().GetProperty("Second")!.GetValue(row)!;
                Assert.Equal($"生存+1（3/{hpTotal}）", first.GetType().GetProperty("Text")!.GetValue(first));
                Assert.Equal(true, first.GetType().GetProperty("Increased")!.GetValue(first));
                Assert.Equal(false, second.GetType().GetProperty("Increased")!.GetValue(second));
                Assert.Equal($"侦察-（1/{scoutTotal}）", second.GetType().GetProperty("Text")!.GetValue(second));
                var names = new[] { "机动", "防御", "侦察", "生存", "打击", "冲力" };
                for (var type = 1; type <= 6; type++)
                {
                    view.ClearRecords();
                    var duty = type <= 2 ? "饲马" : type <= 4 ? "耕作" : "切磋";
                    view.AddRecords("测试账号", [record with { DutyType = duty, UpType = type }]);
                    Assert.Equal(1, view.CreateSummary().Gains[duty + " · " + names[type - 1]]);
                }
            }
            finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
        }, CancellationToken.None);
    }
}
