using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;
using Mochi.Core;
using Mochi.Core.Security;
using Mochi.Core.Tools;

namespace Mochi.App.Features.Settings.Sections;

public sealed partial class SearchSettingsView : UserControl
{
    private static readonly string[] Providers = ["tavily", "brave", "serper"];
    private readonly AppServices _services;
    private SearchConfig _config;

    public SearchSettingsView(AppServices services)
    {
        _services = services;
        InitializeComponent();
        _config = _services.Settings.GetSearchConfig();
        ProviderBox.SelectedIndex = Math.Max(0, Array.IndexOf(Providers, _config.Provider));
        EnabledBox.IsChecked = _config.Enabled;
        UpdateKeyPlaceholder();
        ProviderBox.SelectionChanged += (_, _) => UpdateKeyPlaceholder();
        var probe = new WebSearchService(_config);
        if (probe.KeyError is not null)
        {
            StatusBar.ShowMessage("已保存的 API Key 无法解密：" + probe.KeyError + " 请重新填写。", InfoBarSeverity.Warning);
        }
    }

    private string SelectedProvider => Providers[Math.Max(0, ProviderBox.SelectedIndex)];

    private void UpdateKeyPlaceholder()
    {
        var sameProvider = string.Equals(SelectedProvider, _config.Provider, StringComparison.OrdinalIgnoreCase);
        KeyBox.PlaceholderText = sameProvider && !string.IsNullOrEmpty(_config.ApiKeyProtected)
            ? "已保存，留空不修改"
            : "填写 API Key";
    }

    private SearchConfig BuildConfig(out bool switchedWithoutKey)
    {
        var provider = SelectedProvider;
        var sameProvider = string.Equals(provider, _config.Provider, StringComparison.OrdinalIgnoreCase);
        string keyProtected;
        switchedWithoutKey = false;
        if (KeyBox.Password.Length > 0)
        {
            keyProtected = SecretProtector.Protect(KeyBox.Password);
        }
        else if (sameProvider)
        {
            keyProtected = _config.ApiKeyProtected;
        }
        else
        {
            keyProtected = "";
            switchedWithoutKey = !string.IsNullOrEmpty(_config.ApiKeyProtected);
        }

        return new SearchConfig { Provider = provider, ApiKeyProtected = keyProtected, Enabled = EnabledBox.IsChecked == true };
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var next = BuildConfig(out var switchedWithoutKey);
            if (next.Enabled && string.IsNullOrEmpty(next.ApiKeyProtected))
            {
                StatusBar.ShowMessage(
                    switchedWithoutKey
                        ? "已切换搜索服务，请填写新的 API Key 后再保存启用。"
                        : "启用联网搜索前请先填写 API Key。",
                    InfoBarSeverity.Warning);
                return;
            }

            _config = next;
            _services.Settings.SetSearchConfig(_config);
            KeyBox.Password = "";
            UpdateKeyPlaceholder();
            StatusBar.ShowMessage(
                switchedWithoutKey ? "已切换搜索服务并清空旧 API Key。" : "已保存。",
                switchedWithoutKey ? InfoBarSeverity.Warning : InfoBarSeverity.Success);
        }
        catch (Exception exception)
        {
            StatusBar.ShowMessage(exception.Message, InfoBarSeverity.Error);
        }
    }

    private async void Test_Click(object sender, RoutedEventArgs e)
    {
        TestButton.IsEnabled = false;
        StatusBar.ShowMessage("正在测试搜索…", InfoBarSeverity.Informational);
        try
        {
            var config = BuildConfig(out var switchedWithoutKey);
            if (string.IsNullOrEmpty(config.ApiKeyProtected))
            {
                StatusBar.ShowMessage(
                    switchedWithoutKey ? "已切换搜索服务，请填写新提供方的 API Key。" : "请先填写 API Key。",
                    InfoBarSeverity.Warning);
                return;
            }

            var service = new WebSearchService(config);
            if (service.KeyError is not null)
            {
                StatusBar.ShowMessage("读取 API Key 失败：" + service.KeyError + " 请重新填写。", InfoBarSeverity.Error);
                return;
            }

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            var result = await service.SearchAsync("Mochi desktop assistant", 2, timeout.Token);
            var firstLine = result.Split('\n', 2)[0];
            var isError = result.StartsWith("错误", StringComparison.Ordinal);
            StatusBar.ShowMessage(isError ? result : "搜索成功：" + firstLine, isError ? InfoBarSeverity.Error : InfoBarSeverity.Success);
        }
        catch (Exception exception)
        {
            StatusBar.ShowMessage(exception.Message, InfoBarSeverity.Error);
        }
        finally
        {
            TestButton.IsEnabled = true;
        }
    }
}
