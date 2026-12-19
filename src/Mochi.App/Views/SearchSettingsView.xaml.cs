using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;
using Mochi.Core;
using Mochi.Core.Security;
using Mochi.Core.Tools;

namespace Mochi.App.Views;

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
        KeyBox.PlaceholderText = string.IsNullOrEmpty(_config.ApiKeyProtected) ? "填写 API Key" : "已保存，留空不修改";
        Loaded += (_, _) => { };
    }

    private SearchConfig BuildConfig(bool includeKey)
    {
        var provider = Providers[Math.Max(0, ProviderBox.SelectedIndex)];
        var keyProtected = _config.ApiKeyProtected;
        if (KeyBox.Password.Length > 0)
        {
            keyProtected = SecretProtector.Protect(KeyBox.Password);
        }

        return new SearchConfig { Provider = provider, ApiKeyProtected = keyProtected, Enabled = includeKey && EnabledBox.IsChecked == true };
    }

    private void ShowStatus(string message, InfoBarSeverity severity = InfoBarSeverity.Success)
    {
        StatusBar.Severity = severity;
        StatusBar.Title = "";
        StatusBar.Message = message;
        StatusBar.IsOpen = true;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _config = BuildConfig(includeKey: true);
            _services.Settings.SetSearchConfig(_config);
            KeyBox.Password = "";
            KeyBox.PlaceholderText = string.IsNullOrEmpty(_config.ApiKeyProtected) ? "填写 API Key" : "已保存，留空不修改";
            ShowStatus("已保存。");
        }
        catch (Exception exception)
        {
            ShowStatus(exception.Message, InfoBarSeverity.Error);
        }
    }

    private async void Test_Click(object sender, RoutedEventArgs e)
    {
        TestButton.IsEnabled = false;
        ShowStatus("正在测试搜索…", InfoBarSeverity.Informational);
        try
        {
            var config = BuildConfig(includeKey: true);
            if (string.IsNullOrEmpty(config.ApiKeyProtected))
            {
                ShowStatus("请先填写 API Key。", InfoBarSeverity.Warning);
                return;
            }

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            var result = await new WebSearchService(config).SearchAsync("Mochi desktop assistant", 2, timeout.Token);
            var firstLine = result.Split('\n', 2)[0];
            ShowStatus(result.StartsWith("错误", StringComparison.Ordinal) ? result : "搜索成功：" + firstLine, result.StartsWith("错误", StringComparison.Ordinal) ? InfoBarSeverity.Error : InfoBarSeverity.Success);
        }
        catch (Exception exception)
        {
            ShowStatus(exception.Message, InfoBarSeverity.Error);
        }
        finally
        {
            TestButton.IsEnabled = true;
        }
    }
}
