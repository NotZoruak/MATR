using CommunityToolkit.Mvvm.ComponentModel;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace MFAAvalonia.ViewModels.UsersControls.Settings;

public partial class AddTaskItemGroupViewModel : ObservableObject
{
    public string Name { get; set; } = string.Empty;

    [ObservableProperty] private string _label = string.Empty;

    [ObservableProperty] private string _description = string.Empty;

    [ObservableProperty] private bool _hasDescription;

    [ObservableProperty] private string _icon = string.Empty;

    [ObservableProperty] private bool _hasIcon;

    [ObservableProperty] private bool _isExpanded = true;

    public ObservableCollection<AddTaskItemViewModel> Items { get; } = [];

    public void ResetItems(IEnumerable<AddTaskItemViewModel> items)
    {
        // 先保存结果，避免传入基于当前集合的延迟查询时被清空。
        var snapshot = items.ToList();
        Items.Clear();
        foreach (var item in snapshot)
            Items.Add(item);
    }
}
