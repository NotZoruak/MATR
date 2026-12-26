using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MFAAvalonia.Helper;
using MFAAvalonia.Models;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;

namespace MFAAvalonia.ViewModels.UsersControls;

/// <summary>编辑页中的编队方式；仅用于界面分流，保存时仍写回原有预设字段。</summary>
public enum FormationEditorMode
{
    /// <summary>按六个号位调整成员与装备。</summary>
    CustomMembers,

    /// <summary>不调整成员，直接调用游戏内保存的部队记录。</summary>
    UseRecord,

    /// <summary>不调整成员，仅保存目标部队当前编成。</summary>
    SaveRecord,
}

/// <summary>编辑编队预设：目标部队、编队方式、条件选项与 1-6 号位。名称在任务设置页行内修改，不在此编辑</summary>
public partial class FormationEditorViewModel : ViewModelBase
{
    /// <summary>当前编队方式</summary>
    [ObservableProperty] private FormationEditorMode _mode;

    /// <summary>目标部队下拉选中索引（0-4 对应部队一至五）</summary>
    [ObservableProperty] private int _teamIndex;

    /// <summary>部队记录槽下拉选中索引（0-4 对应记录一至五）</summary>
    [ObservableProperty] private int _recordSlotIndex;

    /// <summary>编成前卸下现有装备开关</summary>
    [ObservableProperty] private bool _clearEquipmentBeforeFormation;

    /// <summary>编成后保存游戏部队记录开关</summary>
    [ObservableProperty] private bool _saveGameFormationRecordAfterFormation;

    /// <summary>是否在编成前强制召回远征队伍</summary>
    [ObservableProperty] private bool _forceRecallExpeditionBeforeUsingRecord;

    /// <summary>编队方式下拉框选项。</summary>
    public string[] ModeOptions { get; } = ["自定成员", "调用游戏记录", "仅保存当前编队"];

    /// <summary>编队方式下拉框选中索引。</summary>
    public int ModeIndex
    {
        get => (int)Mode;
        set
        {
            if (value is >= 0 and <= 2)
                Mode = (FormationEditorMode)value;
        }
    }

    /// <summary>是否显示成员号位列表</summary>
    public bool AreSlotsVisible => Mode == FormationEditorMode.CustomMembers;

    /// <summary>是否显示召回与卸下装备选项</summary>
    public bool ShowPreparationOptions => Mode != FormationEditorMode.SaveRecord;

    /// <summary>是否显示编队后保存游戏记录选项</summary>
    public bool ShowSaveAfterFormation => Mode == FormationEditorMode.CustomMembers;

    /// <summary>部队下拉选项（1-5）</summary>
    public string[] TeamOptions { get; } = ["部队一", "部队二", "部队三", "部队四", "部队五"];

    /// <summary>部队记录槽下拉选项（1-5）</summary>
    public string[] RecordSlotOptions { get; } = ["记录一", "记录二", "记录三", "记录四", "记录五"];

    /// <summary>1-6 号位编辑行</summary>
    public ObservableCollection<FormationSlotEdit> Slots { get; } = [];

    /// <summary>从剪影模板文件名读取的刀剑名称，用于可搜索下拉框</summary>
    public string[] SwordOptions { get; } = FormationOptions.LoadSwordOptions();

    private readonly FormationPreset _preset;

    /// <summary>保存回调：preset 参数非 null 表示保存，null 表示取消关闭</summary>
    private readonly Action<FormationPreset?>? _onDone;

    public FormationEditorViewModel(FormationPreset preset, Action<FormationPreset?>? onDone)
    {
        _preset = preset;
        _onDone = onDone;
        _teamIndex = Math.Clamp(preset.Team - 1, 0, 4);
        _recordSlotIndex = preset.ResolveRecordSlot() - 1;
        _clearEquipmentBeforeFormation = preset.ClearEquipmentBeforeFormation;
        _saveGameFormationRecordAfterFormation = preset.SaveGameFormationRecordAfterFormation;
        _forceRecallExpeditionBeforeUsingRecord = preset.ForceRecallExpeditionBeforeUsingRecord;
        _mode = preset.UseGameFormationRecordOnly
            ? FormationEditorMode.UseRecord
            : preset.SaveGameFormationRecordOnly
                ? FormationEditorMode.SaveRecord
                : FormationEditorMode.CustomMembers;
        preset.EnsureSlots();
        for (var i = 0; i < 6; i++)
        {
            Slots.Add(new FormationSlotEdit(i + 1, preset.Slots[i], CollapseOtherSlots));
        }

        var initialSlot = Slots.FirstOrDefault(slotOptions => !slotOptions.IsSwordSelected) ?? Slots[0];
        initialSlot.IsExpanded = true;
    }

