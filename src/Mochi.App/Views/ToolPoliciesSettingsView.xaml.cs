using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;
using Mochi.Core;
using Mochi.Core.Tools;

namespace Mochi.App.Views;

public sealed partial class ToolPoliciesSettingsView : UserControl
{
    private readonly AppServices _services;
    private bool _building;

    public ToolPoliciesSettingsView(AppServices services)
    {
        _services = services;
        InitializeComponent();
        Loaded += (_, _) => BuildRows();
    }

    private static string PolicyLabel(ToolPolicyKind policy) => policy switch
    {
        ToolPolicyKind.Allow => "允许",
        ToolPolicyKind.Ask => "询问",
        ToolPolicyKind.Deny => "拒绝",
        _ => policy.ToString(),
    };

    private void BuildRows()
    {
        _building = true;
        RowsPanel.Children.Clear();
        var query = FilterBox.Text.Trim();
        var overrides = _services.PolicyStore.ListOverrides();
        ResetAllButton.IsEnabled = overrides.Count > 0;
        foreach (var descriptor in ToolCatalog.All)
        {
            if (query.Length > 0 && !descriptor.Name.Contains(query, StringComparison.OrdinalIgnoreCase) && !descriptor.Description.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var scope = descriptor.Daily && descriptor.Work ? "日常/工作" : descriptor.Work ? "仅工作" : "仅日常";
            var suffix = descriptor.PathSensitive ? " · 路径边界" : "";
            AddRow(descriptor.Name, $"{descriptor.Description}（{scope}，默认{PolicyLabel(descriptor.DefaultPolicy)}{suffix}）", overrides.TryGetValue(descriptor.Name, out var value) ? value : null);
        }

        foreach (var (name, value) in overrides.Where(item => ToolCatalog.Find(item.Key) is null).OrderBy(item => item.Key))
        {
            var description = $"动态工具（默认{PolicyLabel(ToolPolicyKind.Ask)}）";
            if (query.Length > 0 && !name.Contains(query, StringComparison.OrdinalIgnoreCase) && !description.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            AddRow(name, description, value);
        }

        if (RowsPanel.Children.Count == 0)
        {
            RowsPanel.Children.Add(new TextBlock { Text = "没有找到匹配的工具。", FontSize = 12, Opacity = 0.65 });
        }

        _building = false;
    }

    private async void ResetAll_Click(object sender, RoutedEventArgs e)
    {
        var overrides = _services.PolicyStore.ListOverrides();
        if (overrides.Count == 0)
        {
            return;
        }

        var dialog = new ContentDialog
        {
            Title = "恢复默认工具权限",
            Content = "将清除所有工具的自定义权限（包括 MCP 等动态工具的始终允许），恢复内置默认策略。",
            PrimaryButtonText = "恢复默认",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot,
        };
        DialogTheme.Apply(dialog);
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        foreach (var name in overrides.Keys)
        {
            _services.ToolPolicies.SetOverride(name, null);
        }

        BuildRows();
        StatusBar.Severity = InfoBarSeverity.Success;
        StatusBar.Title = "";
        StatusBar.Message = "已恢复全部默认权限。";
        StatusBar.IsOpen = true;
    }

    private void Filter_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (IsLoaded)
        {
            BuildRows();
        }
    }

    private void AddRow(string name, string description, ToolPolicyKind? current)
    {
        var left = new StackPanel { Spacing = 2 };
        left.Children.Add(new TextBlock { Text = name, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        left.Children.Add(new TextBlock { Text = description, FontSize = 12, Opacity = 0.65, TextWrapping = TextWrapping.Wrap });
        var combo = new ComboBox { Width = 150, VerticalAlignment = VerticalAlignment.Center };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(combo, name + " 权限");
        combo.Items.Add("默认");
        combo.Items.Add("允许");
        combo.Items.Add("询问");
        combo.Items.Add("拒绝");
        combo.SelectedIndex = current switch { ToolPolicyKind.Allow => 1, ToolPolicyKind.Ask => 2, ToolPolicyKind.Deny => 3, _ => 0 };
        combo.SelectionChanged += (_, _) =>
        {
            if (_building)
            {
                return;
            }

            ToolPolicyKind? policy = combo.SelectedIndex switch { 1 => ToolPolicyKind.Allow, 2 => ToolPolicyKind.Ask, 3 => ToolPolicyKind.Deny, _ => null };
            _services.ToolPolicies.SetOverride(name, policy);
            StatusBar.Severity = InfoBarSeverity.Success;
            StatusBar.Title = "";
            StatusBar.Message = policy is null ? $"已将 {name} 恢复为默认策略。" : $"已将 {name} 设为{PolicyLabel(policy.Value)}。";
            StatusBar.IsOpen = true;
        };
        var row = new Grid { ColumnSpacing = 12 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(left, 0);
        Grid.SetColumn(combo, 1);
        row.Children.Add(left);
        row.Children.Add(combo);
        RowsPanel.Children.Add(row);
    }
}
