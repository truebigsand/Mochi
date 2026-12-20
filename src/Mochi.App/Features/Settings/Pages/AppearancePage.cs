using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Mochi.App.Services;
using Mochi.App.Theme;
using Mochi.Core.Domain;
using Mochi.Core.Storage;

namespace Mochi.App.Features.Settings.Pages;

public sealed class AppearancePage : UserControl
{
    public AppearancePage(AppHost host)
    {
        var theme = host.Theme;

        var paletteRow = new Grid { ColumnSpacing = 12 };
        paletteRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        paletteRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        paletteRow.Children.Add(MakePaletteCard(host, ThemePalette.Neutral, "中性石墨", "冷炭黑 / 温润米白，克制生产力界面"));
        var mochiCard = MakePaletteCard(host, ThemePalette.Mochi, "麻薯粉", "柔和粉白 / 暖炭底色，可选温润风格");
        Grid.SetColumn(mochiCard, 1);
        paletteRow.Children.Add(mochiCard);

        var modeCombo = new ComboBox { Width = 300 };
        modeCombo.Items.Add(new ComboBoxItem { Content = "跟随系统", Tag = ThemeMode.System });
        modeCombo.Items.Add(new ComboBoxItem { Content = "浅色", Tag = ThemeMode.Light });
        modeCombo.Items.Add(new ComboBoxItem { Content = "深色", Tag = ThemeMode.Dark });
        modeCombo.SelectedIndex = theme.Mode switch
        {
            ThemeMode.Light => 1,
            ThemeMode.Dark => 2,
            _ => 0,
        };
        modeCombo.SelectionChanged += (_, _) =>
        {
            if (modeCombo.SelectedItem is ComboBoxItem { Tag: ThemeMode mode })
            {
                theme.SetMode(mode);
            }
        };

        var sendCombo = new ComboBox { Width = 300 };
        sendCombo.Items.Add(new ComboBoxItem { Content = "Enter 发送（Shift+Enter 换行）", Tag = "enter" });
        sendCombo.Items.Add(new ComboBoxItem { Content = "Ctrl+Enter 发送（Enter 换行）", Tag = "ctrlEnter" });
        var currentSend = host.Settings.Get(SettingKeys.SendKeyMode, "enter");
        sendCombo.SelectedIndex = currentSend == "ctrlEnter" ? 1 : 0;
        sendCombo.SelectionChanged += (_, _) =>
        {
            if (sendCombo.SelectedItem is ComboBoxItem { Tag: string tag })
            {
                host.Settings.Set(SettingKeys.SendKeyMode, tag);
            }
        };

        Content = SettingsUi.BuildPage(
            "外观与交互",
            "配色与明暗模式立即生效并保存到本地。",
            theme,
            SettingsUi.Card(theme, new StackPanel
            {
                Spacing = 12,
                Children =
                {
                    new TextBlock { Text = "主题配色", FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = theme.Brush("MochiTextBrush") },
                    paletteRow,
                },
            }),
            SettingsUi.Card(theme, new StackPanel
            {
                Spacing = 14,
                Children =
                {
                    SettingsUi.Field("明暗模式", modeCombo, theme),
                    SettingsUi.Field("消息发送快捷键", sendCombo, theme),
                },
            }));
    }

    private static Button MakePaletteCard(AppHost host, ThemePalette palette, string title, string desc)
    {
        var theme = host.Theme;
        var selected = theme.Palette == palette;
        var sampleLight = PaletteDefinitions.Resolve(palette, isDark: false);
        var sampleDark = PaletteDefinitions.Resolve(palette, isDark: true);

        var swatches = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var color in new[] { sampleLight.WindowBg, sampleLight.Surface, sampleLight.Accent, sampleDark.WindowBg, sampleDark.Accent })
        {
            swatches.Children.Add(new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(color),
                BorderBrush = theme.Brush("MochiBorderStrongBrush"),
                BorderThickness = new Thickness(1),
            });
        }

        var btn = new Button
        {
            Style = Application.Current.Resources["OutlineButtonStyle"] as Style,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Background = selected ? theme.Brush("MochiSurfaceAltBrush") : theme.Brush("MochiSurfaceBrush"),
            BorderBrush = selected ? theme.Brush("MochiAccentBrush") : theme.Brush("MochiBorderBrush"),
            BorderThickness = new Thickness(selected ? 2 : 1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 12, 14, 12),
            Content = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    swatches,
                    new TextBlock { Text = selected ? $"{title}（当前）" : title, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = theme.Brush("MochiTextBrush") },
                    new TextBlock { Text = desc, FontSize = 11.5, Foreground = theme.Brush("MochiTextMutedBrush"), TextWrapping = TextWrapping.Wrap },
                },
            },
        };
        btn.Click += (_, _) => theme.SetPalette(palette);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(btn, title);
        return btn;
    }
}
