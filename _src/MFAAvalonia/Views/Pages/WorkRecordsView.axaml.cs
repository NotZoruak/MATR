using Avalonia.Controls;
using Avalonia.Threading;
using MFAAvalonia.Services;
using Avalonia.Controls.Shapes;
using MFAAvalonia.ViewModels.Pages;
using MFAAvalonia.Models;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Linq;
using Avalonia;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.VisualTree;
using Avalonia.Interactivity;

namespace MFAAvalonia.Views.Pages;

/// <summary>工作记录页：左侧运行记录列表 + 右侧统计卡片</summary>
public partial class WorkRecordsView : UserControl
{
    private bool _syncingSelection;
    private WorkRecordsViewModel ViewModel => (WorkRecordsViewModel)DataContext!;

    public WorkRecordsView() : this(App.Services.GetRequiredService<WorkRecordsViewModel>())
    {
        Loaded += (_, _) =>
        {
            HonmaruProfileService.SelectedChanged += RefreshHonmaru;
            HonmaruProfileService.ProfilesChanged += RefreshHonmaru;
            ViewModel.RefreshCommand.Execute(null);
        };
        Unloaded += (_, _) =>
        {
            HonmaruProfileService.SelectedChanged -= RefreshHonmaru;
            HonmaruProfileService.ProfilesChanged -= RefreshHonmaru;
        };
    }

    private void RefreshHonmaru()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (IsLoaded)
                ViewModel.RefreshCommand.Execute(null);
        });
    }

    internal WorkRecordsView(WorkRecordsViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        foreach (var day in "一二三四五六日")
            Weekdays.Children.Add(new TextBlock { Text = day.ToString(), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center });
        Loaded += (_, _) =>
        {
            ViewModel.PropertyChanged += ReportChanged;
            DrawCalendar();
        };
        Unloaded += (_, _) => ViewModel.PropertyChanged -= ReportChanged;
        foreach (var list in new[] { LogRecordsList, SavedRecordsList })
        {
            list.AddHandler(PointerPressedEvent, SelectContextItem, RoutingStrategies.Tunnel);
            list.ContextMenu!.DataContext = ViewModel;
        }
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
                ClearSelection();
        };
    }

    private void ReportChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ViewModel.RunsLabel))
            DrawCalendar();
        if (args.PropertyName == nameof(ViewModel.SelectedRecord))
            ReportScroll.Offset = default;
    }

    private static void SelectContextItem(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not ListBox list || !e.GetCurrentPoint(list).Properties.IsRightButtonPressed)
            return;
        var item = (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(true);
        if (item == null)
            list.UnselectAll();
        else if (!item.IsSelected)
            list.SelectedItem = item.DataContext;
    }

    private void ClearSelection()
    {
        LogRecordsList.UnselectAll();
        SavedRecordsList.UnselectAll();
        ViewModel.SetSelectedLogRecords([]);
        ReportScroll.Offset = default;
    }

    private void Choose(DateOnly date, bool monthly)
    {
        ClearSelection();
        ViewModel.ShowSaved = false;
        ViewModel.SelectPeriod(date, monthly);
    }

    private void DrawCalendar()
    {
        var date = ViewModel.ReportDate;
        var monthly = ViewModel.Monthly;
        DayMode.Classes.Set("current", !monthly);
        MonthMode.Classes.Set("current", monthly);
        CalendarTitle.Text = date.ToString(monthly ? "yyyy" : "yyyy-MM");
        Weekdays.IsVisible = !monthly;
        CalendarCells.Children.Clear();
        CalendarCells.Columns = monthly ? 3 : 7;
        CalendarCells.Rows = monthly ? 4 : 6;
        CalendarCells.Height = monthly ? 202 : 180;
        var first = new DateOnly(date.Year, date.Month, 1);
        var offset = ((int)first.DayOfWeek + 6) % 7;
        for (var i = 0; i < (monthly ? 12 : 42); i++)
        {
            var target = monthly ? new DateOnly(date.Year, i + 1, 1) : first.AddDays(i - offset);
            var active = monthly
                ? ViewModel.ActiveDates.Any(d => d.Year == target.Year && d.Month == target.Month)
                : ViewModel.ActiveDates.Contains(target);
            var content = new Grid();
            content.Children.Add(new TextBlock
            {
                Text = monthly ? $"{i + 1} 月" : target.Day.ToString(),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 13
            });
            if (active)
            {
                var marker = new Ellipse
                {
                    Width = 4,
                    Height = 4,
                    Margin = new Thickness(0, 0, 0, -1),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    IsHitTestVisible = false
                };
                marker.Bind(Shape.FillProperty, new DynamicResourceExtension("SukiPrimaryColor"));
                marker.SetValue(Panel.ZIndexProperty, 1);
                content.Children.Add(marker);
            }
            var button = new Button
            {
                Content = content, Padding = new Thickness(0), MinWidth = 0, MinHeight = 0,
                HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Opacity = monthly || target.Month == date.Month ? 1 : 0.45
            };
            button.Classes.Add("report");
            button.Classes.Set("current", monthly ? target.Month == date.Month : target == date);
            button.Click += (_, _) => Choose(target, monthly);
            CalendarCells.Children.Add(button);
        }
    }

    private void Move(int step) => Choose(ViewModel.ReportDate.AddMonths(ViewModel.Monthly ? step * 12 : step), ViewModel.Monthly);
    private void Previous(object? sender, RoutedEventArgs e) => Move(-1);
    private void Next(object? sender, RoutedEventArgs e) => Move(1);
    private void Today(object? sender, RoutedEventArgs e) => Choose(WorkRecordsViewModel.GameDate(DateTime.UtcNow), false);
    private void Day(object? sender, RoutedEventArgs e) => Choose(ViewModel.ReportDate, false);
    private void Month(object? sender, RoutedEventArgs e) => Choose(ViewModel.ReportDate, true);
    private void Runs(object? sender, RoutedEventArgs e)
    {
        ClearSelection();
        ViewModel.ShowSaved = false;
        ViewModel.ToggleCategory("");
    }
    private void Archives(object? sender, RoutedEventArgs e)
    {
        ClearSelection();
        ViewModel.ShowSaved = true;
    }

    private void CategoryClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: WorkReportRow row })
            ViewModel.ToggleCategory(row.Name);
    }

    private void LogRecordsSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingSelection)
            return;
        if (sender is not ListBox listBox)
            return;
        _syncingSelection = true;
        SavedRecordsList.UnselectAll();
        _syncingSelection = false;
        ViewModel.SetSelectedLogRecords(listBox.SelectedItems!.Cast<WorkRecord>());
    }

    private void SavedRecordsSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingSelection)
            return;
        if (sender is not ListBox listBox)
            return;
        _syncingSelection = true;
        LogRecordsList.UnselectAll();
        _syncingSelection = false;
        ViewModel.SetSelectedSavedRecords(listBox.SelectedItems!.Cast<SavedWorkRecord>());
    }

    private void RemoveResourceGainClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ResourceGainEditItem item })
            ViewModel.RemoveResourceGainCommand.Execute(item);
    }
}
