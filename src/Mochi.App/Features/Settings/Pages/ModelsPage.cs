using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;
using Mochi.Core.Domain;
using Mochi.Core.Security;

namespace Mochi.App.Features.Settings.Pages;

public sealed class ModelsPage : UserControl
{
    private readonly AppHost _host;
    private readonly StackPanel _listPanel = new() { Spacing = 8 };
    private readonly TextBox _nameBox = new() { PlaceholderText = "例如 DeepSeek / OpenAI" };
    private readonly ComboBox _kindCombo = new() { Width = 220 };
    private readonly TextBox _baseUrlBox = new() { PlaceholderText = "https://api.openai.com/v1" };
    private readonly TextBox _modelBox = new() { PlaceholderText = "gpt-4o-mini" };
    private readonly PasswordBox _keyBox = new() { PlaceholderText = "API Key（留空表示不修改或 Ollama 免密）" };
    private readonly CheckBox _hostedSearchCheck = new() { Content = "启用提供方托管联网搜索" };
    private readonly TextBlock _statusText;
    private string? _editingId;

    public ModelsPage(AppHost host)
    {
        _host = host;
        var theme = host.Theme;
        _statusText = SettingsUi.MakeStatus(theme);

        foreach (var kind in Enum.GetValues<ProviderKind>())
        {
            _kindCombo.Items.Add(new ComboBoxItem { Content = AppUtilities.ProviderKindLabel(kind), Tag = kind });
        }

        _kindCombo.SelectedIndex = 0;

        var form = new StackPanel { Spacing = 10 };
        form.Children.Add(SettingsUi.Field("配置名称", _nameBox, theme));
        form.Children.Add(SettingsUi.Field("提供方类型", _kindCombo, theme));
        form.Children.Add(SettingsUi.Field("Base URL / 端点", _baseUrlBox, theme, "Anthropic / Gemini 可留空使用官方默认地址；OpenAI 兼容 / Azure / Ollama 必填。"));
        form.Children.Add(SettingsUi.Field("模型 / 部署名称", _modelBox, theme));
        form.Children.Add(SettingsUi.Field("API Key", _keyBox, theme, "使用 Windows DPAPI CurrentUser 加密存储。"));
        form.Children.Add(_hostedSearchCheck);

        var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        btns.Children.Add(SettingsUi.MakeButton("保存配置", "PrimaryButtonStyle", Save));
        btns.Children.Add(SettingsUi.MakeButton("重置表单", "OutlineButtonStyle", ClearForm));
        btns.Children.Add(_statusText);
        form.Children.Add(btns);

        Content = SettingsUi.BuildPage(
            "模型提供方",
            "支持 OpenAI 兼容、Azure OpenAI、Anthropic、Gemini 与 Ollama。",
            theme,
            SettingsUi.Card(theme, _listPanel),
            SettingsUi.Card(theme, form));

        RefreshList();
    }

    private void RefreshList()
    {
        var theme = _host.Theme;
        _listPanel.Children.Clear();
        var list = _host.Providers.List();
        if (list.Count == 0)
        {
            _listPanel.Children.Add(new TextBlock { Text = "尚未添加任何模型配置。", FontSize = 12.5, Foreground = theme.Brush("MochiTextMutedBrush") });
            return;
        }

        foreach (var p in list)
        {
            var captured = p;
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var title = captured.IsDefault ? $"{captured.Name}（默认）" : captured.Name;
            row.Children.Add(new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    new TextBlock { Text = title, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = theme.Brush("MochiTextBrush") },
                    new TextBlock { Text = $"{AppUtilities.ProviderKindLabel(captured.Kind)} · {captured.Model}", FontSize = 12, Foreground = theme.Brush("MochiTextMutedBrush") },
                },
            });

            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            if (!captured.IsDefault)
            {
                actions.Children.Add(SettingsUi.MakeButton("设为默认", "OutlineButtonStyle", () =>
                {
                    _host.Providers.SetDefault(captured.Id);
                    RefreshList();
                    _host.Events.Publish(new DataChangedEvent("providers"));
                }));
            }

