using System;
using System.Linq;
using System.Runtime.CompilerServices;
using MFAAvalonia.Extensions.MaaFW;
using MFAAvalonia.Helper.ValueType;
using MFAAvalonia.ViewModels.Pages;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using MFAAvalonia.Helper;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class TaskOptionLayoutTests
{
    private static async Task WithOptions(System.Action<System.Action<MaaInterface>> run)
    {
        await ExtensionUiTests.Session.Dispatch(() =>
        {
            // 仅为运行状态绑定提供内存对象，不启动应用服务或读取用户配置。
            var cache = (System.Collections.Concurrent.ConcurrentDictionary<System.Type, System.Lazy<object>>)typeof(Instances)
                .GetField("ServiceCache", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            var rootType = typeof(MFAAvalonia.ViewModels.Windows.RootViewModel);
            cache.TryGetValue(rootType, out var savedRoot);
            cache[rootType] = new System.Lazy<object>(() => System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(rootType));
            // 队列测试可能已经创建实例管理器。只注入布局所需的选项，不触发应用级页签刷新。
            var field = typeof(MaaProcessor).GetField("<Interface>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic)!;
            var original = field.GetValue(null);
            try
            {
                run(definition =>
                {
                    foreach (var pair in definition.Option!) pair.Value.Name = pair.Key;
                    field.SetValue(null, definition);
                });
            }
            finally
            {
                field.SetValue(null, original);
                if (savedRoot != null) cache[rootType] = savedRoot;
                else cache.TryRemove(rootType, out _);
            }
        }, CancellationToken.None);
    }

    [Fact]
    public Task 刀装补充方式切换时内联显示对应开关()
    {
        return WithOptions(setOptions =>
        {
            var definition = CurrentActivityTests.LoadDefinition();
            setOptions(definition);
            var method = new MaaInterface.MaaInterfaceSelectOption { Name = "S_刀装补充方式" };
            TaskLoader.SetDefaultOptionValue(definition, method);
            var source = (DragItemViewModel)RuntimeHelpers.GetUninitializedObject(typeof(DragItemViewModel));
            var generator = new TaskOptionGenerator(null!, () => { });
            var panel = new StackPanel();
            typeof(TaskOptionGenerator).GetMethod("AddSubOption", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(generator, [panel, method, source, false]);
            var selector = Assert.Single(panel.GetLogicalDescendants().OfType<ComboBox>());
            ToggleSwitch[] Switches() => panel.GetLogicalDescendants().OfType<ToggleSwitch>().ToArray();
            var fallback = Assert.Single(Switches());
            Assert.Equal("S_记录不足时自动装备刀装", fallback.Tag);
            Assert.False(fallback.IsChecked);
            fallback.IsChecked = true;
            var ranged = Assert.Single(Switches(), item => item.Tag as string == "S_使用远程刀装");
            ranged.IsChecked = true;
            selector.SelectedIndex = 1;
            var direct = Assert.Single(Switches());
            Assert.Equal("S_使用远程刀装", direct.Tag);
            Assert.False(direct.IsChecked);
            selector.SelectedIndex = 0;
            Assert.Equal(2, Switches().Length);
            Assert.All(Switches(), item => Assert.True(item.IsChecked));
        });
    }

    [Fact]
    public Task 内嵌单输入项应与标签保持同一行()
    {
        return WithOptions(setOptions =>
        {
            var definition = CurrentActivityTests.LoadDefinition();
            setOptions(definition);
            var source = (DragItemViewModel)RuntimeHelpers.GetUninitializedObject(typeof(DragItemViewModel));
            var generator = new TaskOptionGenerator(null!, () => { });

            foreach (var name in new[] { "S_资源下限", "S_最多制作次数" })
            {
                var option = new MaaInterface.MaaInterfaceSelectOption { Name = name };
                TaskLoader.SetDefaultOptionValue(definition, option);
                var panel = new StackPanel();
                typeof(TaskOptionGenerator).GetMethod("AddSubOption", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(generator, [panel, option, source, true]);

                var container = Assert.IsType<StackPanel>(Assert.Single(panel.Children));
                Assert.Single(container.Children.OfType<Grid>());
                Assert.Single(panel.GetLogicalDescendants().OfType<TextBox>());
            }
        });
    }

    [Fact]
    public Task 活动切换时专属项和通用项平铺在同一面板()
    {
        return WithOptions(setOptions =>
        {
            var definition = CurrentActivityTests.LoadDefinition();
            setOptions(definition);
            var task = definition.Task!.Single(t => t.Entry == "Activity").Clone();
            foreach (var option in task.Option!) TaskLoader.SetDefaultOptionValue(definition, option);
            var source = (DragItemViewModel)RuntimeHelpers.GetUninitializedObject(typeof(DragItemViewModel));
            typeof(DragItemViewModel).GetField("_interfaceItem", BindingFlags.NonPublic | BindingFlags.Instance)!
                .SetValue(source, task);
            var model = (TaskQueueViewModel)RuntimeHelpers.GetUninitializedObject(typeof(TaskQueueViewModel));
            var generator = new TaskOptionGenerator(model, () => { });
            var panel = new StackPanel();
            typeof(TaskOptionGenerator).GetMethod("AddTaskOptions", BindingFlags.Instance | BindingFlags.NonPublic)!
                .Invoke(generator, [panel, source, task]);
            Assert.Equal(2, panel.Children.Count);
            var automatic = Assert.IsType<StackPanel>(panel.Children[0]);
            var toggle = Assert.Single(automatic.GetLogicalDescendants().OfType<ToggleSwitch>());
            Assert.Contains("下方选择仅用于编辑", definition.Option![ActivityTaskResolver.AutomaticOption].Description);
            foreach (var enabled in new[] { true, false, true })
            {
                toggle.IsChecked = enabled;
                Assert.Empty(automatic.Children.OfType<TextBlock>());
            }
            var wrapper = Assert.IsType<StackPanel>(panel.Children[1]);
            var selector = Assert.Single(Assert.IsType<Grid>(wrapper.Children[0]).Children.OfType<ComboBox>());
            var fields = Assert.IsType<StackPanel>(wrapper.Children[1]);
            Assert.Equal(2, wrapper.Children.Count);
            foreach (var activity in selector.Items.OfType<MaaInterface.MaaInterfaceOptionCase>())
            {
                selector.SelectedItem = activity;
                Assert.NotNull(activity.Option);
                var names = activity.Option.Concat(task.Option!.Where(ActivityTaskResolver.IsActivitySetting)
                    .Select(o => o.Name!)).ToList();
                var dropdowns = names.Where(n => !definition.Option![n].IsCheckbox && !definition.Option[n].IsSwitch).ToList();
                var goals = names.Where(n => definition.Option![n].Label == "达到目标PT后跳过任务").ToList();
                var switches = names.Where(n => definition.Option![n].IsSwitch).Except(goals).ToList();
                if (goals.Count > 0)
                {
                    var firstSwitch = Assert.Single(fields.Children[0].GetLogicalDescendants().OfType<ToggleSwitch>());
                    Assert.Equal(Assert.Single(goals), firstSwitch.Tag);
                }
                var checkboxes = names.Where(n => definition.Option![n].IsCheckbox).ToList();
                var expected = goals.Concat(dropdowns).Concat(switches).Concat(checkboxes).ToList();
                var formationIndex = expected.IndexOf("A_首次出阵前执行自定编队");
                var teamIndex = expected.FindIndex(name => name.EndsWith("_选择部队", StringComparison.Ordinal));
                if (formationIndex >= 0 && teamIndex >= 0)
                {
                    expected.RemoveAt(formationIndex);
                    expected.Insert(expected.FindIndex(name => name.EndsWith("_选择部队", StringComparison.Ordinal)), "A_首次出阵前执行自定编队");
                }
                var grid = Assert.IsType<global::Avalonia.Controls.Primitives.UniformGrid>(fields.Children.Last());
                Assert.Equal(checkboxes.Count, grid.Children.Count);
                var march = grid.Children[checkboxes.IndexOf("A_自动行军")];
                Assert.Equal(activity.Name != "秘宝之里", march.IsEnabled);
                if (activity.Name == "秘宝之里")
                    Assert.True(Assert.Single(march.GetLogicalDescendants().OfType<CheckBox>()).IsChecked);
                Assert.Equal(goals.Count + dropdowns.Count + switches.Count + 1, fields.Children.Count);
                var actual = fields.Children.SelectMany(row =>
                    row is global::Avalonia.Controls.Primitives.UniformGrid group ? group.Children.ToArray() : new[] { row });
                var rows = actual.ToList();
                Assert.Equal(expected.Count, rows.Count);
                for (var i = 0; i < rows.Count; i++)
                {
                    var item = definition.Option![expected[i]!];
                    if (item.IsCheckbox)
                        continue;
                    if (item.IsSwitch)
                    {
                        Assert.Contains(rows[i].GetLogicalDescendants(), control => control is ToggleSwitch);
                        continue;
                    }
                    Assert.Contains(rows[i].GetLogicalDescendants(), control => control is ComboBox);
                    if (item.InlineSubOptions || item.Cases?.Any(c => c.Option?.Count > 0) != true) continue;
                    Assert.Contains(rows[i].GetLogicalDescendants().OfType<FluentIcons.Avalonia.Fluent.FluentIcon>(),
                        icon => icon.Icon == FluentIcons.Common.Icon.Settings);
                }
                Assert.Equal(activity.Name, definition.Option!["选择活动"].Cases![
                    task.Option!.Single(o => o.Name == "选择活动").Index!.Value].Name);
            }
        });
    }

    [Fact]
    public async Task 多选组应占满宽度并在宽窄切换时调整列数()
    {
        await WithOptions(setOptions =>
        {
            var definition = new MFAAvalonia.Extensions.MaaFW.MaaInterface.MaaInterfaceOption
            {
                Type = "checkbox", Label = "刀剑筛选",
                Cases = System.Linq.Enumerable.ToList(System.Linq.Enumerable.Select(
                    new[] { "短刀", "胁差", "打刀", "太刀", "大太刀", "枪", "薙刀", "剑", "初", "极", "喜爱", "未装备", "刀装装备", "马装备", "御守装备", "宝物装备" },
                    name => new MFAAvalonia.Extensions.MaaFW.MaaInterface.MaaInterfaceOptionCase { Name = name }))
            };
            setOptions(new MFAAvalonia.Extensions.MaaFW.MaaInterface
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
        });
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