    [RelayCommand]
    private void Save()
    {
        // 名称不在此编辑，保持原值
        _preset.Team = TeamIndex + 1;
        _preset.RecordSlot = Math.Clamp(RecordSlotIndex + 1, 1, 5);
        _preset.ClearEquipmentBeforeFormation = ClearEquipmentBeforeFormation;
        _preset.SaveGameFormationRecordAfterFormation = Mode == FormationEditorMode.CustomMembers
            && SaveGameFormationRecordAfterFormation;
        _preset.ForceRecallExpeditionBeforeUsingRecord = ForceRecallExpeditionBeforeUsingRecord;
        FormationPreset.SetRecordMode(
            _preset,
            Mode == FormationEditorMode.UseRecord,
            Mode == FormationEditorMode.SaveRecord);
        _preset.EnsureSlots();
        for (var i = 0; i < Slots.Count && i < 6; i++)
        {
            _preset.Slots[i].Sword = Slots[i].Sword.Trim();
            _preset.Slots[i].Treasure = Slots[i].Treasure?.Trim() ?? "";
            _preset.Slots[i].Equip = Slots[i].EquipText;
            _preset.Slots[i].Horse = string.IsNullOrEmpty(Slots[i].Horse) ? "无" : Slots[i].Horse;
        }
        _onDone?.Invoke(_preset);
    }

    [RelayCommand]
    private void Cancel()
    {
        _onDone?.Invoke(null);
    }

    /// <summary>切换编队方式后刷新下拉选中项与条件显示。</summary>
    partial void OnModeChanged(FormationEditorMode value)
    {
        OnPropertyChanged(nameof(ModeIndex));
        OnPropertyChanged(nameof(AreSlotsVisible));
        OnPropertyChanged(nameof(ShowPreparationOptions));
        OnPropertyChanged(nameof(ShowSaveAfterFormation));
    }

    /// <summary>同一时刻只展开一个号位。</summary>
    private void CollapseOtherSlots(FormationSlotEdit expandedSlot)
    {
        foreach (var slot in Slots)
        {
            if (!ReferenceEquals(slot, expandedSlot))
                slot.IsExpanded = false;
        }
    }
}

/// <summary>预设编辑界面中的单个位置行（可绑定）</summary>
public partial class FormationSlotEdit : ObservableObject
{
    private readonly Action<FormationSlotEdit>? _onExpanding;

    /// <summary>位置编号 1-6</summary>
    public int Position { get; }

    /// <summary>该号位卡片是否展开</summary>
    [ObservableProperty] private bool _isExpanded;

    [ObservableProperty] private string _sword;
    [ObservableProperty] private string _treasure;
    [ObservableProperty] private string _horse;
    [ObservableProperty] private string _equip1;
    [ObservableProperty] private string _equip2;
    [ObservableProperty] private string _equip3;

    /// <summary>号位标题；一号位同时标为队长</summary>
    public string PositionTitle => Position == 1 ? "1号位 · 队长" : $"{Position}号位";

    /// <summary>折叠行展示的刀剑名称</summary>
    public string SwordDisplay => string.IsNullOrWhiteSpace(Sword) ? "未选择刀剑" : Sword.Trim();

    /// <summary>是否已经选择刀剑</summary>
    public bool IsSwordSelected => !string.IsNullOrWhiteSpace(Sword);

    /// <summary>折叠行展示的装备摘要</summary>
    public string DetailText
    {
        get
        {
            if (!IsSwordSelected)
                return "选择刀剑后配置装备";

            var horse = string.IsNullOrWhiteSpace(Horse) ? "无" : Horse.Trim();
            var treasure = string.IsNullOrWhiteSpace(Treasure) ? "无" : Treasure.Trim();
            var equips = new[] { Equip1, Equip2, Equip3 }
                .Where(item => !string.IsNullOrWhiteSpace(item) && item != "无")
                .ToArray();
            return string.Join(" · ", new[] { horse, treasure }.Concat(equips));
        }
    }

    /// <summary>马匹下拉选项（含「无」）</summary>
    public string[] HorseOptions => FormationOptions.HorseOptions;

    /// <summary>宝物下拉选项</summary>
    public string[] TreasureOptions => FormationOptions.TreasureOptions;

    /// <summary>刀装下拉选项（含「无」）</summary>
    public string[] EquipOptions => FormationOptions.EquipOptions;

    /// <summary>按旧配置格式拼接三个刀装槽，保持运行期兼容</summary>
    public string EquipText => string.Concat(
        FormationOptions.ToInternalEquipName(Equip1),
        FormationOptions.ToInternalEquipName(Equip2),
        FormationOptions.ToInternalEquipName(Equip3));

    public FormationSlotEdit(int position, FormationSlot slot, Action<FormationSlotEdit>? onExpanding = null)
    {
        Position = position;
        _onExpanding = onExpanding;
        _sword = slot.Sword;
        _treasure = string.IsNullOrEmpty(slot.Treasure) ? "无" : slot.Treasure;
        _horse = slot.Horse;
        var equips = FormationOptions.ParseEquipSlots(slot.Equip);
        _equip1 = equips[0];
        _equip2 = equips[1];
        _equip3 = equips[2];
    }

    /// <summary>展开当前卡片时通知上级收起其它号位。</summary>
    partial void OnIsExpandedChanged(bool value)
    {
        if (value)
            _onExpanding?.Invoke(this);
    }

    partial void OnSwordChanged(string value) => NotifySummaryChanged();

    partial void OnTreasureChanged(string value) => NotifySummaryChanged();

