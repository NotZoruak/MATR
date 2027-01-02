using MFAAvalonia.ViewModels.UsersControls;
using MFAAvalonia.Extensions.MaaFW;
using MFAAvalonia.Models;
using MFAAvalonia.Views.UserControls;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Threading;
using Avalonia.VisualTree;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml.Linq;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public class FormationOptionsTests
{
    [Fact]
    public void 编队编辑器应使用紧凑下拉布局并保留记录槽()
    {
        var view = File.ReadAllText(FindFormationEditorViewPath());

        Assert.Contains("ItemsSource=\"{Binding ModeOptions}\"", view, StringComparison.Ordinal);
        Assert.Contains("SelectedIndex=\"{Binding ModeIndex, Mode=TwoWay}\"", view, StringComparison.Ordinal);
        Assert.DoesNotContain("GroupName=\"FormationEditorMode\"", view, StringComparison.Ordinal);
        Assert.DoesNotContain("ShowRecordSlot", view, StringComparison.Ordinal);
        Assert.DoesNotContain("Classes=\"fe-section\"", view, StringComparison.Ordinal);
        Assert.DoesNotContain("Text=\"执行选项\"", view, StringComparison.Ordinal);
        Assert.DoesNotContain("Text=\"成员编成\"", view, StringComparison.Ordinal);
        Assert.DoesNotContain("Classes=\"fe-input\"", view, StringComparison.Ordinal);
        Assert.DoesNotContain("Classes=\"fe-field\"", view, StringComparison.Ordinal);
        Assert.DoesNotContain("Classes=\"fe-field wide\"", view, StringComparison.Ordinal);
        Assert.DoesNotContain("Classes=\"fe-field-label\"", view, StringComparison.Ordinal);
        Assert.Contains("Classes=\"LimitWidth fe-choice\"", view, StringComparison.Ordinal);
        Assert.Contains("extensions:ComboBoxExtensions.DisableNavigationOnLostFocus=\"True\"", view, StringComparison.Ordinal);
        Assert.Contains("<Setter Property=\"FontSize\" Value=\"14\" />", view, StringComparison.Ordinal);
        Assert.DoesNotContain("<Setter Property=\"FontWeight\" Value=\"Bold\" />", view, StringComparison.Ordinal);
        Assert.Contains("ColumnDefinitions=\"5*,6*\"", view, StringComparison.Ordinal);
        Assert.Contains("IsVisible=\"{Binding AreSlotsVisible}\"", view, StringComparison.Ordinal);
        Assert.Contains("IsVisible=\"{Binding ShowPreparationOptions}\"", view, StringComparison.Ordinal);
        Assert.Contains("IsVisible=\"{Binding ShowSaveAfterFormation}\"", view, StringComparison.Ordinal);
        Assert.Contains("Classes=\"fe-slot-header\"", view, StringComparison.Ordinal);
        Assert.Contains("IsVisible=\"{Binding IsSwordSelected}\"", view, StringComparison.Ordinal);
    }

    [Fact]
    public void 自定成员详情应按两列三行排列且不显示字段标签()
    {
        var view = File.ReadAllText(FindFormationEditorViewPath());
        var document = XDocument.Parse(view);
        var comboBoxes = document.Descendants()
            .Where(element => element.Name.LocalName == "ComboBox")
            .ToList();

        string Cell(string propertyName)
        {
            var comboBox = comboBoxes.Single(element =>
                element.Attribute("SelectedItem")?.Value.Contains(propertyName, StringComparison.Ordinal) == true);
            return $"{comboBox.Attribute("Grid.Row")?.Value},{comboBox.Attribute("Grid.Column")?.Value}";
        }

        Assert.Contains("ColumnDefinitions=\"*,*\"", view, StringComparison.Ordinal);
        Assert.Contains("RowDefinitions=\"Auto,Auto,Auto\"", view, StringComparison.Ordinal);
        Assert.DoesNotContain("Text=\"刀剑\"", view, StringComparison.Ordinal);
        Assert.DoesNotContain("Text=\"刀装 1\"", view, StringComparison.Ordinal);
        Assert.DoesNotContain("Text=\"刀装 2\"", view, StringComparison.Ordinal);
        Assert.DoesNotContain("Text=\"刀装 3\"", view, StringComparison.Ordinal);
        Assert.DoesNotContain("Text=\"马匹\"", view, StringComparison.Ordinal);
        Assert.DoesNotContain("Text=\"宝物\"", view, StringComparison.Ordinal);
        Assert.Equal("0,0", Cell("Equip1"));
        Assert.Equal("1,0", Cell("Equip2"));
        Assert.Equal("2,0", Cell("Equip3"));
        Assert.Equal("0,1", Cell("Horse"));
        Assert.Equal("2,1", Cell("Treasure"));
        Assert.DoesNotContain(comboBoxes, element =>
            element.Attribute("Grid.Row")?.Value == "1" && element.Attribute("Grid.Column")?.Value == "1");
    }

    [Fact]
    public async Task 编队占位提示应随选择切换且不写入预设()
    {
        await ExtensionUiTests.Session.Dispatch(() =>
        {
            var preset = new FormationPreset();
            var model = new FormationEditorViewModel(preset, null);
            var view = new FormationEditorView { DataContext = model };
            var window = new Window { Width = 360, Height = 900, Content = view };
            try
            {
                window.Show();
                ComboBox FindChoice(string hint) => view.GetVisualDescendants().OfType<ComboBox>()
                    .Single(box => box.IsEffectivelyVisible && box.PlaceholderText == hint);

                void CheckText(ComboBox box, string expected)
                {
                    window.UpdateLayout();
                    Dispatcher.UIThread.RunJobs();
                    Assert.Contains(box.GetVisualDescendants().OfType<TextBlock>(),
                        text => text.IsEffectivelyVisible && text.Text == expected);
                }

                var sword = FindChoice("刀剑名");
                CheckText(sword, "刀剑名");
                var popup = sword.GetTemplateChildren().OfType<Popup>().Single(p => p.Name == "PART_Popup");
                Assert.True(popup.ShouldUseOverlayLayer);
                sword.ItemsSource = new[] { "厚藤四郎" };
                sword.SelectedIndex = 0;
                CheckText(sword, "厚藤四郎");
                var firstSlot = FindChoice("刀装一·无");
                Assert.Equal(firstSlot.TranslatePoint(default, view)!.Value.X, sword.TranslatePoint(default, view)!.Value.X);
                Assert.Equal(firstSlot.Bounds.Width, sword.Bounds.Width);
                foreach (var hint in new[] { "刀装一·无", "刀装二·无", "刀装三·无", "马匹·无", "宝物·无" })
                {
                    var choice = FindChoice(hint);
                    CheckText(choice, hint);
                    choice.SelectedIndex = 1;
                    CheckText(choice, (string)choice.SelectedItem!);
                    choice.SelectedIndex = 0;
                    CheckText(choice, hint);
                }

                model.SaveCommand.Execute(null);
                Assert.Equal("厚藤四郎", preset.Slots[0].Sword);
                Assert.Equal("", preset.Slots[0].Equip);
                Assert.Equal("无", preset.Slots[0].Horse);
                Assert.Equal("无", preset.Slots[0].Treasure);
            }
            finally
            {
                window.Close();
            }
        }, TestContext.Current.CancellationToken);
    }

    [Fact]
    public void 编队刀名应使用可搜索的原生下拉框()
    {
        var view = File.ReadAllText(FindFormationEditorViewPath());

        Assert.Contains("extensions:ComboBoxExtensions.CanSearch=\"True\"", view, StringComparison.Ordinal);
        Assert.Contains("extensions:ComboBoxExtensions.SearchWatermark=\"搜索刀剑名\"", view, StringComparison.Ordinal);
        Assert.DoesNotContain("AutoCompleteBox", view, StringComparison.Ordinal);
    }

    [Fact]
    public void 三种编队方式应显示对应的有效设置()
    {
        var viewModel = new FormationEditorViewModel(new FormationPreset(), null);

        Assert.Equal(0, viewModel.ModeIndex);
        Assert.Equal(FormationEditorMode.CustomMembers, viewModel.Mode);
        Assert.True(viewModel.AreSlotsVisible);
        Assert.True(viewModel.ShowPreparationOptions);
        Assert.True(viewModel.ShowSaveAfterFormation);

        viewModel.ModeIndex = 1;

        Assert.Equal(1, viewModel.ModeIndex);
        Assert.Equal(FormationEditorMode.UseRecord, viewModel.Mode);
        Assert.False(viewModel.AreSlotsVisible);
        Assert.True(viewModel.ShowPreparationOptions);
        Assert.False(viewModel.ShowSaveAfterFormation);

        viewModel.ModeIndex = 2;

        Assert.Equal(2, viewModel.ModeIndex);
        Assert.Equal(FormationEditorMode.SaveRecord, viewModel.Mode);
        Assert.False(viewModel.AreSlotsVisible);
        Assert.False(viewModel.ShowPreparationOptions);
        Assert.False(viewModel.ShowSaveAfterFormation);

        viewModel.ModeIndex = 0;
        viewModel.SaveGameFormationRecordAfterFormation = true;

        Assert.Equal(0, viewModel.ModeIndex);
        Assert.True(viewModel.ShowSaveAfterFormation);
    }

    [Fact]
    public void 保存预设应把编队方式写回原有记录字段()
    {
        var usePreset = new FormationPreset();
        var useViewModel = new FormationEditorViewModel(usePreset, null)
        {
            ModeIndex = 1,
            SaveGameFormationRecordAfterFormation = true,
        };

        useViewModel.SaveCommand.Execute(null);

        Assert.True(usePreset.UseGameFormationRecordOnly);
        Assert.False(usePreset.SaveGameFormationRecordOnly);
        Assert.False(usePreset.SaveGameFormationRecordAfterFormation);

        var savePreset = new FormationPreset();
        var saveViewModel = new FormationEditorViewModel(savePreset, null)
        {
            ModeIndex = 2,
            SaveGameFormationRecordAfterFormation = true,
        };

        saveViewModel.SaveCommand.Execute(null);

        Assert.False(savePreset.UseGameFormationRecordOnly);
        Assert.True(savePreset.SaveGameFormationRecordOnly);
        Assert.False(savePreset.SaveGameFormationRecordAfterFormation);

        var customPreset = new FormationPreset();
        var customViewModel = new FormationEditorViewModel(customPreset, null)
        {
            SaveGameFormationRecordAfterFormation = true,
        };

        customViewModel.SaveCommand.Execute(null);

        Assert.False(customPreset.UseGameFormationRecordOnly);
        Assert.False(customPreset.SaveGameFormationRecordOnly);
        Assert.True(customPreset.SaveGameFormationRecordAfterFormation);
    }

    [Fact]
    public void 同一时刻只应展开一个号位并定位首个未配置位置()
    {
        var preset = new FormationPreset();
        preset.EnsureSlots();
        preset.Slots[0].Sword = "三日月宗近";
        var viewModel = new FormationEditorViewModel(preset, null);

        Assert.False(viewModel.Slots[0].IsExpanded);
        Assert.True(viewModel.Slots[1].IsExpanded);
        Assert.Equal(1, viewModel.Slots.Count(slot => slot.IsExpanded));

        viewModel.Slots[3].IsExpanded = true;

        Assert.False(viewModel.Slots[1].IsExpanded);
        Assert.True(viewModel.Slots[3].IsExpanded);
        Assert.Equal(1, viewModel.Slots.Count(slot => slot.IsExpanded));
    }

    [Fact]
    public void 选定刀剑后才显示后续装备字段()
    {
        var viewModel = new FormationEditorViewModel(new FormationPreset(), null);
        var slot = viewModel.Slots[0];

        Assert.False(slot.IsSwordSelected);
        Assert.Equal("未选择刀剑", slot.SwordDisplay);
        Assert.Equal("选择刀剑后配置装备", slot.DetailText);
        Assert.DoesNotContain("马匹", slot.DetailText, StringComparison.Ordinal);
        Assert.DoesNotContain("宝物", slot.DetailText, StringComparison.Ordinal);
        Assert.DoesNotContain("刀装", slot.DetailText, StringComparison.Ordinal);

        slot.Sword = "鬼丸国广";
        slot.Horse = "王庭";
        slot.Treasure = "曜变天目";
        slot.Equip1 = "精锐兵";

        Assert.True(slot.IsSwordSelected);
        Assert.Contains("鬼丸国广", slot.SwordDisplay, StringComparison.Ordinal);
        Assert.Contains("王庭", slot.DetailText, StringComparison.Ordinal);
        Assert.Contains("曜变天目", slot.DetailText, StringComparison.Ordinal);
        Assert.Contains("精锐兵", slot.DetailText, StringComparison.Ordinal);
        Assert.Equal("王庭 · 曜变天目 · 精锐兵", slot.DetailText);
        Assert.DoesNotContain("马匹", slot.DetailText, StringComparison.Ordinal);
        Assert.DoesNotContain("宝物", slot.DetailText, StringComparison.Ordinal);
        Assert.DoesNotContain("刀装", slot.DetailText, StringComparison.Ordinal);
    }

    [Fact]
    public void 马匹选项应包含图片中的全部马匹()
    {
        Assert.Equal(
            [
                "无", "王庭", "三国黑", "松风", "小云雀", "高楯黑", "花柑子", "青海波", "望月", "白毛", "鹿毛", "青毛",
                "绝影", "赤兔", "乌雉", "的卢", "汗血", "驿骝", "青骢", "汗血・新春", "赤兔・新春", "超影・新春",
                "踏雪乌骓", "爪黄飞电", "照夜玉狮子", "翻羽", "超光", "超影", "霜华", "牛牛号", "祝一号", "祝二号",
                "祝三号", "祝四号", "祝五号", "祝六号", "祝七号", "祝八号", "祝九号", "祝十号", "祝十一号"
            ],
            FormationOptions.HorseOptions);
    }

    [Fact]
    public void 宝物选项应包含无和七个宝物名称()
    {
        Assert.Equal(
            ["无", "曜变天目", "狮子螺钿鞍", "南蛮胴具足", "锷・月下梅树透图", "锷・双鹤图", "三所物・菊", "三所物・狮子"],
            FormationOptions.TreasureOptions);
    }

    [Fact]
    public void 宝物无选项应转换为空值()
    {
        Assert.Equal("", FormationOptions.ToOcrTreasureName("无"));
    }

    [Theory]
    [InlineData("曜变天目", "变天目")]
    [InlineData("狮子螺钿鞍", "狮子螺")]
    [InlineData("南蛮胴具足", "南蛮")]
    [InlineData("锷・月下梅树透图", "月下")]
    [InlineData("锷・双鹤图", "双鹤")]
    [InlineData("三所物・菊", "三所物菊")]
    [InlineData("三所物・狮子", "三所物狮")]
    public void 宝物显示名称应映射到OCR短词(string displayName, string ocrName)
    {
        Assert.Equal(ocrName, FormationOptions.ToOcrTreasureName(displayName));
    }

    [Fact]
    public void 宝物页面确认应序列化为OnlyRecOCR()
    {
        var node = new MaaNode
        {
            Name = "FormationTreasurePageConfirm",
            Recognition = "OCR",
            Expected = ["宝物"],
            OnlyRec = true,
            Roi = new List<int> { 860, 96, 49, 25 },
        };

        var json = node.ToJson();

        Assert.Contains("\"only_rec\": true", json);
        Assert.Contains("\"expected\"", json);
        Assert.Contains("宝物", json);
    }

    private static string FindFormationEditorViewPath()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var viewPath = Path.Combine(directory.FullName, "_src", "MFAAvalonia", "Views", "UserControls", "FormationEditorView.axaml");
            if (Directory.Exists(Path.Combine(directory.FullName, ".git")))
                return viewPath;
        }

        throw new DirectoryNotFoundException("找不到 FormationEditorView.axaml 所在的仓库根目录。");
    }
}
