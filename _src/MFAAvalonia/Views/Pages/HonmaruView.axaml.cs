using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.Collections;
using SukiUI.Controls;
using SukiUI.MessageBox;
using MFAAvalonia.Helper;
using MFAAvalonia.Extensions.MaaFW;
using MFAAvalonia.Services;
using MFAAvalonia.ViewModels.Pages;
using Microsoft.Extensions.DependencyInjection;

namespace MFAAvalonia.Views.Pages;

/// <summary>本丸页面容器及档案管理。</summary>
public partial class HonmaruView : UserControl
{
    private static readonly object CreateProfileTag = new();
    private bool _refreshing;
    private bool _switching;

    public HonmaruView()
    {
        InitializeComponent();
        DataContext = App.Services.GetRequiredService<HonmaruViewModel>();
        Header.Selector.SelectionChanged += ProfileSelectionChanged;
        Header.Manage.Click += ManageProfiles;
        RefreshProfiles();
        HonmaruProfileService.ProfilesChanged += () => Dispatcher.UIThread.Post(RefreshProfiles);
        HonmaruProfileService.SelectedChanged += () => Dispatcher.UIThread.Post(RefreshProfiles);
        PageTabs.SelectionChanged += (_, _) => Header.Controls.IsEnabled = PageTabs.SelectedIndex != 2 && !_switching;

    }

    private void RefreshProfiles()
    {
        _refreshing = true;
        try
        {
            var items = HonmaruProfileService.Profiles
                .Select(profile => new ComboBoxItem { Content = profile.Name, Tag = profile })
                .Append(new ComboBoxItem { Content = "＋ 新建本丸", Tag = CreateProfileTag })
                .ToArray();
            Header.Selector.ItemsSource = items;
            Header.Selector.SelectedItem = items.First(item => item.Tag is HonmaruProfile profile && profile.Id == HonmaruProfileService.SelectedId);
        }
        finally { _refreshing = false; }
    }

