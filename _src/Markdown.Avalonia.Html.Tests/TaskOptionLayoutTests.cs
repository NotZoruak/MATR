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
    public async Task 多选组应占满宽度并在宽窄切换时调整列数()
    {
        await ExtensionUiTests.Session.Dispatch(() =>
        {
            // 仅为运行状态绑定提供内存对象，不启动应用服务或读取用户配置。
            var cache = (System.Collections.Concurrent.ConcurrentDictionary<System.Type, System.Lazy<object>>)typeof(Instances)
                .GetField("ServiceCache", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            var rootType = typeof(MFAAvalonia.ViewModels.Windows.RootViewModel);
            cache.TryGetValue(rootType, out var savedRoot);
            cache[rootType] = new System.Lazy<object>(() => System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(rootType));
            var property = typeof(MFAAvalonia.Extensions.MaaFW.MaaProcessor).GetProperty("Interface")!;
            var original = property.GetValue(null);
            try
            {
                var definition = new MFAAvalonia.Extensions.MaaFW.MaaInterface.MaaInterfaceOption
                {
                    Type = "checkbox", Label = "刀剑筛选",
                    Cases = System.Linq.Enumerable.ToList(System.Linq.Enumerable.Select(
                        new[] { "短刀", "胁差", "打刀", "太刀", "大太刀", "枪", "薙刀", "剑", "初", "极", "喜爱", "未装备", "刀装装备", "马装备", "御守装备", "宝物装备" },
                        name => new MFAAvalonia.Extensions.MaaFW.MaaInterface.MaaInterfaceOptionCase { Name = name }))
                };
                property.SetValue(null, new MFAAvalonia.Extensions.MaaFW.MaaInterface
                {
                    Option = new() { ["筛选"] = definition }
                });
                var panel = new StackPanel();
                var generator = new TaskOptionGenerator(null!, () => { });
                typeof(TaskOptionGenerator).GetMethod("AddOptionsWithCheckboxGrid", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(generator, [panel, null, new System.Collections.Generic.List<MFAAvalonia.Extensions.MaaFW.MaaInterface.MaaInterfaceSelectOption> { new() { Name = "筛选" } }, true]);
                var window = new Window { Content = panel, Width = 400, Height = 1000 };
                window.Show();
                void Arrange(double width)
                {
                    window.Width = width;
                    for (var i = 0; i < 3; i++)
                    {
                        panel.Measure(new Size(width, 1000));
                        panel.Arrange(new Rect(0, 0, width, 1000));
                        global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    }
                }
                var group = Assert.IsType<StackPanel>(panel.Children[0]);
                var cases = Assert.IsType<global::Avalonia.Controls.Primitives.UniformGrid>(group.Children[1]);
                Arrange(300);
                Assert.True(cases.Columns >= 3, $"实际列数：{cases.Columns}，宽度：{cases.Bounds.Width}");
                Assert.True(cases.Children[1].Bounds.X > cases.Children[0].Bounds.X,
                    $"第一项：{cases.Children[0].Bounds}，第二项：{cases.Children[1].Bounds}");
                Arrange(100);
                Assert.Equal(1, cases.Columns);
                Arrange(300);
                Assert.True(cases.Columns >= 3, $"实际列数：{cases.Columns}，宽度：{cases.Bounds.Width}");
                window.Close();
            }
            finally
            {
                property.SetValue(null, original);
                if (savedRoot != null) cache[rootType] = savedRoot;
                else cache.TryRemove(rootType, out _);
            }
        }, CancellationToken.None);
    }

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
