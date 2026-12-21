using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.Core.Domain;

namespace Mochi.App.Features.Settings.Pages;

public sealed class McpPage : UserControl, IDisposable
{
    private readonly AppHost _host;
    private readonly McpPageViewModel _vm;
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly StackPanel _listPanel = new() { Spacing = 8 };
    private readonly TextBlock _runtimeText;
    private readonly TextBox _nameBox = new() { PlaceholderText = "例如 filesystem-mcp" };
    private readonly ComboBox _transportCombo = new() { Width = 180 };
    private readonly TextBox _targetBox = new() { PlaceholderText = "stdio 命令" };
    private readonly TextBox _argsBox = new() { PlaceholderText = "stdio 参数（支持引号包裹含空格路径，可选）" };
    private readonly StackPanel _argsField;
    private readonly TextBox _autoAllowBox = new() { PlaceholderText = "免审批工具名（逗号分隔，可选）" };
    private readonly TextBox _importBox = new() { PlaceholderText = "粘贴 mcpServers JSON 配置…", AcceptsReturn = true, Height = 88, TextWrapping = TextWrapping.Wrap };
    private readonly Button _refreshButton;
    private readonly Button _saveButton;
    private readonly TextBlock _statusText;
    private bool _disposed;

    public McpPage(AppHost host)
    {
        _host = host;
        _vm = new McpPageViewModel(host.McpServers, host.Mcp);
        _vm.PropertyChanged += OnViewModelPropertyChanged;
        var theme = host.Theme;
        _statusText = SettingsUi.MakeStatus(theme);
        _runtimeText = new TextBlock { FontSize = 12, Foreground = theme.Brush("MochiTextSecondaryBrush"), TextWrapping = TextWrapping.Wrap };

        _transportCombo.Items.Add(new ComboBoxItem { Content = "stdio", Tag = "stdio" });
        _transportCombo.Items.Add(new ComboBoxItem { Content = "Streamable HTTP", Tag = "http" });
        _transportCombo.SelectedIndex = 0;
        _transportCombo.SelectionChanged += (_, _) => UpdateTransportFields();

        _refreshButton = SettingsUi.MakeButton("立即重连刷新", "OutlineButtonStyle", RefreshRuntimeAsync, _statusText, theme);
        _saveButton = SettingsUi.MakeButton("保存 MCP 服务", "PrimaryButtonStyle", SaveServer);
        _argsField = SettingsUi.Field("参数", _argsBox, theme);

        var addForm = new StackPanel { Spacing = 10 };
        addForm.Children.Add(SettingsUi.Field("服务名称", _nameBox, theme));
        addForm.Children.Add(SettingsUi.Field("传输方式", _transportCombo, theme));
        addForm.Children.Add(SettingsUi.Field("命令或 URL", _targetBox, theme));
        addForm.Children.Add(_argsField);
        addForm.Children.Add(SettingsUi.Field("免审批工具", _autoAllowBox, theme));
        addForm.Children.Add(SettingsUi.ActionBarWithStatus(
            _statusText,
            _saveButton,
            SettingsUi.MakeButton("重置表单", "OutlineButtonStyle", ClearForm),
            _refreshButton));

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

        UpdateTransportFields();
        RefreshList();
        UpdateRuntimeSummary();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _disposeCts.Cancel();
        _disposeCts.Dispose();
        _vm.PropertyChanged -= OnViewModelPropertyChanged;
        _vm.Dispose();
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        if (e.PropertyName is nameof(McpPageViewModel.StatusMessage) or nameof(McpPageViewModel.StatusIsError))
        {
            SettingsUi.ShowStatus(_statusText, _host.Theme, _vm.StatusMessage, _vm.StatusIsError);
        }
        else if (e.PropertyName == nameof(McpPageViewModel.IsRefreshing))
        {
            _refreshButton.IsEnabled = !_vm.IsRefreshing;
        }
        else if (e.PropertyName == nameof(McpPageViewModel.EditingId))
        {
            _saveButton.Content = _vm.EditingId is null ? "保存 MCP 服务" : "更新 MCP 服务";
        }
    }

    private void UpdateTransportFields()
    {
        var isHttp = ((_transportCombo.SelectedItem as ComboBoxItem)?.Tag as string) == "http";
        _argsField.Visibility = isHttp ? Visibility.Collapsed : Visibility.Visible;
        _targetBox.PlaceholderText = isHttp ? "http(s):// MCP 服务 URL" : "stdio 启动命令";
    }

