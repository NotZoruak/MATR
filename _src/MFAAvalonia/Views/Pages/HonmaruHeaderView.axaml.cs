using Avalonia.Controls;
using System.Linq;

namespace MFAAvalonia.Views.Pages;

/// <summary>本丸选择与页签共享一行，分别占用独立布局列。</summary>
public partial class HonmaruHeaderView : UserControl
{
    public HonmaruHeaderView()
    {
        InitializeComponent();
        ProfileBar.ZIndex = 1;
        SizeChanged += (_, _) => UpdateTabRow();
        PageTabHeader.LayoutUpdated += (_, _) => UpdateTabRow();
    }
    public ComboBox Selector => ProfileSelector;
    public StackPanel Controls => ProfileBar;
    public Button Manage => ManageButton;
    public TabControl Tabs => PageTabHeader;

    private void UpdateTabRow()
    {
        var tabWidth = PageTabHeader.Items.OfType<TabItem>()
            .Where(item => item.IsVisible)
            .Sum(item => item.Bounds.Width);
        if (tabWidth <= 0 || PageTabHeader.Bounds.Width <= 0) return;
        var tabLeft = (PageTabHeader.Bounds.Width - tabWidth) / 2;
        var row = tabLeft < Controls.Bounds.Right ? 1 : 0;
        if (Grid.GetRow(PageTabHeader) != row) Grid.SetRow(PageTabHeader, row);
    }
}
