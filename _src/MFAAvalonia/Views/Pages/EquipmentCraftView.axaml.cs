using Avalonia.Controls;
using MFAAvalonia.ViewModels.Pages;
using Microsoft.Extensions.DependencyInjection;

namespace MFAAvalonia.Views.Pages;

public partial class EquipmentCraftView : UserControl
{
    public EquipmentCraftView()
    {
        InitializeComponent();
        DataContext = App.Services.GetRequiredService<EquipmentCraftViewModel>();
    }
}
