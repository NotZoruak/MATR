using CommunityToolkit.Mvvm.ComponentModel;
using MFAAvalonia.Configuration;

namespace MFAAvalonia.ViewModels.Pages;

/// <summary>
/// 工具页「刀装制作」页签：自填刀装配方，补充刀装选「直接补充（缺了自动做）」
/// 且库存不足时，EquipmentCraftAction 按这里的配方去刀装制作页投入材料。
/// 改动即存配置。
/// </summary>
public partial class EquipmentCraftViewModel : ViewModelBase
{
    [ObservableProperty] private int _charcoal =
        ConfigurationManager.Current.GetValue(ConfigurationKeys.EquipmentCraftCharcoal, 50);

    partial void OnCharcoalChanged(int value) =>
        HandlePropertyChanged(ConfigurationKeys.EquipmentCraftCharcoal, value);

    [ObservableProperty] private int _steel =
        ConfigurationManager.Current.GetValue(ConfigurationKeys.EquipmentCraftSteel, 50);

    partial void OnSteelChanged(int value) =>
        HandlePropertyChanged(ConfigurationKeys.EquipmentCraftSteel, value);

    [ObservableProperty] private int _coolant =
        ConfigurationManager.Current.GetValue(ConfigurationKeys.EquipmentCraftCoolant, 50);

    partial void OnCoolantChanged(int value) =>
        HandlePropertyChanged(ConfigurationKeys.EquipmentCraftCoolant, value);

    [ObservableProperty] private int _whetstone =
        ConfigurationManager.Current.GetValue(ConfigurationKeys.EquipmentCraftWhetstone, 50);

    partial void OnWhetstoneChanged(int value) =>
        HandlePropertyChanged(ConfigurationKeys.EquipmentCraftWhetstone, value);

    [ObservableProperty] private bool _tenPull =
        ConfigurationManager.Current.GetValue(ConfigurationKeys.EquipmentCraftTenPull, true);

    partial void OnTenPullChanged(bool value) =>
        HandlePropertyChanged(ConfigurationKeys.EquipmentCraftTenPull, value);

    [ObservableProperty] private int _resourceFloor =
        ConfigurationManager.Current.GetValue(ConfigurationKeys.EquipmentCraftResourceFloor, 10000);

    partial void OnResourceFloorChanged(int value) =>
        HandlePropertyChanged(ConfigurationKeys.EquipmentCraftResourceFloor, value);
}
