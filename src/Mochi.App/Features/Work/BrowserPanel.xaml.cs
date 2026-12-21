using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.Web.WebView2.Core;
using Mochi.Core.Security;
using Windows.System;

namespace Mochi.App.Features.Work;

public sealed partial class BrowserPanel : UserControl
{
    private readonly string _userDataFolder;
    private CoreWebView2? _core;
    private Task<bool>? _initTask;
    private bool _initialized;
    private bool _disposed;

    public BrowserPanel(string userDataFolder)
    {
        _userDataFolder = userDataFolder;
        InitializeComponent();
        Loaded += OnLoaded;
    }

    public void DisposeSubscriptions()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Loaded -= OnLoaded;
        if (_core is not null)
        {
            _core.NavigationStarting -= OnNavigationStarting;
            _core.NewWindowRequested -= OnNewWindowRequested;
            _core.NavigationCompleted -= OnNavigationCompleted;
            _core = null;
        }

        try
        {
            WebView.Close();
        }
        catch (Exception)
        {
        }
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_disposed)
        {
            await EnsureInitializedAsync();
        }
    }

    private Task<bool> EnsureInitializedAsync()
    {
        if (_disposed)
        {
            return Task.FromResult(false);
        }

        if (_initialized)
        {
            return Task.FromResult(true);
        }

        _initTask ??= InitializeCoreAsync();
        return _initTask;
    }

    private async Task<bool> InitializeCoreAsync()
    {
        try
        {
            Directory.CreateDirectory(_userDataFolder);
            var env = await CoreWebView2Environment.CreateWithOptionsAsync(null, _userDataFolder, null);
            if (_disposed)
            {
                return false;
            }

            await WebView.EnsureCoreWebView2Async(env);
            if (_disposed)
            {
                return false;
            }

            var core = WebView.CoreWebView2;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsWebMessageEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;

            _core = core;
            core.NavigationStarting += OnNavigationStarting;
            core.NewWindowRequested += OnNewWindowRequested;
            core.NavigationCompleted += OnNavigationCompleted;
            _initialized = true;
            return true;
        }
        catch (Exception ex)
        {
            _initTask = null;
            if (!_disposed)
            {
                StatusText.Text = "WebView2 不可用：" + ex.Message;
                StatusText.Visibility = Visibility.Visible;
            }

            return false;
        }
    }

    private void OnNavigationStarting(CoreWebView2 sender, CoreWebView2NavigationStartingEventArgs e)
    {
        var isBlank = string.Equals(e.Uri, "about:blank", StringComparison.OrdinalIgnoreCase);
        if (!isBlank && !NetworkGuard.IsHttpOrHttps(e.Uri, out Uri? _))
        {
            e.Cancel = true;
            StatusText.Text = "仅允许访问 http/https 地址。";
            StatusText.Visibility = Visibility.Visible;
        }
        else
        {
            StatusText.Visibility = Visibility.Collapsed;
            if (!isBlank)
            {
                AddressBox.Text = e.Uri;
            }
        }
    }

    private void OnNewWindowRequested(CoreWebView2 sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        if (NetworkGuard.IsHttpOrHttps(e.Uri, out Uri? _))
        {
            e.Handled = true;
            sender.Navigate(e.Uri);
        }
        else
        {
            e.Handled = true;
            StatusText.Text = "已阻止非 http/https 弹出链接。";
            StatusText.Visibility = Visibility.Visible;
        }
    }

    private void OnNavigationCompleted(CoreWebView2 sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
        {
            StatusText.Text = $"页面加载失败：{e.WebErrorStatus}";
            StatusText.Visibility = Visibility.Visible;
        }
    }

    private async void Navigate()
    {
        if (!await EnsureInitializedAsync() || _disposed)
        {
            return;
        }

        var raw = AddressBox.Text.Trim();
        if (raw.Length == 0)
        {
            return;
        }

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

        try
        {
            StatusText.Visibility = Visibility.Collapsed;
            WebView.Source = uri;
        }
        catch (Exception ex)
        {
            StatusText.Text = "跳转失败：" + ex.Message;
            StatusText.Visibility = Visibility.Visible;
        }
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