    partial void OnHorseChanged(string value) => NotifySummaryChanged();

    partial void OnEquip1Changed(string value) => NotifySummaryChanged();

    partial void OnEquip2Changed(string value) => NotifySummaryChanged();

    partial void OnEquip3Changed(string value) => NotifySummaryChanged();

    /// <summary>刷新折叠行与选刀后的条件显示。</summary>
    private void NotifySummaryChanged()
    {
        OnPropertyChanged(nameof(SwordDisplay));
        OnPropertyChanged(nameof(IsSwordSelected));
        OnPropertyChanged(nameof(DetailText));
    }
}

/// <summary>编队编辑器使用的候选列表</summary>
public static class FormationOptions
{
    public static readonly string[] HorseOptions = ["无", "王庭", "三国黑", "松风", "小云雀", "高楯黑", "花柑子", "青海波", "望月", "白毛", "鹿毛", "青毛", "绝影", "赤兔", "乌雉", "的卢", "汗血", "驿骝", "青骢", "汗血・新春", "赤兔・新春", "超影・新春", "踏雪乌骓", "爪黄飞电", "照夜玉狮子", "翻羽", "超光", "超影", "霜华", "牛牛号", "祝一号", "祝二号", "祝三号", "祝四号", "祝五号", "祝六号", "祝七号", "祝八号", "祝九号", "祝十号", "祝十一号"];

    public static readonly string[] TreasureOptions = ["无", "曜变天目", "狮子螺钿鞍", "南蛮胴具足", "锷・月下梅树透图", "锷・双鹤图", "三所物・菊", "三所物・狮子"];

    public static readonly string[] EquipOptions = ["无", "轻步兵", "重步兵", "精锐兵", "轻骑兵", "重骑兵", "投石兵", "铳兵", "弓兵", "枪兵", "盾兵", "乐器兵", "水炮兵"];

    private static readonly Dictionary<string, string> TreasureOcrNameMap = new(StringComparer.Ordinal)
    {
        ["曜变天目"] = "变天目",
        ["狮子螺钿鞍"] = "狮子螺",
        ["南蛮胴具足"] = "南蛮",
        ["锷・月下梅树透图"] = "月下",
        ["锷・双鹤图"] = "双鹤",
        ["三所物・菊"] = "三所物菊",
        ["三所物・狮子"] = "三所物狮",
    };

    /// <summary>将宝物显示名称转换为运行期 OCR 使用的短词。</summary>
    public static string ToOcrTreasureName(string? displayName)
        => string.IsNullOrEmpty(displayName) || displayName == "无"
            ? ""
            : TreasureOcrNameMap.TryGetValue(displayName, out var ocrName) ? ocrName : displayName;

    private static readonly Dictionary<string, string> EquipNameMap = new(StringComparer.Ordinal)
    {
        ["轻步兵"] = "轻步",
        ["重步兵"] = "重步",
        ["精锐兵"] = "精锐",
        ["轻骑兵"] = "轻骑",
        ["重骑兵"] = "重骑",
        ["投石兵"] = "投石",
        ["铳兵"] = "铳",
        ["弓兵"] = "弓",
        ["枪兵"] = "枪",
        ["盾兵"] = "盾",
        ["乐器兵"] = "乐器",
        ["水炮兵"] = "水炮",
    };

    private static readonly string[] InternalEquipNames = ["轻步", "重步", "精锐", "轻骑", "重骑", "投石", "乐器", "水炮", "铳", "弓", "枪", "盾"];

    /// <summary>将旧配置中的连续刀装名称拆分为三个显示槽位</summary>
    public static string[] ParseEquipSlots(string? text)
    {
        var result = new[] { "无", "无", "无" };
        var remaining = text?.Replace(" ", "") ?? "";
        for (var i = 0; i < result.Length && remaining.Length > 0; i++)
        {
            var internalName = InternalEquipNames.FirstOrDefault(remaining.StartsWith);
            if (internalName == null)
                break;

            result[i] = EquipNameMap.First(pair => pair.Value == internalName).Key;
            remaining = remaining[internalName.Length..];
        }

        return result;
    }

    /// <summary>将界面显示名称转换为现有运行期使用的刀装名称</summary>
    public static string ToInternalEquipName(string? displayName)
        => string.IsNullOrEmpty(displayName) || displayName == "无"
            ? ""
            : EquipNameMap.TryGetValue(displayName, out var internalName) ? internalName : displayName;

    /// <summary>从刀帐目录读取并排序全部刀剑名称</summary>
    public static string[] LoadSwordOptions()
    {
        var path = Path.Combine(AppPaths.ResourceDirectory, "base", "SwordBookCatalog.json");
        if (!File.Exists(path))
            return [];

        var catalog = JsonConvert.DeserializeObject<List<SwordBookCatalogItem>>(File.ReadAllText(path));
        return catalog?.Select(item => item.Name)
            .Where(name => !string.IsNullOrEmpty(name))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.CurrentCulture)
            .ToArray() ?? [];
    }

    private sealed record SwordBookCatalogItem(string Number, string Type, string Name, bool TypeOnly = false);
}
