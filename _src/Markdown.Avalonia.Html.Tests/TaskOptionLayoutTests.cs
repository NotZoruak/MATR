using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using MFAAvalonia.Helper;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class TaskOptionLayoutTests
{
    [Fact]
    public async Task 短标签下拉框宽时同排窄时换行并可恢复()
    {
        await ExtensionUiTests.Session.Dispatch(() =>
        {
        var generator = new TaskOptionGenerator(null!, () => { });
        var label = new StackPanel();
        label.Children.Add(new TextBlock { Text = "选择部队", FontSize = 14 });
        var input = new ComboBox { MinWidth = 120 };
        var grid = new Grid();
        grid.Children.Add(label);
        grid.Children.Add(input);
        typeof(TaskOptionGenerator).GetMethod("AddResponsiveBehavior", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(generator, [grid, label, input, true, true]);

        void Arrange(double width)
        {
            grid.Measure(new Size(width, 300));
            grid.Arrange(new Rect(0, 0, width, 300));
        }

        Arrange(320);
        Assert.Equal(0, Grid.GetRow(input));
        Assert.Equal(1, Grid.GetColumn(input));
        Arrange(150);
        Assert.Equal(1, Grid.GetRow(input));
        Arrange(320);
        Assert.Equal(0, Grid.GetRow(input));
        Assert.Equal(1, Grid.GetColumn(input));
        }, CancellationToken.None);
    }
}
