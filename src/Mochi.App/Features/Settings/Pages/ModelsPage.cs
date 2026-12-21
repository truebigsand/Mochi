using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Common;
using Mochi.Core.Domain;
using Mochi.Core.Providers;

namespace Mochi.App.Features.Settings.Pages;

public sealed class ModelsPage : UserControl, IDisposable
{
    private readonly AppHost _host;
    private readonly ModelsPageViewModel _vm;
    private readonly StackPanel _listPanel = new() { Spacing = 8 };
    private readonly SelectorBar _modeSelectorBar = new() { HorizontalAlignment = HorizontalAlignment.Left };
    private readonly SelectorBarItem _builtinItem = new() { Text = "内置平台" };
    private readonly SelectorBarItem _customItem = new() { Text = "自定义" };
    private readonly ComboBox _presetCombo = new() { Width = 280 };
    private readonly TextBlock _presetInfoText;
    private readonly FrameworkElement _presetSection;
    private readonly FrameworkElement _customSection;
    private readonly TextBox _nameBox = new() { PlaceholderText = "例如 DeepSeek / OpenAI" };
    private readonly TextBlock _nameLabel;
    private readonly ComboBox _kindCombo = new() { Width = 220 };
    private readonly TextBox _baseUrlBox = new() { PlaceholderText = "https://api.openai.com/v1" };
    private readonly TextBlock _baseUrlHint;
    private readonly TextBox _modelBox = new() { PlaceholderText = "输入或获取模型名称" };
    private readonly Button _fetchModelsBtn;
    private readonly ComboBox _fetchedModelsCombo = new() { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = "选择已获取的模型…" };
    private readonly StackPanel _fetchedModelsPanel;
    private readonly PasswordBox _keyBox = new() { PlaceholderText = "输入 API Key" };
    private readonly TextBlock _keyHint;
    private readonly CheckBox _hostedSearchCheck = new() { Content = "启用提供方托管联网搜索" };
    private readonly TextBlock _statusText;
    private bool _suppressModeSelection;
    private bool _isBuiltinMode = true;
    private bool _suppressPresetFill;
    private bool _suppressModelPick;