            actions.Children.Add(SettingsUi.MakeButton("编辑", "OutlineButtonStyle", () => LoadForEdit(captured)));
            actions.Children.Add(SettingsUi.MakeButton("删除", "DangerButtonStyle", async () =>
            {
                if (XamlRoot is null) return;
                if (!await _host.Dialogs.ConfirmAsync(XamlRoot, "删除模型配置", $"确定删除「{captured.Name}」吗？", "删除", "取消", danger: true))
                {
                    return;
                }

                _host.Providers.Delete(captured.Id);
                if (_editingId == captured.Id) ClearForm();
                RefreshList();
                _host.Events.Publish(new DataChangedEvent("providers"));
            }));

            Grid.SetColumn(actions, 1);
            row.Children.Add(actions);

            _listPanel.Children.Add(new Border
            {
                Background = theme.Brush("MochiSurfaceAltBrush"),
                BorderBrush = theme.Brush(captured.IsDefault ? "MochiAccentBrush" : "MochiBorderBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 10, 12, 10),
                Child = row,
            });
        }
    }

    private void LoadForEdit(ProviderProfile p)
    {
        _editingId = p.Id;
        _nameBox.Text = p.Name;
        _kindCombo.SelectedIndex = Array.IndexOf(Enum.GetValues<ProviderKind>(), p.Kind);
        _baseUrlBox.Text = p.BaseUrl;
        _modelBox.Text = p.Model;
        _keyBox.Password = "";
        _hostedSearchCheck.IsChecked = p.HostedSearch;
        _statusText.Text = "正在编辑：" + p.Name;
        _statusText.Foreground = _host.Theme.Brush("MochiTextMutedBrush");
    }

    private void ClearForm()
    {
        _editingId = null;
        _nameBox.Text = "";
        _kindCombo.SelectedIndex = 0;
        _baseUrlBox.Text = "";
        _modelBox.Text = "";
        _keyBox.Password = "";
        _hostedSearchCheck.IsChecked = false;
        _statusText.Text = "";
    }

    private void Save()
    {
        var name = _nameBox.Text.Trim();
        var model = _modelBox.Text.Trim();
        var baseUrl = _baseUrlBox.Text.Trim();
        var kind = (_kindCombo.SelectedItem as ComboBoxItem)?.Tag as ProviderKind? ?? ProviderKind.OpenAICompatible;

        if (name.Length == 0 || model.Length == 0)
        {
            ShowStatus("请填写配置名称与模型名称。", true);
            return;
        }

        if (baseUrl.Length > 0 && !NetworkGuard.IsHttpOrHttps(baseUrl, out _))
        {
            ShowStatus("Base URL 必须是有效的 http:// 或 https:// 地址。", true);
            return;
        }

        try
        {
            if (_editingId is null)
            {
                _host.Providers.Add(name, kind, baseUrl, model, _keyBox.Password, _hostedSearchCheck.IsChecked == true);
                ShowStatus("已添加模型配置。", false);
            }
            else if (_host.Providers.Get(_editingId) is { } current)
            {
                current.Name = name;
                current.Kind = kind;
                current.BaseUrl = baseUrl;
                current.Model = model;
                current.HostedSearch = _hostedSearchCheck.IsChecked == true;
                _host.Providers.Update(current, string.IsNullOrEmpty(_keyBox.Password) ? null : _keyBox.Password);
                ShowStatus("已更新模型配置。", false);
            }

            ClearForm();
            RefreshList();
            _host.Events.Publish(new DataChangedEvent("providers"));
        }
        catch (Exception ex)
        {
            ShowStatus(ex.Message, true);
        }
    }

    private void ShowStatus(string text, bool isError)
    {
        _statusText.Text = text;
        _statusText.Foreground = _host.Theme.Brush(isError ? "MochiDangerBrush" : "MochiSuccessBrush");
    }
}
