using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.Web.WebView2.Core;
using Mochi.Core.Security;
using Windows.System;

namespace Mochi.App.Features.Work;

public sealed partial class BrowserPanel : UserControl
{
    private bool _initialized;

    public BrowserPanel()
    {
        InitializeComponent();
        Loaded += async (_, _) => await EnsureInitializedAsync();
    }

    private async Task EnsureInitializedAsync()
    {
        if (_initialized) return;
        try
        {
            await WebView.EnsureCoreWebView2Async();
            WebView.CoreWebView2.NavigationStarting += (_, e) =>
            {
                if (!NetworkGuard.IsHttpOrHttps(e.Uri, out Uri? _) && e.Uri != "about:blank")
                {
                    e.Cancel = true;
                    StatusText.Text = "仅允许访问 http/https 地址。";
                    StatusText.Visibility = Visibility.Visible;
                }
                else
                {
                    StatusText.Visibility = Visibility.Collapsed;
                    if (e.Uri != "about:blank")
                    {
                        AddressBox.Text = e.Uri;
                    }
                }
            };
            WebView.CoreWebView2.NavigationCompleted += (_, e) =>
            {
                if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                {
                    StatusText.Text = $"页面加载失败：{e.WebErrorStatus}";
                    StatusText.Visibility = Visibility.Visible;
                }
            };
            _initialized = true;
        }
        catch (Exception ex)
        {
            StatusText.Text = "WebView2 不可用：" + ex.Message;
            StatusText.Visibility = Visibility.Visible;
        }
    }

    private async void Navigate()
    {
        await EnsureInitializedAsync();
        if (!_initialized) return;

        var raw = AddressBox.Text.Trim();
        if (raw.Length == 0) return;
        if (!raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            raw = "https://" + raw;
        }

        if (!NetworkGuard.IsHttpOrHttps(raw, out var uri) || uri is null)
        {
            StatusText.Text = "请输入有效的 http:// 或 https:// 网址。";
            StatusText.Visibility = Visibility.Visible;
            return;
        }

        StatusText.Visibility = Visibility.Collapsed;
        WebView.Source = uri;
    }

    private void OnGoClicked(object sender, RoutedEventArgs e) => Navigate();
    private void OnAddressKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            Navigate();
        }
    }

    private void OnBackClicked(object sender, RoutedEventArgs e)
    {
        if (WebView.CanGoBack) WebView.GoBack();
    }

    private void OnReloadClicked(object sender, RoutedEventArgs e)
    {
        if (_initialized) WebView.Reload();
    }
}
