using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Mochi.App.Theme;
using Mochi.Core.Domain;
using Mochi.Core.Storage;

namespace Mochi.App.Features.Settings.Pages;

public sealed class AppearancePage : UserControl
{
    private readonly AppHost _host;
    private readonly List<(ThemePalette Palette, string Title, Button Button, TextBlock TitleBlock)> _paletteCards = [];

    public AppearancePage(AppHost host)
    {
        _host = host;
        var theme = host.Theme;

        var paletteRow = new Grid { ColumnSpacing = 12 };
        paletteRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        paletteRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        paletteRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        paletteRow.Children.Add(MakePaletteCard(ThemePalette.Neutral, "中性石墨", "冷炭黑 / 温润米白，克制生产力界面"));
        var mochiCard = MakePaletteCard(ThemePalette.Mochi, "麻薯粉", "柔和粉白 / 暖炭底色，可选温润风格");
        Grid.SetColumn(mochiCard, 1);
        paletteRow.Children.Add(mochiCard);
        var fluentCard = MakePaletteCard(ThemePalette.Fluent, "原生 WinUI 3", "跟随系统强调色与 Win11 Fluent 材质");
        Grid.SetColumn(fluentCard, 2);
        paletteRow.Children.Add(fluentCard);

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
                    new TextBlock { Text = "主题配色", FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = theme.Brush("MochiTextBrush") },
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

    public void RefreshPaletteSelection()
    {
        var active = _host.Theme.Palette;
        foreach (var (palette, title, button, titleBlock) in _paletteCards)
        {
            var selected = palette == active;
            button.Style = Application.Current.Resources[selected ? "PaletteCardActiveStyle" : "PaletteCardStyle"] as Style;
            titleBlock.Text = selected ? $"{title}（当前）" : title;
        }
    }

    private Button MakePaletteCard(ThemePalette palette, string title, string desc)
    {
        var theme = _host.Theme;
        var selected = theme.Palette == palette;
        var sampleLight = theme.PreviewPalette(palette, isDark: false);
        var sampleDark = theme.PreviewPalette(palette, isDark: true);

        var swatches = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        foreach (var color in new[] { sampleLight.WindowBg, sampleLight.Surface, sampleLight.Accent, sampleDark.WindowBg, sampleDark.Accent })
        {
            swatches.Children.Add(new Border
            {
                Width = 20,
                Height = 20,
                CornerRadius = new CornerRadius(6),
                Background = new SolidColorBrush(color),
                BorderBrush = theme.Brush("MochiBorderStrongBrush"),
                BorderThickness = new Thickness(1),
            });
        }

        var titleBlock = new TextBlock { Text = selected ? $"{title}（当前）" : title, FontSize = 14, FontWeight = FontWeights.SemiBold };
        var btn = new Button
        {
            Style = Application.Current.Resources[selected ? "PaletteCardActiveStyle" : "PaletteCardStyle"] as Style,
            Content = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    swatches,
                    titleBlock,
                    new TextBlock { Text = desc, FontSize = 12, Foreground = theme.Brush("MochiTextMutedBrush"), TextWrapping = TextWrapping.Wrap },
                },
            },
        };
        btn.Click += (_, _) => theme.SetPalette(palette);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(btn, title);
        _paletteCards.Add((palette, title, btn, titleBlock));
        return btn;
    }
}
