using Microsoft.Extensions.AI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.Core;
using Mochi.Core.Data;
using Mochi.Core.Providers;
using Mochi.Core.Security;
using Mochi.App.Services;

namespace Mochi.App.Views;

public sealed partial class ModelsSettingsView : UserControl
{
    private readonly AppServices _services;
    private string? _editingId;
    private bool _suppressSelection;
    private bool _suppressKind;
    private bool _suppressPreset;
    private bool _initialized;

    public ModelsSettingsView(AppServices services)
    {
        _services = services;
        InitializeComponent();
        _suppressKind = true;
        foreach (var label in new[] { "OpenAI 兼容", "Azure OpenAI", "Anthropic", "Gemini", "Ollama" })
        {
            KindBox.Items.Add(label);
        }

        KindBox.SelectedIndex = 0;
        _suppressKind = false;
        _suppressPreset = true;
        PresetBox.SelectedIndex = 0;
        _suppressPreset = false;
        Loaded += (_, _) =>
        {
            if (_initialized)
            {
                return;
            }

            _initialized = true;
            RefreshList();
            BeginNew();
        };
    }

    private void RefreshList(string? selectId = null)
    {
        _suppressSelection = true;
        ProviderList.Items.Clear();
        var defaultId = _services.Settings.GetDefaultModelProfileId();
        ListViewItem? selected = null;
        foreach (var profile in _services.Providers.List())
        {
            var label = (profile.Id == defaultId ? "★ " : "") + profile.ToString();
            var item = new ListViewItem
            {
                Tag = profile.Id,
                Content = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis },
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(item, label);
            ToolTipService.SetToolTip(item, label);
            ProviderList.Items.Add(item);
            if (profile.Id == selectId)
            {
                selected = item;
            }
        }

        ProviderList.SelectedItem = selected;
        _suppressSelection = false;
        EmptyText.Visibility = ProviderList.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BeginNew()
    {
        _editingId = null;
        FormTitle.Text = "新建模型配置";
        KindBox.SelectedIndex = 0;
        NameBox.Text = "";
        BaseUrlBox.Text = "";
        ModelBox.Text = "";
        ApiKeyBox.Password = "";
        HostedSearchBox.IsChecked = false;
        FormBar.IsOpen = false;
        _suppressPreset = true;
        PresetBox.SelectedIndex = 0;
        _suppressPreset = false;
        _suppressSelection = true;
        ProviderList.SelectedItem = null;
        _suppressSelection = false;
        UpdateHints();
    }

    private ProviderKind SelectedKind => KindBox.SelectedIndex switch
    {
        1 => ProviderKind.AzureOpenAI,
        2 => ProviderKind.Anthropic,
        3 => ProviderKind.Gemini,
        4 => ProviderKind.Ollama,
        _ => ProviderKind.OpenAICompatible,
    };

    private void UpdateHints()
    {
        switch (SelectedKind)
        {
            case ProviderKind.AzureOpenAI:
                BaseUrlBox.PlaceholderText = "https://<resource>.openai.azure.com";
                ModelBox.PlaceholderText = "部署名称";
                BaseUrlLabel.Text = "Azure 端点";
                break;
            case ProviderKind.Anthropic:
                BaseUrlBox.PlaceholderText = "https://api.anthropic.com（可留空）";
                ModelBox.PlaceholderText = "claude-sonnet-4-5";
                BaseUrlLabel.Text = "Base URL（可选）";
                break;
            case ProviderKind.Gemini:
                BaseUrlBox.PlaceholderText = "留空（使用 Google GenAI 官方端点）";
                ModelBox.PlaceholderText = "gemini-2.5-flash";
                BaseUrlLabel.Text = "Base URL（不使用）";
                break;
            case ProviderKind.Ollama:
                BaseUrlBox.PlaceholderText = "http://localhost:11434";
                ModelBox.PlaceholderText = "llama3.2";
                BaseUrlLabel.Text = "Ollama 地址";
                break;
            default:
                BaseUrlBox.PlaceholderText = "https://api.deepseek.com/v1";
                ModelBox.PlaceholderText = "deepseek-chat";
                BaseUrlLabel.Text = "Base URL";
                break;
        }
    }

    private void KindBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_suppressKind)
        {
            UpdateHints();
        }
    }

    private void PresetBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressPreset)
        {
            return;
        }

        switch (PresetBox.SelectedIndex)
        {
            case 1:
                KindBox.SelectedIndex = 0;
                BaseUrlBox.Text = "https://api.deepseek.com/v1";
                ModelBox.Text = "deepseek-chat";
                break;
            case 2:
                KindBox.SelectedIndex = 0;
                BaseUrlBox.Text = "https://dashscope.aliyuncs.com/compatible-mode/v1";
                ModelBox.Text = "qwen-plus";
                break;
            case 3:
                KindBox.SelectedIndex = 0;
                BaseUrlBox.Text = "https://api.moonshot.cn/v1";
                ModelBox.Text = "moonshot-v1-8k";
                break;
            case 4:
                KindBox.SelectedIndex = 0;
                BaseUrlBox.Text = "https://open.bigmodel.cn/api/paas/v4";
                ModelBox.Text = "glm-4-plus";
                break;
            case 5:
                KindBox.SelectedIndex = 0;
                BaseUrlBox.Text = "https://openrouter.ai/api/v1";
                ModelBox.Text = "openai/gpt-4o-mini";
                break;
            case 6:
                KindBox.SelectedIndex = 4;
                BaseUrlBox.Text = "http://localhost:11434";
                ModelBox.Text = "llama3.2";
                break;
            default:
                return;
        }

        UpdateHints();
    }

    private void ProviderList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection || ProviderList.SelectedItem is not ListViewItem { Tag: string id })
        {
            return;
        }

        var profile = _services.Providers.Get(id);
        if (profile is null)
        {
            return;
        }

        _editingId = profile.Id;
        FormTitle.Text = "编辑模型配置";
        _suppressKind = true;
        KindBox.SelectedIndex = profile.Kind switch { ProviderKind.AzureOpenAI => 1, ProviderKind.Anthropic => 2, ProviderKind.Gemini => 3, ProviderKind.Ollama => 4, _ => 0 };
        _suppressKind = false;
        NameBox.Text = profile.Name;
        BaseUrlBox.Text = profile.BaseUrl;
        ModelBox.Text = profile.Model;
        ApiKeyBox.Password = "";
        HostedSearchBox.IsChecked = profile.HostedSearch;
        FormBar.IsOpen = false;
        _suppressPreset = true;
        PresetBox.SelectedIndex = 0;
        _suppressPreset = false;
        UpdateHints();
    }

    private void ShowFormMessage(string message, InfoBarSeverity severity = InfoBarSeverity.Success)
    {
        FormBar.Severity = severity;
        FormBar.Title = "";
        FormBar.Message = message;
        FormBar.IsOpen = true;
    }

    private (string Name, string BaseUrl, string Model)? ValidateForm()
    {
        var name = NameBox.Text.Trim();
        var baseUrl = BaseUrlBox.Text.Trim();
        var model = ModelBox.Text.Trim();
        if (name.Length == 0 || model.Length == 0)
        {
            ShowFormMessage("名称和模型都需要填写。", InfoBarSeverity.Warning);
            return null;
        }

        if (SelectedKind is ProviderKind.OpenAICompatible or ProviderKind.AzureOpenAI or ProviderKind.Ollama && baseUrl.Length == 0)
        {
            ShowFormMessage("这种类型需要填写 Base URL / 端点。", InfoBarSeverity.Warning);
            return null;
        }

        if (baseUrl.Length > 0 && !Uri.TryCreate(baseUrl, UriKind.Absolute, out _))
        {
            ShowFormMessage("Base URL 不是有效的绝对地址。", InfoBarSeverity.Warning);
            return null;
        }

        return (name, baseUrl, model);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var form = ValidateForm();
        if (form is null)
        {
            return;
        }

        var (name, baseUrl, model) = form.Value;
        try
        {
            if (_editingId is null)
            {
                var profile = _services.Providers.Add(name, SelectedKind, baseUrl, model, ApiKeyBox.Password, HostedSearchBox.IsChecked == true);
                if (_services.Settings.GetDefaultModelProfileId() is null)
                {
                    _services.Settings.SetDefaultModelProfileId(profile.Id);
                }

                _editingId = profile.Id;
            }
            else
            {
                var profile = _services.Providers.Get(_editingId);
                if (profile is null)
                {
                    BeginNew();
                    ShowFormMessage("这条配置已经不存在。", InfoBarSeverity.Warning);
                    return;
                }

                profile.Name = name;
                profile.Kind = SelectedKind;
                profile.BaseUrl = baseUrl;
                profile.Model = model;
                profile.HostedSearch = HostedSearchBox.IsChecked == true;
                _services.Providers.Update(profile, ApiKeyBox.Password.Length == 0 ? null : ApiKeyBox.Password);
            }

            ApiKeyBox.Password = "";
            RefreshList(_editingId);
            FormTitle.Text = "编辑模型配置";
            ShowFormMessage("已保存。");
        }
        catch (Exception exception)
        {
            ShowFormMessage(exception.Message, InfoBarSeverity.Error);
        }
    }

    private async void Test_Click(object sender, RoutedEventArgs e)
    {
        var form = ValidateForm();
        if (form is null)
        {
            return;
        }

        var (name, baseUrl, model) = form.Value;
        var apiKey = ApiKeyBox.Password;
        if (apiKey.Length == 0 && _editingId is not null)
        {
            var existing = _services.Providers.Get(_editingId);
            if (existing is not null)
            {
                try
                {
                    apiKey = SecretProtector.Unprotect(existing.ApiKeyProtected);
                }
                catch (Exception)
                {
                    apiKey = "";
                }
            }
        }

        TestButton.IsEnabled = false;
        ShowFormMessage("正在测试连接…", InfoBarSeverity.Informational);
        try
        {
            var profile = new ProviderProfile { Name = name, Kind = SelectedKind, BaseUrl = baseUrl, Model = model };
            using var client = ProviderFactory.CreateChatClient(profile, apiKey);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            var response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "请只回复 OK")], new ChatOptions { MaxOutputTokens = 16 }, timeout.Token);
            var text = string.Join("", response.Messages.SelectMany(message => message.Contents.OfType<TextContent>()).Select(content => content.Text));
            ShowFormMessage("连接成功：" + (string.IsNullOrWhiteSpace(text) ? "（空响应）" : text.Trim()));
        }
        catch (Exception exception)
        {
            ShowFormMessage("连接失败：" + exception.Message, InfoBarSeverity.Error);
        }
        finally
        {
            TestButton.IsEnabled = true;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => BeginNew();

    private void New_Click(object sender, RoutedEventArgs e) => BeginNew();

    private void SetDefault_Click(object sender, RoutedEventArgs e)
    {
        if (ProviderList.SelectedItem is not ListViewItem { Tag: string id })
        {
            ShowFormMessage("先在左侧选择一条配置。", InfoBarSeverity.Warning);
            return;
        }

        _services.Settings.SetDefaultModelProfileId(id);
        RefreshList(id);
        ShowFormMessage("已设为默认模型。");
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (ProviderList.SelectedItem is not ListViewItem { Tag: string id })
        {
            ShowFormMessage("先在左侧选择一条配置。", InfoBarSeverity.Warning);
            return;
        }

        var profile = _services.Providers.Get(id);
        if (profile is null)
        {
            return;
        }

        var dialog = new ContentDialog
        {
            Title = "删除模型配置",
            Content = $"确定删除「{profile.Name}」吗？",
            PrimaryButtonText = "删除",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot,
        };
        DialogTheme.Apply(dialog);
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        _services.Providers.Delete(id);
        if (_services.Settings.GetDefaultModelProfileId() == id)
        {
            _services.Settings.SetDefaultModelProfileId(null);
        }

        BeginNew();
        RefreshList();
        ShowFormMessage("已删除。");
    }
}