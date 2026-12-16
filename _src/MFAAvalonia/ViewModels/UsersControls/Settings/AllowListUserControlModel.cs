using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MFAAvalonia.Configuration;
using MFAAvalonia.Helper;
using MFAAvalonia.Services;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;

namespace MFAAvalonia.ViewModels.UsersControls.Settings;

/// <summary>
/// 刀解/合成/习合许可名单：供刀解、习合和其它消耗刀剑功能共同使用的实例名单。
/// 名称只允许来自刀剑名册，普通与极化形态按名称共享许可状态；是否处理上锁刀剑由具体任务规则决定。
/// </summary>
public partial class AllowListUserControlModel : ViewModelBase
{
    private readonly List<SwordCatalogEntry> _catalog;
    private readonly HashSet<string> _selected = new(StringComparer.Ordinal);

    /// <summary>已选标签列表（按刀种排序）。</summary>
    public ObservableCollection<AllowListTagItem> Tags { get; } = [];

    /// <summary>搜索候选列表（按刀种排序）。</summary>
    public ObservableCollection<AllowListCandidateItem> Candidates { get; } = [];

    [ObservableProperty] private string _searchText = string.Empty;

    public AllowListUserControlModel()
    {
        _catalog = SwordCatalogService.Load(Path.Combine(AppPaths.ResourceDirectory, "base", "SwordBookCatalog.json"));
        LoadAllowList();
    }

    /// <summary>搜索框获得焦点时显示当前搜索结果。</summary>
    public void ActivateSearch() => RefreshCandidates();

    /// <summary>读取许可名单；缺失或为空时写入统一默认名单。</summary>
    private void LoadAllowList()
    {
        var saved = SwordAllowListService.GetOrInitialize(ConfigurationManager.CurrentInstance);

        foreach (var name in saved ?? [])
        {
            if (_catalog.Any(entry => entry.BaseName == name))
                _selected.Add(name);
        }
        RefreshTags();
    }

    partial void OnSearchTextChanged(string value)
    {
        RefreshCandidates();
    }

    private IEnumerable<SwordCatalogEntry> SortedSelected()
        => _catalog.Where(entry => _selected.Contains(entry.BaseName))
            .OrderBy(entry => SwordCatalogService.TypeRank(entry.Type))
            .ThenBy(entry => _catalog.IndexOf(entry));

    private void RefreshTags()
    {
        Tags.Clear();
        foreach (var entry in SortedSelected())
            Tags.Add(new AllowListTagItem(entry.DisplayName, entry.Type, entry.BaseName, RemoveCommand));
    }

    private void RefreshCandidates()
    {
        Candidates.Clear();
        var keyword = SearchText?.Trim() ?? string.Empty;
        foreach (var entry in SwordCatalogService.Search(_catalog, keyword))
        {
            Candidates.Add(new AllowListCandidateItem(entry.DisplayName, entry.Type,
                entry.BaseName, _selected.Contains(entry.BaseName), AddCommand));
        }
    }

    [RelayCommand]
    private void Add(string baseName)
    {
        if (!_selected.Add(baseName))
            _selected.Remove(baseName);
        Persist();
        RefreshTags();
        RefreshCandidates();
    }

    [RelayCommand]
    private void Remove(string baseName)
    {
        if (!_selected.Remove(baseName))
            return;
        Persist();
        RefreshTags();
        RefreshCandidates();
    }

    private void Persist()
    {
        ConfigurationManager.CurrentInstance.SetValue(ConfigurationKeys.AllowListSwords, SortedSelected().Select(entry => entry.BaseName).ToList());
    }
}

/// <summary>许可名单已选标签条目。</summary>
public partial class AllowListTagItem : ObservableObject
{
    private readonly IRelayCommand<string> _removeCommand;

    public AllowListTagItem(string displayName, string type, string baseName, IRelayCommand<string> removeCommand)
    {
        DisplayName = displayName;
        Type = type;
        BaseName = baseName;
        _removeCommand = removeCommand;
    }

    public string DisplayName { get; }
    public string Type { get; }
    public string BaseName { get; }

    [RelayCommand]
    private void Remove() => _removeCommand.Execute(BaseName);
}

/// <summary>许可名单搜索候选条目。</summary>
public partial class AllowListCandidateItem : ObservableObject
{
    private readonly IRelayCommand<string> _addCommand;

    public AllowListCandidateItem(string displayName, string type, string baseName, bool isSelected, IRelayCommand<string> addCommand)
    {
        DisplayName = displayName;
        Type = type;
        BaseName = baseName;
        IsSelected = isSelected;
        _addCommand = addCommand;
    }

    public string DisplayName { get; }
    public string Type { get; }
    public string BaseName { get; }

    [ObservableProperty] private bool _isSelected;

    [RelayCommand]
    private void Add() => _addCommand.Execute(BaseName);
}
