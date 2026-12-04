using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using SukiUI;
using SukiUI.Models;
using Xunit;

namespace Markdown.Avalonia.Html.Tests;

public sealed class ThemeSwitchTests
{
    [Fact]
    public async Task 明暗切换保留预设和自定义主题色及可选列表()
    {
        await ExtensionUiTests.Session.Dispatch(() =>
        {
            var theme = Application.Current!.Styles.OfType<SukiTheme>().Single();
            var original = theme.ActiveColorTheme;
            var baseTheme = Application.Current.RequestedThemeVariant;
            var count = theme.ColorThemes.Count;
            try
            {
                foreach (var color in new[]
                {
                    theme.ColorThemes.First(value => value.DisplayName.ToLowerInvariant() == "red"),
                    new SukiColorTheme("测试自定义", Colors.Crimson, Colors.Gold)
                })
                {
                    theme.ChangeColorTheme(color);
                    theme.ChangeBaseTheme(ThemeVariant.Dark);
                    Assert.Equal(color, theme.ActiveColorTheme);
                    theme.ChangeBaseTheme(ThemeVariant.Light);
                    Assert.Equal(color, theme.ActiveColorTheme);
                    theme.SwitchBaseTheme();
                    Assert.Equal(color, theme.ActiveColorTheme);
                    Assert.Equal(count, theme.ColorThemes.Count);
                }
            }
            finally
            {
                Application.Current.RequestedThemeVariant = baseTheme;
                if (original != null) theme.ChangeColorTheme(original);
            }
        }, TestContext.Current.CancellationToken);
    }
}