    private async void ProfileSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_refreshing || _switching || Header.Selector.SelectedItem is not ComboBoxItem { Tag: var tag }) return;
        if (ReferenceEquals(tag, CreateProfileTag))
        {
            RefreshProfiles();
            CreateProfile(this, new RoutedEventArgs());
            return;
        }
        if (tag is not HonmaruProfile profile || profile.Id == HonmaruProfileService.SelectedId) return;
        _switching = true;
        Header.Controls.IsEnabled = false;
        try
        {
            var warehouse = App.Services.GetRequiredService<WarehouseViewModel>();
            var swordBook = App.Services.GetRequiredService<SwordBookViewModel>();
            if (warehouse.HasUnsavedChanges || swordBook.HasUnsavedChanges)
            {
                var choice = await PromptAsync(this, "未保存的修改", "切换本丸前如何处理当前修改？", "保存", "放弃", "取消");
                if (choice == "取消" || choice == null) return;
                if (choice == "保存")
                {
                    if (warehouse.HasUnsavedChanges) warehouse.SaveCommand.Execute(null);
                    if (swordBook.HasUnsavedChanges) swordBook.SaveCommand.Execute(null);
                    if (warehouse.HasUnsavedChanges || swordBook.HasUnsavedChanges) return;
                }
                else
                {
                    warehouse.DiscardChanges();
                    swordBook.DiscardChanges();
                }
            }
            HonmaruProfileService.Select(profile.Id);
        }
        catch (Exception exception) { ToastHelper.Warn("本丸切换失败", exception.Message); }
        finally
        {
            _switching = false;
            Header.Controls.IsEnabled = PageTabs.SelectedIndex != 2;
            RefreshProfiles();
        }
    }

    private async void ManageProfiles(object? sender, RoutedEventArgs e)
    {
        try
        {
            var current = HonmaruProfileService.Profiles.First(x => x.Id == HonmaruProfileService.SelectedId);
            var content = CreateManagementContent(current);
            var action = await ShowPromptAsync(this, "管理本丸", content, "删除本丸数据", "修改名称", "关闭");
            if (action == "修改名称")
            {
                var name = await InputAsync(this, action, current.Name);
                if (string.IsNullOrWhiteSpace(name)) return;
                HonmaruProfileService.Rename(current.Id, name.Trim());
            }
            else if (action == "删除本丸数据" && await ConfirmAsync(this, "删除本丸数据", $"确定删除“{current.Name}”及其仓库、刀帐、快照和其它本丸数据吗？此操作无法撤销。"))
                HonmaruProfileService.Delete(current.Id);

        }
        catch (Exception exception) { ToastHelper.Warn("操作失败", exception.Message); }
    }

    private async void CreateProfile(object? sender, RoutedEventArgs e)
    {
        try
        {
            var name = await InputAsync(this, "新建本丸", "");
            if (!string.IsNullOrWhiteSpace(name))
            {
                var profile = HonmaruProfileService.Create(name.Trim());
                HonmaruProfileService.Select(profile.Id);
            }
        }
        catch (Exception exception) { ToastHelper.Warn("操作失败", exception.Message); }
    }

    internal static async Task<bool> ConfirmAsync(Control source, string title, string message) =>
        await PromptAsync(source, title, message, "确认", "取消") == "确认";

    private static Control CreateManagementContent(HonmaruProfile profile)
    {
        var panel = new StackPanel { Spacing = 14, MinWidth = 340, MaxWidth = 480 };
        var identity = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 10 };
        identity.Children.Add(new TextBlock
        {
            Text = profile.Name, FontSize = 22, FontWeight = Avalonia.Media.FontWeight.Bold,
            TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center
        });
        if (!string.IsNullOrWhiteSpace(profile.AccountUid))
        {
            var account = new SelectableTextBlock
            {
                Text = $"游戏账号：{profile.AccountUid}",
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(account, 1);
            identity.Children.Add(account);
            var unbindAccount = new Button { Content = "解绑", Classes = { "Flat" }, Padding = new Avalonia.Thickness(8, 2), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(unbindAccount, 2);
            identity.Children.Add(unbindAccount);
            unbindAccount.Click += async (_, _) =>
            {
                if (!await ConfirmAsync(panel, "解绑游戏账号", $"确定解除本丸“{profile.Name}”与账号 {profile.AccountUid} 的关联吗？已有本丸数据会保留。")) return;
                try
                {
                    HonmaruProfileService.UnbindAccount(profile.Id);
                    identity.Children.Remove(account);
                    identity.Children.Remove(unbindAccount);
                    identity.ColumnDefinitions = new ColumnDefinitions("*");
                    ToastHelper.Success("账号已解绑", "本丸数据已保留。请在下次同步时确认新的账号关联。");
                }
                catch (Exception exception) { ToastHelper.Warn("解绑失败", exception.Message); }
            };
        }
        panel.Children.Add(identity);
        var bindingHeading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        bindingHeading.Children.Add(new TextBlock { Text = "已绑定实例", FontWeight = Avalonia.Media.FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        var edit = new Button { Content = "编辑", Classes = { "Flat" }, Padding = new Avalonia.Thickness(8, 2) };
        Grid.SetColumn(edit, 1);
        bindingHeading.Children.Add(edit);
        panel.Children.Add(bindingHeading);
        var bound = new StackPanel { Spacing = 8 };
        panel.Children.Add(bound);
        var selector = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = "选择要绑定的实例" };
        var instances = MaaProcessorManager.Instance.GetAllInstanceIdsAndNames();
        selector.ItemsSource = instances.Select(instance => instance.Name).ToArray();
        var status = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap, Opacity = 0.8, IsVisible = false };
        var editPanel = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8, IsVisible = false };
        editPanel.Children.Add(selector);
        var add = new Button
        {
            Content = "+", Width = 40, Height = 40, MinHeight = 0, Padding = new Avalonia.Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(add, 1);
        editPanel.Children.Add(add);
        panel.Children.Add(editPanel);
        panel.Children.Add(status);
        edit.Click += (_, _) =>
        {
            editPanel.IsVisible = !editPanel.IsVisible;
            edit.Content = editPanel.IsVisible ? "完成" : "编辑";
            RefreshBindings();
        };
        void RefreshBindings()
        {
            bound.Children.Clear();
            var bindings = instances.Where(instance => HonmaruProfileService.GetExplicitBoundHonmaruId(instance.Id) == profile.Id).ToList();
            foreach (var instance in bindings)
            {
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
                row.Children.Add(new TextBlock { Text = instance.Name, TextWrapping = Avalonia.Media.TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
                if (editPanel.IsVisible)
                {
                    var remove = new Button
                    {
                        Content = "−", Width = 40, Height = 40, MinHeight = 0, Padding = new Avalonia.Thickness(0),
                        HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
                    };
                    Grid.SetColumn(remove, 1);
                    row.Children.Add(remove);
                    remove.Click += (_, _) =>
                    {
                        try
                        {
                            HonmaruProfileService.UnbindInstance(instance.Id, profile.Id);
                            status.Text = $"已解除实例“{instance.Name}”的绑定。该实例之后采集的数据将保存到默认本丸。";
                            status.IsVisible = true;
                            RefreshBindings();
                        }
                        catch (Exception exception) { status.Text = "解绑失败：" + exception.Message; status.IsVisible = true; }
                    };
                }
                bound.Children.Add(row);
            }
            if (bindings.Count == 0)
                bound.Children.Add(new TextBlock
                {
                    Text = profile.Id == "default" ? "暂无显式绑定实例；未绑定实例仍使用默认本丸。" : "暂无绑定实例",
                    Opacity = 0.65
                });
        }
        RefreshBindings();
        add.Click += (_, _) =>
        {
            if (selector.SelectedIndex < 0)
            {
                status.Text = "请先选择要绑定的实例。";
                status.IsVisible = true;
                return;
            }
            try
            {
                HonmaruProfileService.BindInstance(instances[selector.SelectedIndex].Id, profile.Id);
                status.Text = $"已将实例“{instances[selector.SelectedIndex].Name}”绑定到本丸“{profile.Name}”。";
                status.IsVisible = true;
                RefreshBindings();
            }
            catch (Exception exception) { status.Text = "绑定失败：" + exception.Message; status.IsVisible = true; }
        };
        return panel;
    }

    private static Task<string?> PromptAsync(Control source, string title, string message, params string[] choices) =>
        ShowPromptAsync(source, title, new TextBlock { Text = message, TextWrapping = Avalonia.Media.TextWrapping.Wrap }, choices);

    private static async Task<string?> ShowPromptAsync(Control source, string title, Control content, params string[] choices)
    {
        if (TopLevel.GetTopLevel(source) is not Window owner) return null;
        var buttons = new AvaloniaList<Button>();
        foreach (var choice in choices)
            buttons.Add(new Button { Content = choice, Classes = { "Flat" } });
        var result = await SukiMessageBox.ShowDialog(owner,
            new SukiMessageBoxHost { Content = content, ActionButtonsSource = buttons },
            new SukiMessageBoxOptions { Title = title, MinWidth = 460 });
        return (result as Button)?.Content as string;
    }

    private static async Task<string?> InputAsync(Control source, string title, string value)
    {
        var input = new TextBox { Text = value, Watermark = "本丸名称", MinWidth = 320 };
        var panel = new StackPanel { Spacing = 12 };
        panel.Children.Add(new TextBlock { Text = "本丸名称", FontWeight = Avalonia.Media.FontWeight.SemiBold });
        panel.Children.Add(input);
        return await ShowPromptAsync(source, title, panel, "保存", "取消") == "保存"
            ? input.Text?.Trim() : null;
    }
}
