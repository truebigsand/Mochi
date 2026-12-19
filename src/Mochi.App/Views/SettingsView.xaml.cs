using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;
using Mochi.Core;
using Mochi.Core.Data;

namespace Mochi.App.Views;

public sealed partial class SettingsView : UserControl
{
    private readonly AppServices _services;
    private readonly Action _goBack;
    private string? _editingId;
    private bool _suppressSelection;

    public SettingsView(AppServices services, Action goBack)
    {
        _services = services;
        _goBack = goBack;
        InitializeComponent();
        KindBox.Items.Add("OpenAI 兼容");
        KindBox.SelectedIndex = 0;
        Loaded += (_, _) =>
        {
            RefreshList();
            BeginNew();
        };
    }

    private static string KindLabel(ProviderKind kind) => kind switch
    {
        ProviderKind.OpenAICompatible => "OpenAI 兼容",
        ProviderKind.AzureOpenAI => "Azure OpenAI",
        ProviderKind.Anthropic => "Anthropic",
        ProviderKind.Gemini => "Gemini",
        ProviderKind.Ollama => "Ollama",
        _ => kind.ToString(),
    };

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
            ProviderList.Items.Add(item);
            if (profile.Id == selectId)
            {
                selected = item;
            }
        }

        ProviderList.SelectedItem = selected;
        _suppressSelection = false;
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
        FormBar.IsOpen = false;
        _suppressSelection = true;
        ProviderList.SelectedItem = null;
        _suppressSelection = false;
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
        KindBox.SelectedIndex = 0;
        NameBox.Text = profile.Name;
        BaseUrlBox.Text = profile.BaseUrl;
        ModelBox.Text = profile.Model;
        ApiKeyBox.Password = "";
        FormBar.IsOpen = false;
    }

    private void ShowFormMessage(string message, InfoBarSeverity severity = InfoBarSeverity.Success)
    {
        FormBar.Severity = severity;
        FormBar.Title = "";
        FormBar.Message = message;
        FormBar.IsOpen = true;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        var baseUrl = BaseUrlBox.Text.Trim();
        var model = ModelBox.Text.Trim();
        if (name.Length == 0 || baseUrl.Length == 0 || model.Length == 0)
        {
            ShowFormMessage("名称、Base URL 和模型都需要填写。", InfoBarSeverity.Warning);
            return;
        }

        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out _))
        {
            ShowFormMessage("Base URL 不是有效的绝对地址。", InfoBarSeverity.Warning);
            return;
        }

        var kind = ProviderKind.OpenAICompatible;
        try
        {
            if (_editingId is null)
            {
                var profile = _services.Providers.Add(name, kind, baseUrl, model, ApiKeyBox.Password);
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
                profile.Kind = kind;
                profile.BaseUrl = baseUrl;
                profile.Model = model;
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

    private void Back_Click(object sender, RoutedEventArgs e) => _goBack();
}
