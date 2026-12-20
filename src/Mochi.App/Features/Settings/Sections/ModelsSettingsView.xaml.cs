using Microsoft.Extensions.AI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;
using Mochi.Core;
using Mochi.Core.Data;
using Mochi.Core.Providers;

namespace Mochi.App.Features.Settings.Sections;

public sealed partial class ModelsSettingsView : UserControl
{
    private static readonly ProviderKind[] Kinds =
    [
        ProviderKind.OpenAICompatible,
        ProviderKind.AzureOpenAI,
        ProviderKind.Anthropic,
        ProviderKind.Gemini,
        ProviderKind.Ollama,
    ];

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
            var item = AppHelpers.BuildSettingsListItem(label);
            item.Tag = profile.Id;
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

    private ProviderKind SelectedKind
        => KindBox.SelectedIndex >= 0 && KindBox.SelectedIndex < Kinds.Length
            ? Kinds[KindBox.SelectedIndex]
            : ProviderKind.OpenAICompatible;

    private static int IndexOfKind(ProviderKind kind)
    {
        var index = Array.IndexOf(Kinds, kind);
        return index >= 0 ? index : 0;
    }

    private void UpdateHints()
    {
        BaseUrlBox.IsEnabled = SelectedKind != ProviderKind.Gemini;
        HostedSearchBox.IsEnabled = SelectedKind != ProviderKind.Ollama;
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
                KindBox.SelectedIndex = IndexOfKind(ProviderKind.Ollama);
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
        KindBox.SelectedIndex = IndexOfKind(profile.Kind);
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

    private (string Name, string BaseUrl, string Model, bool HostedSearch)? ValidateForm()
    {
        var name = NameBox.Text.Trim();
        var baseUrl = SelectedKind == ProviderKind.Gemini ? "" : BaseUrlBox.Text.Trim();
        var model = ModelBox.Text.Trim();
        var hostedSearch = SelectedKind != ProviderKind.Ollama && HostedSearchBox.IsChecked == true;
        if (name.Length == 0 || model.Length == 0)
        {
            FormBar.ShowMessage("名称和模型都需要填写。", InfoBarSeverity.Warning);
            return null;
        }

        if (SelectedKind is ProviderKind.OpenAICompatible or ProviderKind.AzureOpenAI or ProviderKind.Ollama && baseUrl.Length == 0)
        {
            FormBar.ShowMessage("这种类型需要填写 Base URL / 端点。", InfoBarSeverity.Warning);
            return null;
        }

        if (baseUrl.Length > 0 && (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")))
        {
            FormBar.ShowMessage("Base URL 必须是有效的 http:// 或 https:// 地址。", InfoBarSeverity.Warning);
            return null;
        }

        return (name, baseUrl, model, hostedSearch);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var form = ValidateForm();
        if (form is null)
        {
            return;
        }

        var (name, baseUrl, model, hostedSearch) = form.Value;
        try
        {
            if (_editingId is null)
            {
                var profile = _services.Providers.Add(name, SelectedKind, baseUrl, model, ApiKeyBox.Password, hostedSearch);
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
                    RefreshList();
                    FormBar.ShowMessage("这条配置已经不存在。", InfoBarSeverity.Warning);
                    return;
                }

                profile.Name = name;
                profile.Kind = SelectedKind;
                profile.BaseUrl = baseUrl;
                profile.Model = model;
                profile.HostedSearch = hostedSearch;
                _services.Providers.Update(profile, ApiKeyBox.Password.Length == 0 ? null : ApiKeyBox.Password);
            }

            ApiKeyBox.Password = "";
            RefreshList(_editingId);
            FormTitle.Text = "编辑模型配置";
            FormBar.ShowMessage("已保存。", InfoBarSeverity.Success);
        }
        catch (Exception exception)
        {
            FormBar.ShowMessage(exception.Message, InfoBarSeverity.Error);
        }
    }

    private async void Test_Click(object sender, RoutedEventArgs e)
    {
        var form = ValidateForm();
        if (form is null)
        {
            return;
        }

        var (name, baseUrl, model, _) = form.Value;
        var apiKey = ApiKeyBox.Password;
        if (apiKey.Length == 0 && _editingId is not null)
        {
            if (!_services.Providers.TryGetApiKey(_editingId, out apiKey, out var keyError))
            {
                FormBar.ShowMessage("读取已保存的 API Key 失败：" + (keyError ?? "请重新输入并保存。"), InfoBarSeverity.Error);
                return;
            }
        }

        TestButton.IsEnabled = false;
        FormBar.ShowMessage("正在测试连接…", InfoBarSeverity.Informational);
        try
        {
            var profile = new ProviderProfile { Name = name, Kind = SelectedKind, BaseUrl = baseUrl, Model = model };
            using var client = ProviderFactory.CreateChatClient(profile, apiKey);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            var response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, "请只回复 OK")], new ChatOptions { MaxOutputTokens = 16 }, timeout.Token);
            var text = string.Join("", response.Messages.SelectMany(message => message.Contents.OfType<TextContent>()).Select(content => content.Text));
            FormBar.ShowMessage("连接成功：" + (string.IsNullOrWhiteSpace(text) ? "（空响应）" : text.Trim()), InfoBarSeverity.Success);
        }
        catch (Exception exception)
        {
            FormBar.ShowMessage("连接失败：" + exception.Message, InfoBarSeverity.Error);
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
        if (_editingId is null)
        {
            FormBar.ShowMessage("先选择或保存一条配置。", InfoBarSeverity.Warning);
            return;
        }

        if (_services.Providers.Get(_editingId) is null)
        {
            BeginNew();
            RefreshList();
            FormBar.ShowMessage("这条配置已经不存在。", InfoBarSeverity.Warning);
            return;
        }

        _services.Settings.SetDefaultModelProfileId(_editingId);
        RefreshList(_editingId);
        FormBar.ShowMessage("已设为默认模型。", InfoBarSeverity.Success);
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_editingId is null)
        {
            FormBar.ShowMessage("先选择或保存一条配置。", InfoBarSeverity.Warning);
            return;
        }

        var profile = _services.Providers.Get(_editingId);
        if (profile is null)
        {
            BeginNew();
            RefreshList();
            FormBar.ShowMessage("这条配置已经不存在。", InfoBarSeverity.Warning);
            return;
        }

        if (!await AppHelpers.ConfirmAsync(XamlRoot, "删除模型配置", $"确定删除「{profile.Name}」吗？", "删除"))
        {
            return;
        }

        _services.Providers.Delete(profile.Id);
        BeginNew();
        RefreshList();
        FormBar.ShowMessage("已删除。", InfoBarSeverity.Success);
    }
}