using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;
using Mochi.Core.Domain;
using Mochi.Core.Storage;

namespace Mochi.App.Features.Settings.Pages;

public sealed class McpPage : UserControl
{
    private readonly AppHost _host;
    private readonly StackPanel _listPanel = new() { Spacing = 8 };
    private readonly TextBlock _runtimeText;
    private readonly TextBox _nameBox = new() { PlaceholderText = "例如 filesystem-mcp" };
    private readonly ComboBox _transportCombo = new() { Width = 180 };
    private readonly TextBox _targetBox = new() { PlaceholderText = "stdio 命令 或 http(s):// URL" };
    private readonly TextBox _argsBox = new() { PlaceholderText = "stdio 参数（空格分隔，可选）" };
    private readonly TextBox _autoAllowBox = new() { PlaceholderText = "免审批工具名（逗号分隔，可选）" };
    private readonly TextBox _importBox = new() { PlaceholderText = "粘贴 mcpServers JSON 配置…", AcceptsReturn = true, Height = 88, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _statusText;

    public McpPage(AppHost host)
    {
        _host = host;
        var theme = host.Theme;
        _statusText = SettingsUi.MakeStatus(theme);
        _runtimeText = new TextBlock { FontSize = 12, Foreground = theme.Brush("MochiTextSecondaryBrush"), TextWrapping = TextWrapping.Wrap };

        _transportCombo.Items.Add(new ComboBoxItem { Content = "stdio", Tag = "stdio" });
        _transportCombo.Items.Add(new ComboBoxItem { Content = "Streamable HTTP", Tag = "http" });
        _transportCombo.SelectedIndex = 0;

        var addForm = new StackPanel { Spacing = 10 };
        addForm.Children.Add(SettingsUi.Field("服务名称", _nameBox, theme));
        addForm.Children.Add(SettingsUi.Field("传输方式", _transportCombo, theme));
        addForm.Children.Add(SettingsUi.Field("命令或 URL", _targetBox, theme));
        addForm.Children.Add(SettingsUi.Field("参数", _argsBox, theme));
        addForm.Children.Add(SettingsUi.Field("免审批工具", _autoAllowBox, theme));
        addForm.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                SettingsUi.MakeButton("添加 MCP 服务", "PrimaryButtonStyle", AddServer),
                SettingsUi.MakeButton("立即重连刷新", "OutlineButtonStyle", async () => await RefreshRuntimeAsync()),
                _statusText,
            },
        });

        var importCard = new StackPanel { Spacing = 8 };
        importCard.Children.Add(SettingsUi.Field("批量导入 JSON", _importBox, theme, "兼容标准 mcpServers JSON 结构。"));
        importCard.Children.Add(SettingsUi.MakeButton("导入配置", "OutlineButtonStyle", ImportJson));

        Content = SettingsUi.BuildPage(
            "MCP 服务",
            "管理外部 Model Context Protocol 工具扩展，支持 stdio 与 Streamable HTTP。",
            theme,
            SettingsUi.Card(theme, _runtimeText),
            SettingsUi.Card(theme, _listPanel),
            SettingsUi.Card(theme, addForm),
            SettingsUi.Card(theme, importCard));

        RefreshList();
        UpdateRuntimeSummary();
    }

    private void RefreshList()
    {
        var theme = _host.Theme;
        _listPanel.Children.Clear();
        var items = _host.McpServers.List();
        if (items.Count == 0)
        {
            _listPanel.Children.Add(new TextBlock { Text = "尚未配置 MCP 服务。", FontSize = 12.5, Foreground = theme.Brush("MochiTextMutedBrush") });
            return;
        }

        foreach (var record in items)
        {
            var captured = record;
            var resolved = _host.McpServers.Resolve(captured);
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var detail = captured.Transport == "stdio" ? $"{captured.Command} {string.Join(" ", resolved.Args)}" : captured.Url ?? "";
            var info = new StackPanel { Spacing = 2 };
            info.Children.Add(new TextBlock { Text = $"{captured.Name} · {captured.Transport}", FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = theme.Brush("MochiTextBrush") });
            info.Children.Add(new TextBlock { Text = detail, FontSize = 11.5, Foreground = theme.Brush("MochiTextMutedBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
            if (resolved.Warnings is { Count: > 0 })
            {
                info.Children.Add(new TextBlock { Text = string.Join("；", resolved.Warnings), FontSize = 11.5, Foreground = theme.Brush("MochiDangerBrush"), TextWrapping = TextWrapping.Wrap });
            }

            row.Children.Add(info);

            var toggle = new CheckBox { Content = "启用", IsChecked = captured.Enabled, VerticalAlignment = VerticalAlignment.Center };
            toggle.Click += (_, _) =>
            {
                _host.McpServers.Update(captured.Id, captured.Name, captured.Transport, captured.Command, resolved.Args, captured.Url, resolved.Headers, resolved.Env, toggle.IsChecked == true, resolved.AutoAllowTools);
            };
            var del = SettingsUi.MakeButton("删除", "DangerButtonStyle", () =>
            {
                _host.McpServers.Delete(captured.Id);
                RefreshList();
            });

            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            actions.Children.Add(toggle);
            actions.Children.Add(del);
            Grid.SetColumn(actions, 1);
            row.Children.Add(actions);

            _listPanel.Children.Add(new Border
            {
                Background = theme.Brush("MochiSurfaceAltBrush"),
                BorderBrush = theme.Brush("MochiBorderBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 8, 12, 8),
                Child = row,
            });
        }
    }

    private void UpdateRuntimeSummary()
    {
        var toolCount = _host.Mcp.Tools.Count;
        var errors = _host.Mcp.Errors;
        _runtimeText.Text = errors.Count == 0
            ? $"当前已加载 {toolCount} 个 MCP 工具，无连接错误。"
            : $"当前已加载 {toolCount} 个 MCP 工具；最近错误：{string.Join(" | ", errors)}";
        _runtimeText.Foreground = _host.Theme.Brush(errors.Count == 0 ? "MochiSuccessBrush" : "MochiWarningBrush");
    }

    private void AddServer()
    {
        var transport = (_transportCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "stdio";
        var target = _targetBox.Text.Trim();
        var args = _argsBox.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var autoAllow = _autoAllowBox.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        try
        {
            _host.McpServers.Add(
                _nameBox.Text,
                transport,
                transport == "stdio" ? target : null,
                transport == "stdio" ? args : null,
                transport == "http" ? target : null,
                null,
                null,
                enabled: true,
                autoAllow);
            _nameBox.Text = "";
            _targetBox.Text = "";
            _argsBox.Text = "";
            _autoAllowBox.Text = "";
            ShowStatus("已保存，点击「立即重连刷新」生效。", false);
            RefreshList();
        }
        catch (Exception ex)
        {
            ShowStatus(ex.Message, true);
        }
    }

    private void ImportJson()
    {
        try
        {
            var entries = McpJsonImporter.Parse(_importBox.Text);
            var added = _host.McpServers.ImportMany(entries);
            _importBox.Text = "";
            ShowStatus($"已导入 {added.Count} 个 MCP 服务。", false);
            RefreshList();
        }
        catch (Exception ex)
        {
            ShowStatus(ex.Message, true);
        }
    }

    private async Task RefreshRuntimeAsync()
    {
        ShowStatus("正在连接 MCP 服务…", false);
        await _host.RefreshMcpAsync();
        UpdateRuntimeSummary();
        ShowStatus("刷新完成。", false);
    }

    private void ShowStatus(string text, bool isError)
    {
        _statusText.Text = text;
        _statusText.Foreground = _host.Theme.Brush(isError ? "MochiDangerBrush" : "MochiSuccessBrush");
    }
}