    public ModelsPage(AppHost host)
    {
        _host = host;
        _vm = new ModelsPageViewModel(host.Providers, host.Events, host.Dialogs);
        _vm.PropertyChanged += OnViewModelPropertyChanged;
        var theme = host.Theme;
        _statusText = SettingsUi.MakeStatus(theme);

        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_builtinItem, "内置平台");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_customItem, "自定义");
        _modeSelectorBar.Items.Add(_builtinItem);
        _modeSelectorBar.Items.Add(_customItem);
        _modeSelectorBar.SelectionChanged += (_, _) =>
        {
            if (_suppressModeSelection || _modeSelectorBar.SelectedItem is null) return;
            var isBuiltin = ReferenceEquals(_modeSelectorBar.SelectedItem, _builtinItem);
            SetMode(isBuiltin, applyPresetDefaults: isBuiltin && _vm.EditingId is null);
        };

        foreach (var preset in ProviderPresets.All)
        {
            _presetCombo.Items.Add(preset);
        }

        _presetInfoText = new TextBlock { FontSize = 12, Foreground = theme.Brush("MochiTextMutedBrush"), TextWrapping = TextWrapping.Wrap };
        _presetCombo.SelectionChanged += (_, _) => OnPresetSelectionChanged();
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_presetCombo, "选择内置平台");
        _presetSection = new StackPanel
        {
            Spacing = 6,
            Children = { SettingsUi.Field("平台", _presetCombo, theme), _presetInfoText },
        };

        foreach (var kind in Enum.GetValues<ProviderKind>())
        {
            _kindCombo.Items.Add(new ComboBoxItem { Content = AppUtilities.ProviderKindLabel(kind), Tag = kind });
        }

        _kindCombo.SelectedIndex = 0;
        _kindCombo.SelectionChanged += (_, _) => UpdateHintsForCurrentMode();
        _baseUrlHint = new TextBlock { FontSize = 12, Foreground = theme.Brush("MochiTextMutedBrush"), TextWrapping = TextWrapping.Wrap };
        _customSection = new StackPanel
        {
            Spacing = 10,
            Visibility = Visibility.Collapsed,
            Children =
            {
                SettingsUi.Field("提供方类型", _kindCombo, theme),
                new StackPanel { Spacing = 4, Children = { SettingsUi.Field("Base URL / 端点", _baseUrlBox, theme), _baseUrlHint } },
            },
        };

        _keyHint = new TextBlock { FontSize = 12, Foreground = theme.Brush("MochiTextMutedBrush"), TextWrapping = TextWrapping.Wrap };

        _fetchModelsBtn = SettingsUi.MakeButton("获取模型列表", "OutlineButtonStyle", FetchModelsAsync, _statusText, theme);
        _fetchModelsBtn.Height = 32;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_fetchModelsBtn, "获取模型列表");

        var modelRow = new Grid { ColumnSpacing = 8 };
        modelRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        modelRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        modelRow.Children.Add(_modelBox);
        Grid.SetColumn(_fetchModelsBtn, 1);
        modelRow.Children.Add(_fetchModelsBtn);

        _fetchedModelsCombo.SelectionChanged += (_, _) =>
        {
            if (_suppressModelPick) return;
            if (_fetchedModelsCombo.SelectedItem is string picked && picked.Length > 0)
            {
                _modelBox.Text = picked;
            }
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_fetchedModelsCombo, "选择已获取的模型");
        _fetchedModelsPanel = new StackPanel { Spacing = 4, Visibility = Visibility.Collapsed, Children = { _fetchedModelsCombo } };

        _nameLabel = new TextBlock
        {
            Text = "配置名称（留空使用平台名）",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = theme.Brush("MochiTextSecondaryBrush"),
        };

        var form = new StackPanel { Spacing = 10 };
        form.Children.Add(_modeSelectorBar);
        form.Children.Add(_presetSection);
        form.Children.Add(_customSection);
        form.Children.Add(new StackPanel { Spacing = 4, Children = { SettingsUi.Field("API Key", _keyBox, theme), _keyHint } });
        form.Children.Add(SettingsUi.Field("模型 / 部署名称", new StackPanel { Spacing = 6, Children = { modelRow, _fetchedModelsPanel } }, theme));
        form.Children.Add(new StackPanel { Spacing = 4, Children = { _nameLabel, _nameBox } });
        form.Children.Add(_hostedSearchCheck);

        form.Children.Add(SettingsUi.ActionBarWithStatus(
            _statusText,
            SettingsUi.MakeButton("保存配置", "PrimaryButtonStyle", SaveAsync, _statusText, theme),
            SettingsUi.MakeButton("重置表单", "OutlineButtonStyle", ClearForm)));

        Content = SettingsUi.BuildPage(
            "模型提供方",
            "内置常见平台预设，填写 API Key 即可使用；也可切换到自定义接入任意兼容端点并拉取模型列表。",
            theme,
            SettingsUi.Card(theme, _listPanel),
            SettingsUi.Card(theme, form));

        Unloaded += (_, _) => _vm.CancelFetch();

        _suppressPresetFill = true;
        _presetCombo.SelectedIndex = 0;
        _suppressPresetFill = false;
        SetMode(builtin: true, applyPresetDefaults: true);
        RefreshList();
    }

    public void Dispose()
    {
        _vm.PropertyChanged -= OnViewModelPropertyChanged;
        _vm.Dispose();
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ModelsPageViewModel.StatusMessage)
            or nameof(ModelsPageViewModel.StatusIsError)
            or nameof(ModelsPageViewModel.StatusIsMuted))
        {
            _statusText.Text = _vm.StatusMessage;
            _statusText.Foreground = _host.Theme.Brush(
                _vm.StatusIsMuted ? "MochiTextMutedBrush" : _vm.StatusIsError ? "MochiDangerBrush" : "MochiSuccessBrush");
        }
        else if (e.PropertyName == nameof(ModelsPageViewModel.IsFetching))
        {
            _fetchModelsBtn.IsEnabled = !_vm.IsFetching && (_isBuiltinMode || GetSelectedCustomKind() != ProviderKind.AzureOpenAI);
        }
    }

    private void SetMode(bool builtin, bool applyPresetDefaults)
    {
        _vm.CancelFetch();
        _isBuiltinMode = builtin;
        var target = builtin ? _builtinItem : _customItem;
        if (!ReferenceEquals(_modeSelectorBar.SelectedItem, target))
        {
            _suppressModeSelection = true;
            try
            {
                _modeSelectorBar.SelectedItem = target;
            }
            finally
            {
                _suppressModeSelection = false;
            }
        }

        _presetSection.Visibility = builtin ? Visibility.Visible : Visibility.Collapsed;
        _customSection.Visibility = builtin ? Visibility.Collapsed : Visibility.Visible;

        if (builtin && applyPresetDefaults && _presetCombo.SelectedItem is ProviderPreset preset)
        {
            ApplyPresetDefaults(preset);
        }

        UpdateHintsForCurrentMode();
        ResetFetchedModels();
    }

    private void OnPresetSelectionChanged()
    {
        if (_suppressPresetFill || _presetCombo.SelectedItem is not ProviderPreset preset) return;
        _vm.CancelFetch();
        ApplyPresetDefaults(preset);
        UpdateHintsForCurrentMode();
        ResetFetchedModels();
    }

    private void ApplyPresetDefaults(ProviderPreset preset)
    {
        _modelBox.Text = preset.DefaultModel;
        _nameBox.PlaceholderText = $"留空默认「{preset.DisplayName}」";
    }

    private void UpdateHintsForCurrentMode()
    {
        if (_isBuiltinMode && _presetCombo.SelectedItem is ProviderPreset preset)
        {
            var keyNote = preset.RequiresApiKey ? "只需填写 API Key" : "本地免密运行";
            _presetInfoText.Text = $"接口地址：{preset.BaseUrl} · {keyNote}";
            _keyBox.PlaceholderText = _vm.EditingId is not null ? "留空表示不修改已保存的 API Key" : preset.ApiKeyPlaceholder;
            _keyHint.Text = preset.RequiresApiKey
                ? "使用 Windows DPAPI CurrentUser 加密存储。"
                : "Ollama 本地服务无需 API Key，留空即可。";
            _nameLabel.Text = "配置名称（留空使用平台名）";
            _nameBox.PlaceholderText = $"留空默认「{preset.DisplayName}」";
            _fetchModelsBtn.IsEnabled = !_vm.IsFetching;
            return;
        }

        var kind = GetSelectedCustomKind();
        _nameLabel.Text = "配置名称";
        _baseUrlHint.Text = kind switch
        {
            ProviderKind.Anthropic => "可留空使用官方默认地址（https://api.anthropic.com）。",
            ProviderKind.Gemini => "可留空使用 Google 官方 Gemini 接口地址。",
            ProviderKind.Ollama => "例如 http://localhost:11434。",
            ProviderKind.AzureOpenAI => "填写 Azure OpenAI 资源端点；模型栏填写部署名称。",
            _ => "填写 OpenAI 兼容端点，例如 https://api.openai.com/v1。",
        };
        _keyBox.PlaceholderText = _vm.EditingId is not null
            ? "留空表示不修改已保存的 API Key"
            : kind == ProviderKind.Ollama ? "Ollama 本地无需 API Key" : "输入 API Key";
        _keyHint.Text = "使用 Windows DPAPI CurrentUser 加密存储。";
        _nameBox.PlaceholderText = "例如 公司网关 / 本地 vLLM";
        _fetchModelsBtn.IsEnabled = !_vm.IsFetching && kind != ProviderKind.AzureOpenAI;
    }

    private void RefreshList()
    {
        var theme = _host.Theme;
        _listPanel.Children.Clear();
        var list = _vm.ListProviders();
        if (list.Count == 0)
        {
            _listPanel.Children.Add(new TextBlock { Text = "尚未添加任何模型配置。", FontSize = 13, Foreground = theme.Brush("MochiTextMutedBrush") });
            return;
        }

        foreach (var p in list)
        {
            var captured = p;
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var matched = ProviderPresets.Match(captured.Kind, captured.BaseUrl);
            var sourceLabel = matched is not null
                ? $"内置 · {matched.DisplayName}"
                : $"自定义 · {AppUtilities.ProviderKindLabel(captured.Kind)}";

            var title = captured.IsDefault ? $"{captured.Name}（默认）" : captured.Name;
            row.Children.Add(new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = theme.Brush("MochiTextBrush") },
                    new TextBlock { Text = $"{sourceLabel} · {captured.Model}", FontSize = 12, Foreground = theme.Brush("MochiTextMutedBrush") },
                },
            });

            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            if (!captured.IsDefault)
            {
                actions.Children.Add(SettingsUi.MakeButton("设为默认", "OutlineButtonStyle", () =>
                {
                    _vm.SetDefault(captured.Id);
                    RefreshList();
                }));
            }

            actions.Children.Add(SettingsUi.MakeButton("编辑", "OutlineButtonStyle", () => LoadForEdit(captured)));
            actions.Children.Add(SettingsUi.MakeButton("删除", "DangerButtonStyle", async () =>
            {
                var wasEditingThis = _vm.EditingId == captured.Id;
                var deleted = await _vm.DeleteAsync(captured);
                if (deleted)
                {
                    if (wasEditingThis) ResetInputsOnly();
                    RefreshList();
                }
            }, _statusText, theme));

            Grid.SetColumn(actions, 1);
            row.Children.Add(actions);

            var card = SettingsUi.ListItemCard(theme, row, 14, 10);
            if (captured.IsDefault)
            {
                card.BorderBrush = theme.Brush("MochiAccentBrush");
            }

            _listPanel.Children.Add(card);
        }
    }

    private void LoadForEdit(ProviderProfile p)
    {
        _vm.CancelFetch();
        _vm.EditingId = p.Id;
        var matched = ProviderPresets.Match(p.Kind, p.BaseUrl);
        if (matched is not null)
        {
            _suppressPresetFill = true;
            _presetCombo.SelectedItem = matched;
            _suppressPresetFill = false;
            SetMode(builtin: true, applyPresetDefaults: false);
        }
        else
        {
            _kindCombo.SelectedIndex = Array.IndexOf(Enum.GetValues<ProviderKind>(), p.Kind);
            _baseUrlBox.Text = p.BaseUrl;
            SetMode(builtin: false, applyPresetDefaults: false);
        }

        _nameBox.Text = p.Name;
        _modelBox.Text = p.Model;
        _keyBox.Password = "";
        _hostedSearchCheck.IsChecked = p.HostedSearch;
        UpdateHintsForCurrentMode();
        var keyWarning = _vm.GetStoredApiKeyWarning(p.Id);
        if (keyWarning is not null)
        {
            _vm.SetStatus($"正在编辑：{p.Name}。{keyWarning}", isError: true);
        }
        else
        {
            _vm.SetStatus("正在编辑：" + p.Name, isError: false, isMuted: true);
        }
    }

    private void ClearForm()
    {
        _vm.CancelFetch();
        _vm.EditingId = null;
        ResetInputsOnly();
        _vm.SetStatus("", isError: false);
    }

    private void ResetInputsOnly()
    {
        _nameBox.Text = "";
        _baseUrlBox.Text = "";
        _keyBox.Password = "";
        _hostedSearchCheck.IsChecked = false;
        _kindCombo.SelectedIndex = 0;
        _suppressPresetFill = true;
        _presetCombo.SelectedIndex = 0;
        _suppressPresetFill = false;
        SetMode(builtin: true, applyPresetDefaults: true);
    }

    private async Task FetchModelsAsync()
    {
        var (kind, baseUrl, requiresKey) = ResolveEndpoint();
        var models = await _vm.FetchModelsAsync(kind, baseUrl, requiresKey, _keyBox.Password);
        if (models is null)
        {
            return;
        }

        if (models.Count == 0)
        {
            ResetFetchedModels();
            return;
        }

        _suppressModelPick = true;
        try
        {
            _fetchedModelsCombo.Items.Clear();
            var matchIdx = -1;
            var currentModel = _modelBox.Text.Trim();
            for (var i = 0; i < models.Count; i++)
            {
                _fetchedModelsCombo.Items.Add(models[i]);
                if (string.Equals(models[i], currentModel, StringComparison.OrdinalIgnoreCase))
                {
                    matchIdx = i;
                }
            }

            _fetchedModelsPanel.Visibility = Visibility.Visible;
            if (matchIdx >= 0)
            {
                _fetchedModelsCombo.SelectedIndex = matchIdx;
            }
            else if (currentModel.Length == 0)
            {
                _fetchedModelsCombo.SelectedIndex = 0;
                _modelBox.Text = models[0];
            }
        }
        finally
        {
            _suppressModelPick = false;
        }
    }

    private async Task SaveAsync()
    {
        var (kind, baseUrl, requiresKey) = ResolveEndpoint();
        var preset = _isBuiltinMode ? _presetCombo.SelectedItem as ProviderPreset : null;
        var name = _nameBox.Text.Trim();
        if (name.Length == 0 && preset is not null) name = preset.DisplayName;
        var model = _modelBox.Text.Trim();
        if (model.Length == 0 && preset is not null) model = preset.DefaultModel;

        if (_vm.WillReuseKeyOnChangedOrigin(baseUrl, _keyBox.Password))
        {
            var proceed = await _vm.ConfirmAsync(
                "确认沿用原 API Key？",
                "Base URL 的协议、主机或端口已变更，继续保存会把已保存的 API Key 发送到新端点。",
                "确认保存");
            if (!proceed)
            {
                return;
            }
        }

        if (_vm.TrySave(kind, baseUrl, requiresKey, name, model, _keyBox.Password, _hostedSearchCheck.IsChecked == true))
        {
            ResetInputsOnly();
            RefreshList();
        }
    }

    private (ProviderKind Kind, string BaseUrl, bool RequiresKey) ResolveEndpoint()
    {
        if (_isBuiltinMode && _presetCombo.SelectedItem is ProviderPreset preset)
        {
            return (preset.Kind, preset.BaseUrl, preset.RequiresApiKey);
        }

        var kind = GetSelectedCustomKind();
        var requiresKey = kind is ProviderKind.Anthropic or ProviderKind.Gemini or ProviderKind.AzureOpenAI;
        return (kind, _baseUrlBox.Text.Trim(), requiresKey);
    }

    private ProviderKind GetSelectedCustomKind()
        => (_kindCombo.SelectedItem as ComboBoxItem)?.Tag as ProviderKind? ?? ProviderKind.OpenAICompatible;

    private void ResetFetchedModels()
    {
        _suppressModelPick = true;
        _fetchedModelsCombo.Items.Clear();
        _fetchedModelsPanel.Visibility = Visibility.Collapsed;
        _suppressModelPick = false;
    }
}
