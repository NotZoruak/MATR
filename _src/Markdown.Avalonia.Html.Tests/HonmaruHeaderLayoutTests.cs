using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MFAAvalonia.Services;
using MFAAvalonia.ViewModels.Pages;
using MFAAvalonia.Views.Pages;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class HonmaruHeaderLayoutTests
{
    [Theory]
    [InlineData(900)]
    [InlineData(1280)]
    public async Task 页签相对整条标题居中且窄窗口不与本丸选择重叠(int width)
    {
        await ExtensionUiTests.Session.Dispatch(() =>
        {
            var header = new HonmaruHeaderView { VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Top, DataContext = new HonmaruViewModel() };
            header.Selector.ItemsSource = new[] { new HonmaruProfile("default", "默认本丸") };
            header.Selector.SelectedIndex = 0;
            var window = new Window { Width = width, Height = 180, Content = header };
            try
            {
                window.Show();
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                Assert.InRange(header.Selector.Bounds.Width, 120, 140);
                Assert.InRange(header.Selector.Bounds.Height, 45, 50);
                Assert.InRange(header.Manage.Bounds.Height, 30, 34);
                var items = header.GetVisualDescendants().OfType<TabItem>().ToList();
                Assert.All(items, item => Assert.Equal(20, Assert.IsType<TextBlock>(item.Header).FontSize));
                var tabBounds = items.Select(item => item.TranslatePoint(new Point(0, 0), header)!.Value.X)
                    .Zip(items.Select(item => item.Bounds.Width), (x, itemWidth) => (Left: x, Right: x + itemWidth))
                    .ToArray();
                var tabsCenter = (tabBounds.Min(bounds => bounds.Left) + tabBounds.Max(bounds => bounds.Right)) / 2;
                Assert.InRange(System.Math.Abs(tabsCenter - header.Bounds.Width / 2), 0, 12);
                var controls = header.Controls.TranslatePoint(new Point(0, 0), header)!.Value;
                if (Grid.GetRow(header.Tabs) == 1)
                    Assert.True(header.Controls.Bounds.Bottom <= header.Tabs.Bounds.Top);
                else
                {
                    var firstTabLeft = tabBounds.Min(bounds => bounds.Left);
                    Assert.True(firstTabLeft >= controls.X + header.Controls.Bounds.Width);
                }
            }
            finally { window.Close(); }
        }, TestContext.Current.CancellationToken);
    }
}
