using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Mochi.App.Features.Settings.Pages;
using Mochi.App.Services;

namespace Mochi.App.Features.Settings;

public sealed partial class SettingsShellView : UserControl
{
    private readonly AppHost _host;
    private readonly Window _ownerWindow;
    private readonly Dictionary<string, Button> _navButtons = new(StringComparer.Ordinal);
    private string _activeSection = "appearance";

    private static readonly (string Group, (string Key, string Glyph, string Label)[] Items)[] Groups =
    [
        ("常规", [
            ("appearance", "\uE790", "外观与交互"),
            ("overlay", "\uE8A7", "悬浮窗与常驻"),
        ]),
        ("模型与扩展", [
            ("models", "\uE950", "模型提供方"),
            ("search", "\uE721", "联网搜索"),
            ("mcp", "\uE968", "MCP 服务"),
            ("templates", "\uE716", "子代理模板"),
            ("slash", "\uE756", "斜杠指令"),
        ]),
        ("安全与数据", [
            ("workspace", "\uE8F4", "工作区与遥测"),
            ("policies", "\uE72E", "工具策略"),
            ("data", "\uE8B7", "数据与备份"),
        ]),
    ];

    public SettingsShellView(AppHost host, Window ownerWindow)
    {
        _host = host;
        _ownerWindow = ownerWindow;
        InitializeComponent();
        BuildNav();
        ApplyChrome();
        _host.Theme.ThemeChanged += OnThemeChanged;
        SelectSection(_host.Settings.Get(Mochi.Core.Storage.SettingKeys.SettingsSection, "appearance"));
    }

    public void SelectSection(string key)
    {
        _activeSection = key;
        _host.Settings.Set(Mochi.Core.Storage.SettingKeys.SettingsSection, key);
        PageHost.Content = CreatePage(key);
        UpdateNavStyles();
    }

    private UIElement CreatePage(string key) => key switch
    {
        "models" => new ModelsPage(_host),
        "search" => new SearchPage(_host),
        "mcp" => new McpPage(_host),
        "templates" => new TemplatesPage(_host),
        "slash" => new SlashCommandsPage(_host),
        "workspace" => new WorkspaceRulesPage(_host, _ownerWindow),
        "policies" => new ToolPoliciesPage(_host),
        "overlay" => new OverlayStartupPage(_host),
        "data" => new DataPage(_host, _ownerWindow),
        _ => new AppearancePage(_host),
    };

    private void BuildNav()
    {
        NavPanel.Children.Clear();
        _navButtons.Clear();

        foreach (var (group, items) in Groups)
        {
            NavPanel.Children.Add(new TextBlock
            {
                Text = group,
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = _host.Theme.Brush("MochiTextMutedBrush"),
                Margin = new Thickness(10, 10, 0, 3),
            });

            foreach (var (key, glyph, label) in items)
            {
                var captured = key;
                var btn = new Button
                {
                    Style = Application.Current.Resources["NavButtonStyle"] as Style,
                    Content = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 8,
                        Children =
                        {
                            new FontIcon { Glyph = glyph, FontSize = 13 },
                            new TextBlock { Text = label, FontSize = 13 },
                        },
                    },
                };
                btn.Click += (_, _) => SelectSection(captured);
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(btn, label);
                _navButtons[key] = btn;
                NavPanel.Children.Add(btn);
            }
        }
    }

    private void UpdateNavStyles()
    {
        foreach (var (key, btn) in _navButtons)
        {
            var active = key == _activeSection;
            btn.Style = Application.Current.Resources[active ? "NavButtonActiveStyle" : "NavButtonStyle"] as Style;
        }
    }

    private void OnBackClicked(object sender, RoutedEventArgs e) => _host.Navigation.CloseSettings();

    private void ApplyChrome()
    {
        var fluent = _host.Theme.Palette == Mochi.Core.Domain.ThemePalette.Fluent;
        SidebarPane.BorderThickness = fluent ? new Thickness(0) : new Thickness(0, 0, 1, 0);
        ContentFrame.CornerRadius = fluent ? new CornerRadius(8, 0, 0, 0) : new CornerRadius(0);
        ContentFrame.BorderThickness = fluent ? new Thickness(1, 1, 0, 0) : new Thickness(0);
    }

    private void OnThemeChanged() => DispatcherQueue.TryEnqueue(() =>
    {
        ApplyChrome();
        UpdateNavStyles();
        // 仅外观页在切换主题后刷新选中边框，其余设置页依靠画刷原地换色保留表单输入。
        if (_activeSection == "appearance")
        {
            PageHost.Content = CreatePage(_activeSection);
        }
    });
}
