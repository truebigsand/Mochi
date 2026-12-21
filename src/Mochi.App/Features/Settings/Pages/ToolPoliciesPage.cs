using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Common;
using Mochi.Core.Domain;

namespace Mochi.App.Features.Settings.Pages;

public sealed class ToolPoliciesPage : UserControl, IDisposable
{
    private readonly AppHost _host;
    private readonly ToolPoliciesPageViewModel _vm;
    private readonly Debouncer _searchDebouncer;
    private readonly TextBox _searchBox = new() { PlaceholderText = "搜索工具名或描述…", Width = 240 };
    private readonly ComboBox _riskCombo = new() { Width = 128 };
    private readonly ComboBox _catCombo = new() { Width = 136 };
    private readonly StackPanel _listPanel = new() { Spacing = 6 };

    public ToolPoliciesPage(AppHost host)
    {
        _host = host;
        _vm = new ToolPoliciesPageViewModel(host.ToolPolicies);
        _searchDebouncer = new Debouncer(150, host.Dispatcher);
        var theme = host.Theme;

        _riskCombo.Items.Add(new ComboBoxItem { Content = "全部风险", Tag = "" });
        _riskCombo.Items.Add(new ComboBoxItem { Content = "低风险", Tag = "Low" });
        _riskCombo.Items.Add(new ComboBoxItem { Content = "中风险", Tag = "Medium" });
        _riskCombo.Items.Add(new ComboBoxItem { Content = "高风险", Tag = "High" });
        _riskCombo.SelectedIndex = 0;

        _catCombo.Items.Add(new ComboBoxItem { Content = "全部分类", Tag = "" });
        foreach (var cat in Enum.GetValues<ToolCategory>())
        {
            _catCombo.Items.Add(new ComboBoxItem { Content = AppUtilities.CategoryLabel(cat), Tag = cat.ToString() });
        }

        _catCombo.SelectedIndex = 0;

        _searchBox.TextChanged += (_, _) =>
        {
            var query = _searchBox.Text;
            _searchDebouncer.Schedule(() =>
            {
                _vm.SearchQuery = query;
                Refresh();
            });
        };
        _riskCombo.SelectionChanged += (_, _) =>
        {
            _vm.RiskFilter = (_riskCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
            Refresh();
        };
        _catCombo.SelectionChanged += (_, _) =>
        {
            _vm.CategoryFilter = (_catCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
            Refresh();
        };

        var resetBtn = SettingsUi.MakeButton("重置全部为默认", "DangerButtonStyle", () =>
        {
            _vm.ClearAllOverrides();
            Refresh();
        });

        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        toolbar.Children.Add(_searchBox);
        toolbar.Children.Add(_riskCombo);
        toolbar.Children.Add(_catCombo);
        toolbar.Children.Add(resetBtn);

        Content = SettingsUi.BuildPage(
            "工具策略",
            "控制内置工具的默认授权行为；路径敏感工具即使自动允许，访问允许根目录之外时仍会触发询问。",
            theme,
            toolbar,
            SettingsUi.Card(theme, _listPanel));

        Refresh();
    }

    public void Dispose()
    {
        _searchDebouncer.Dispose();
        _vm.Dispose();
    }

    private void Refresh()
    {
        var theme = _host.Theme;
        _listPanel.Children.Clear();
        foreach (var (tool, currentOverride) in _vm.Query())
        {
            var captured = tool;
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            row.Children.Add(new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    new TextBlock { Text = $"{captured.Name}  ·  {AppUtilities.CategoryLabel(captured.Category)}  ·  {AppUtilities.RiskLabel(captured.Risk)}", FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = theme.Brush("MochiTextBrush") },
                    new TextBlock { Text = captured.Description, FontSize = 12, Foreground = theme.Brush("MochiTextMutedBrush") },
                },
            });

            var combo = new ComboBox { Width = 148, FontSize = 12 };
            combo.Items.Add(new ComboBoxItem { Content = $"默认（{AppUtilities.PolicyLabel(captured.DefaultPolicy)}）", Tag = "default" });
            combo.Items.Add(new ComboBoxItem { Content = "自动允许", Tag = "Allow" });
            combo.Items.Add(new ComboBoxItem { Content = "每次询问", Tag = "Ask" });
            combo.Items.Add(new ComboBoxItem { Content = "禁止调用", Tag = "Deny" });
            combo.SelectedIndex = currentOverride switch
            {
                ToolPolicy.Allow => 1,
                ToolPolicy.Ask => 2,
                ToolPolicy.Deny => 3,
                _ => 0,
            };
            combo.SelectionChanged += (_, _) =>
            {
                var tag = (combo.SelectedItem as ComboBoxItem)?.Tag as string;
                ToolPolicy? policy = tag switch
                {
                    "Allow" => ToolPolicy.Allow,
                    "Ask" => ToolPolicy.Ask,
                    "Deny" => ToolPolicy.Deny,
                    _ => null,
                };
                _vm.SetOverride(captured.Name, policy);
            };
            Grid.SetColumn(combo, 1);
            row.Children.Add(combo);

            _listPanel.Children.Add(SettingsUi.ListItemCard(theme, row, 14, 10));
        }
    }
}