    private void RefreshList()
    {
        var theme = _host.Theme;
        _listPanel.Children.Clear();
        var items = _vm.ListServers();
        if (items.Count == 0)
        {
            _listPanel.Children.Add(new TextBlock { Text = "尚未配置 MCP 服务。", FontSize = 13, Foreground = theme.Brush("MochiTextMutedBrush") });
            return;
        }

        foreach (var record in items)
        {
            var captured = record;
            var resolved = _vm.Resolve(captured);
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var detail = captured.Transport == "stdio" ? $"{captured.Command} {string.Join(" ", resolved.Args)}" : captured.Url ?? "";
            var info = new StackPanel { Spacing = 2 };
            info.Children.Add(new TextBlock { Text = $"{captured.Name} · {captured.Transport}", FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = theme.Brush("MochiTextBrush") });
            info.Children.Add(new TextBlock { Text = detail, FontSize = 12, Foreground = theme.Brush("MochiTextMutedBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
            if (resolved.Warnings is { Count: > 0 })
            {
                info.Children.Add(new TextBlock { Text = string.Join("；", resolved.Warnings), FontSize = 12, Foreground = theme.Brush("MochiDangerBrush"), TextWrapping = TextWrapping.Wrap });
            }

            row.Children.Add(info);

            var toggle = new CheckBox { Content = "启用", IsChecked = captured.Enabled, VerticalAlignment = VerticalAlignment.Center };
            toggle.Click += (_, _) =>
            {
                var desired = toggle.IsChecked == true;
                if (!_vm.SetEnabled(captured.Id, desired))
                {
                    toggle.IsChecked = !desired;
                }
            };
            var edit = SettingsUi.MakeButton("编辑", "OutlineButtonStyle", () => LoadForEdit(captured, resolved));
            var del = SettingsUi.MakeButton("删除", "DangerButtonStyle", async () =>
            {
                if (XamlRoot is null) return;
                if (!await _host.Dialogs.ConfirmAsync(XamlRoot, "删除 MCP 服务", $"确定删除「{captured.Name}」吗？", "删除", "取消", danger: true))
                {
                    return;
                }

                var wasEditing = _vm.EditingId == captured.Id;
                _vm.Delete(captured.Id);
                if (wasEditing)
                {
                    ClearFormInputs();
                }

                RefreshList();
            }, _statusText, theme);

            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            actions.Children.Add(toggle);
            actions.Children.Add(edit);
            actions.Children.Add(del);
            Grid.SetColumn(actions, 1);
            row.Children.Add(actions);

            _listPanel.Children.Add(SettingsUi.ListItemCard(theme, row, 14, 10));
        }
    }

    private void LoadForEdit(McpServerRecord record, McpConnectionConfig resolved)
    {
        _vm.EditingId = record.Id;
        _nameBox.Text = record.Name;
        _transportCombo.SelectedIndex = record.Transport == "http" ? 1 : 0;
        _targetBox.Text = record.Transport == "http" ? (record.Url ?? "") : (record.Command ?? "");
        _argsBox.Text = record.Transport == "stdio"
            ? string.Join(" ", resolved.Args.Select(a => a.Contains(' ') ? $"\"{a.Replace("\"", "\\\"")}\"" : a))
            : "";
        _autoAllowBox.Text = string.Join(", ", resolved.AutoAllowTools);
        UpdateTransportFields();
        _vm.SetStatus($"正在编辑：{record.Name}（已保存的请求头/环境变量将自动保留）", isError: false);
    }

    private void ClearForm()
    {
        _vm.EditingId = null;
        ClearFormInputs();
        _vm.SetStatus("", isError: false);
    }

    private void ClearFormInputs()
    {
        _nameBox.Text = "";
        _targetBox.Text = "";
        _argsBox.Text = "";
        _autoAllowBox.Text = "";
        _transportCombo.SelectedIndex = 0;
        UpdateTransportFields();
    }

    private void UpdateRuntimeSummary()
    {
        if (_disposed)
        {
            return;
        }

        var toolCount = _vm.LoadedToolCount;
        var errors = _vm.Errors;
        _runtimeText.Text = errors.Count == 0
            ? $"当前已加载 {toolCount} 个 MCP 工具，无连接错误。"
            : $"当前已加载 {toolCount} 个 MCP 工具；最近错误：{string.Join(" | ", errors)}";
        _runtimeText.Foreground = _host.Theme.Brush(errors.Count == 0 ? "MochiSuccessBrush" : "MochiWarningBrush");
    }

    private void SaveServer()
    {
        var transport = (_transportCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "stdio";
        if (_vm.TrySave(_nameBox.Text, transport, _targetBox.Text, _argsBox.Text, _autoAllowBox.Text))
        {
            ClearFormInputs();
            RefreshList();
        }
    }

    private void ImportJson()
    {
        if (_vm.TryImportJson(_importBox.Text))
        {
            _importBox.Text = "";
            RefreshList();
        }
    }

    private async Task RefreshRuntimeAsync()
    {
        await _vm.RefreshRuntimeAsync(_disposeCts.Token);
        if (!_disposed)
        {
            UpdateRuntimeSummary();
        }
    }
}
