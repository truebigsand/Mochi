using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Features.Settings.Pages;
using Mochi.Core.Storage;

namespace Mochi.App.Features.Settings;

public sealed partial class SettingsShellView : UserControl
{
    private readonly AppHost _host;
    private readonly Window _ownerWindow;
    private readonly Dictionary<string, NavigationViewItem> _navItems = new(StringComparer.Ordinal);
    private string _activeSection = "appearance";
    private bool _suppressNavSelection;
    private bool _disposed;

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
        _host.Theme.ThemeChanged += OnThemeChanged;
        SelectSection(_host.Settings.Get(SettingKeys.SettingsSection, "appearance"));
    }

    public void SelectSection(string key)
    {
        var normalized = _navItems.ContainsKey(key) ? key : "appearance";
        DisposeCurrentPage();
        _activeSection = normalized;
        _host.Settings.Set(SettingKeys.SettingsSection, normalized);
        PageHost.Content = CreatePage(normalized);
        UpdateNavSelection();
    }

    public void DisposeSubscriptions()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _host.Theme.ThemeChanged -= OnThemeChanged;
        DisposeCurrentPage();
    }

    private void DisposeCurrentPage()
    {
        if (PageHost.Content is IDisposable disposable)
        {
            disposable.Dispose();
        }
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
        NavView.MenuItems.Clear();
        _navItems.Clear();

        foreach (var (group, items) in Groups)
        {
            NavView.MenuItems.Add(new NavigationViewItemHeader { Content = group });

            foreach (var (key, glyph, label) in items)
            {
                var item = new NavigationViewItem
                {
                    Tag = key,
                    Icon = new FontIcon { Glyph = glyph, FontSize = 14 },
                    Content = label,
                };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(item, label);
                _navItems[key] = item;
                NavView.MenuItems.Add(item);
            }
        }
    }

    private void UpdateNavSelection()
    {
        if (!_navItems.TryGetValue(_activeSection, out var target) || ReferenceEquals(NavView.SelectedItem, target))
        {
            return;
        }

        _suppressNavSelection = true;
        try
        {
            NavView.SelectedItem = target;
        }
        finally
        {
            _suppressNavSelection = false;
        }
    }

    private void OnNavLoaded(object sender, RoutedEventArgs e)
    {
        _host.Theme.ApplyNavigationChrome(NavView);
        UpdateNavSelection();
    }

    private void OnNavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_suppressNavSelection || args.SelectedItemContainer?.Tag is not string key)
        {
            return;
        }

        SelectSection(key);
    }

    private void OnBackClicked(object sender, RoutedEventArgs e) => _host.Navigation.CloseSettings();

    private void OnThemeChanged() => _host.Dispatcher.TryEnqueue(() =>
    {
        if (_disposed)
        {
            return;
        }

        _host.Theme.ApplyNavigationChrome(NavView);
        if (PageHost.Content is AppearancePage appearancePage)
        {
            appearancePage.RefreshPaletteSelection();
        }
    });
}
