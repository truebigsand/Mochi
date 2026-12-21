using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;
using Mochi.Core.AI;
using Mochi.Core.Domain;
using Mochi.Core.Security;

namespace Mochi.App.Features.Settings.Pages;

public sealed class ModelsPage : UserControl
{
    private readonly AppHost _host;
    private readonly StackPanel _listPanel = new() { Spacing = 8 };
    private readonly Button _builtinTabBtn;
    private readonly Button _customTabBtn;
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
    private bool _isBuiltinMode = true;
    private bool _suppressPresetFill;
    private bool _suppressModelPick;
    private string? _editingId;
    private CancellationTokenSource? _fetchCts;

    public ModelsPage(AppHost host)
    {
        _host = host;
        var theme = host.Theme;
        _statusText = SettingsUi.MakeStatus(theme);

        // 模式分段切换：内置平台 / 自定义
        _builtinTabBtn = new Button { Content = "内置平台", Height = 26, Padding = new Thickness(12, 0, 12, 0), FontSize = 12 };
        _customTabBtn = new Button { Content = "自定义", Height = 26, Padding = new Thickness(12, 0, 12, 0), FontSize = 12 };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_builtinTabBtn, "内置平台");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_customTabBtn, "自定义");
        _builtinTabBtn.Click += (_, _) => SetMode(builtin: true, applyPresetDefaults: _editingId is null);
        _customTabBtn.Click += (_, _) => SetMode(builtin: false, applyPresetDefaults: false);

        var modeSwitch = new Border
        {
            Background = theme.Brush("MochiSurfaceAltBrush"),
            BorderBrush = theme.Brush("MochiBorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(2),
            Height = 32,
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 2,
                Children = { _builtinTabBtn, _customTabBtn },
            },
        };

        // 内置平台选择区
        foreach (var preset in ProviderPresets.All)
        {
            _presetCombo.Items.Add(preset);
        }

        _presetInfoText = new TextBlock
        {
            FontSize = 12,
            Foreground = theme.Brush("MochiTextMutedBrush"),
            TextWrapping = TextWrapping.Wrap,
        };
        _presetCombo.SelectionChanged += (_, _) => OnPresetSelectionChanged();
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_presetCombo, "选择内置平台");
        _presetSection = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                SettingsUi.Field("平台", _presetCombo, theme),
                _presetInfoText,
            },
        };

        // 自定义类型与端点区
        foreach (var kind in Enum.GetValues<ProviderKind>())
        {
            _kindCombo.Items.Add(new ComboBoxItem { Content = AppUtilities.ProviderKindLabel(kind), Tag = kind });
        }

        _kindCombo.SelectedIndex = 0;
        _kindCombo.SelectionChanged += (_, _) => UpdateHintsForCurrentMode();
        _baseUrlHint = new TextBlock
        {
            FontSize = 12,
            Foreground = theme.Brush("MochiTextMutedBrush"),
            TextWrapping = TextWrapping.Wrap,
        };
        _customSection = new StackPanel
        {
            Spacing = 10,
            Visibility = Visibility.Collapsed,
            Children =
            {
                SettingsUi.Field("提供方类型", _kindCombo, theme),
                new StackPanel
                {
                    Spacing = 4,
                    Children =
                    {
                        SettingsUi.Field("Base URL / 端点", _baseUrlBox, theme),
                        _baseUrlHint,
                    },
                },
            },
        };

        // API Key 提示
        _keyHint = new TextBlock
        {
            FontSize = 12,
            Foreground = theme.Brush("MochiTextMutedBrush"),
            TextWrapping = TextWrapping.Wrap,
        };

        // 模型输入 + 获取模型列表
        _fetchModelsBtn = SettingsUi.MakeButton("获取模型列表", "OutlineButtonStyle", () => _ = FetchModelsAsync());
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

        _fetchedModelsPanel = new StackPanel
        {
            Spacing = 4,
            Visibility = Visibility.Collapsed,
            Children = { _fetchedModelsCombo },
        };

        _nameLabel = new TextBlock
        {
            Text = "配置名称（留空使用平台名）",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = theme.Brush("MochiTextSecondaryBrush"),
        };
        var nameField = new StackPanel { Spacing = 4, Children = { _nameLabel, _nameBox } };

        var form = new StackPanel { Spacing = 10 };
        form.Children.Add(modeSwitch);
        form.Children.Add(_presetSection);
        form.Children.Add(_customSection);
        form.Children.Add(new StackPanel
        {
            Spacing = 4,
            Children =
            {
                SettingsUi.Field("API Key", _keyBox, theme),
                _keyHint,
            },
        });
        form.Children.Add(SettingsUi.Field("模型 / 部署名称", new StackPanel { Spacing = 6, Children = { modelRow, _fetchedModelsPanel } }, theme));
        form.Children.Add(nameField);
        form.Children.Add(_hostedSearchCheck);

        var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        btns.Children.Add(SettingsUi.MakeButton("保存配置", "PrimaryButtonStyle", Save));
        btns.Children.Add(SettingsUi.MakeButton("重置表单", "OutlineButtonStyle", ClearForm));
        btns.Children.Add(_statusText);
        form.Children.Add(btns);

        Content = SettingsUi.BuildPage(
            "模型提供方",
            "内置常见平台预设，填写 API Key 即可使用；也可切换到自定义接入任意兼容端点并拉取模型列表。",
            theme,
            SettingsUi.Card(theme, _listPanel),
            SettingsUi.Card(theme, form));

        _suppressPresetFill = true;
        _presetCombo.SelectedIndex = 0;
        _suppressPresetFill = false;
        SetMode(builtin: true, applyPresetDefaults: true);
        RefreshList();
    }

    private void SetMode(bool builtin, bool applyPresetDefaults)
    {
        _isBuiltinMode = builtin;
        _builtinTabBtn.Style = Application.Current.Resources[builtin ? "SegmentButtonActiveStyle" : "SegmentButtonStyle"] as Style;
        _customTabBtn.Style = Application.Current.Resources[!builtin ? "SegmentButtonActiveStyle" : "SegmentButtonStyle"] as Style;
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
        if (_suppressPresetFill || _presetCombo.SelectedItem is not ProviderPreset preset)
        {
            return;
        }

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
            _keyBox.PlaceholderText = _editingId is not null ? "留空表示不修改已保存的 API Key" : preset.ApiKeyPlaceholder;
            _keyHint.Text = preset.RequiresApiKey
                ? "使用 Windows DPAPI CurrentUser 加密存储。"
                : "Ollama 本地服务无需 API Key，留空即可。";
            _nameLabel.Text = "配置名称（留空使用平台名）";
            _nameBox.PlaceholderText = $"留空默认「{preset.DisplayName}」";
            _fetchModelsBtn.IsEnabled = true;
            return;
        }

        var kind = GetSelectedCustomKind();
        _nameLabel.Text = "配置名称";
        _baseUrlHint.Text = kind switch
        {
            ProviderKind.Anthropic => "可留空使用官方默认地址（https://api.anthropic.com）。",
            ProviderKind.Gemini => "当前使用 Google 官方 Gemini 接口地址，Base URL 可留空。",
            ProviderKind.Ollama => "例如 http://localhost:11434。",
            ProviderKind.AzureOpenAI => "填写 Azure OpenAI 资源端点；模型栏填写部署名称。",
            _ => "填写 OpenAI 兼容端点，例如 https://api.openai.com/v1。",
        };
        _keyBox.PlaceholderText = _editingId is not null
            ? "留空表示不修改已保存的 API Key"
            : kind == ProviderKind.Ollama ? "Ollama 本地无需 API Key" : "输入 API Key";
        _keyHint.Text = "使用 Windows DPAPI CurrentUser 加密存储。";
        _nameBox.PlaceholderText = "例如 公司网关 / 本地 vLLM";
        _fetchModelsBtn.IsEnabled = kind != ProviderKind.AzureOpenAI;
    }

    private void RefreshList()
    {
        var theme = _host.Theme;
        _listPanel.Children.Clear();
        var list = _host.Providers.List();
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
                Padding = new Thickness(14, 10, 14, 10),
                Child = row,
            });
        }
    }

    private void LoadForEdit(ProviderProfile p)
    {
        _editingId = p.Id;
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
        _statusText.Text = "正在编辑：" + p.Name;
        _statusText.Foreground = _host.Theme.Brush("MochiTextMutedBrush");
    }

    private void ClearForm()
    {
        _fetchCts?.Cancel();
        _editingId = null;
        _nameBox.Text = "";
        _baseUrlBox.Text = "";
        _keyBox.Password = "";
        _hostedSearchCheck.IsChecked = false;
        _kindCombo.SelectedIndex = 0;
        _suppressPresetFill = true;
        _presetCombo.SelectedIndex = 0;
        _suppressPresetFill = false;
        SetMode(builtin: true, applyPresetDefaults: true);
        _statusText.Text = "";
    }

    private async Task FetchModelsAsync()
    {
        var (kind, baseUrl, requiresKey) = ResolveEndpoint();
        var apiKey = _keyBox.Password.Trim();
        if (apiKey.Length == 0 && _editingId is not null)
        {
            if (!_host.Providers.TryGetApiKey(_editingId, out apiKey, out var err) && err is not null)
            {
                ShowStatus(err, true);
                return;
            }
        }

        if (requiresKey && apiKey.Length == 0)
        {
            ShowStatus("请先填写 API Key 再获取模型列表。", true);
            return;
        }

        if (kind is ProviderKind.OpenAICompatible or ProviderKind.Ollama && baseUrl.Length == 0)
        {
            ShowStatus("请先填写 Base URL。", true);
            return;
        }

        if (baseUrl.Length > 0 && !NetworkGuard.IsHttpOrHttps(baseUrl, out _))
        {
            ShowStatus("Base URL 必须是有效的 http:// 或 https:// 地址。", true);
            return;
        }

        _fetchCts?.Cancel();
        _fetchCts?.Dispose();
        _fetchCts = new CancellationTokenSource();
        var token = _fetchCts.Token;

        _fetchModelsBtn.IsEnabled = false;
        ShowStatus("正在获取模型列表…", false);
        try
        {
            var models = await ProviderModelFetcher.FetchModelsAsync(kind, baseUrl, apiKey, cancellationToken: token);
            if (models.Count == 0)
            {
                ResetFetchedModels();
                ShowStatus("接口未返回可用模型，请手动填写。", true);
                return;
            }

            _suppressModelPick = true;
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

            _suppressModelPick = false;
            ShowStatus($"已获取 {models.Count} 个模型。", false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            ResetFetchedModels();
            ShowStatus(ex.Message, true);
        }
        finally
        {
            _suppressModelPick = false;
            _fetchModelsBtn.IsEnabled = _isBuiltinMode || GetSelectedCustomKind() != ProviderKind.AzureOpenAI;
        }
    }

    private void Save()
    {
        var (kind, baseUrl, requiresKey) = ResolveEndpoint();
        var preset = _isBuiltinMode ? _presetCombo.SelectedItem as ProviderPreset : null;
        var name = _nameBox.Text.Trim();
        if (name.Length == 0 && preset is not null)
        {
            name = preset.DisplayName;
        }

        var model = _modelBox.Text.Trim();
        if (model.Length == 0 && preset is not null)
        {
            model = preset.DefaultModel;
        }

        if (name.Length == 0 || model.Length == 0)
        {
            ShowStatus("请填写配置名称与模型名称。", true);
            return;
        }

        if (kind is ProviderKind.OpenAICompatible or ProviderKind.Ollama or ProviderKind.AzureOpenAI && baseUrl.Length == 0)
        {
            ShowStatus("请填写 Base URL / 端点。", true);
            return;
        }

        if (baseUrl.Length > 0 && !NetworkGuard.IsHttpOrHttps(baseUrl, out _))
        {
            ShowStatus("Base URL 必须是有效的 http:// 或 https:// 地址。", true);
            return;
        }

        if (_editingId is null && requiresKey && string.IsNullOrWhiteSpace(_keyBox.Password))
        {
            ShowStatus("请填写 API Key。", true);
            return;
        }

        try
        {
            string message;
            if (_editingId is null)
            {
                _host.Providers.Add(name, kind, baseUrl, model, _keyBox.Password.Trim(), _hostedSearchCheck.IsChecked == true);
                message = "已添加模型配置。";
            }
            else if (_host.Providers.Get(_editingId) is { } current)
            {
                current.Name = name;
                current.Kind = kind;
                current.BaseUrl = baseUrl;
                current.Model = model;
                current.HostedSearch = _hostedSearchCheck.IsChecked == true;
                _host.Providers.Update(current, string.IsNullOrEmpty(_keyBox.Password) ? null : _keyBox.Password.Trim());
                message = "已更新模型配置。";
            }
            else
            {
                return;
            }

            ClearForm();
            ShowStatus(message, false);
            RefreshList();
            _host.Events.Publish(new DataChangedEvent("providers"));
        }
        catch (Exception ex)
        {
            ShowStatus(ex.Message, true);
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

    private void ShowStatus(string text, bool isError)
    {
        _statusText.Text = text;
        _statusText.Foreground = _host.Theme.Brush(isError ? "MochiDangerBrush" : "MochiSuccessBrush");
    }
}
