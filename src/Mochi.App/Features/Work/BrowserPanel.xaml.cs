using System.Net;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.Web.WebView2.Core;
using Mochi.App.Services;
using Windows.System;

namespace Mochi.App.Features.Work;

public sealed partial class BrowserPanel : UserControl
{
    private bool _ready;
    private bool _initializing;
    private bool _eventsAttached;
    private bool _disposed;
    private string? _initError;

    public BrowserPanel()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_ready || _initializing || _disposed)
        {
            return;
        }

        _initializing = true;
        try
        {
            await Web.EnsureCoreWebView2Async();
            if (_disposed)
            {
                return;
            }

            _ready = true;
            _initError = null;
            if (!_eventsAttached && Web.CoreWebView2 is { } core)
            {
                core.NavigationCompleted += OnNavigationCompleted;
                core.SourceChanged += OnSourceChanged;
                core.NavigationStarting += OnNavigationStarting;
                core.NewWindowRequested += OnNewWindowRequested;
                _eventsAttached = true;
            }
        }
        catch (Exception exception)
        {
            _initError = exception.Message;
            StatusBar.ShowMessage("浏览器不可用：" + exception.Message, InfoBarSeverity.Warning);
        }
        finally
        {
            _initializing = false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Loaded -= OnLoaded;
        try
        {
            if (_eventsAttached && Web.CoreWebView2 is { } core)
            {
                core.NavigationCompleted -= OnNavigationCompleted;
                core.SourceChanged -= OnSourceChanged;
                core.NavigationStarting -= OnNavigationStarting;
                core.NewWindowRequested -= OnNewWindowRequested;
                _eventsAttached = false;
            }

            Web.Close();
        }
        catch (Exception)
        {
        }
    }

    private void OnNavigationCompleted(CoreWebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        UpdateAddress();
        UpdateNavigation();
        if (!args.IsSuccess && args.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled && !StatusBar.IsOpen)
        {
            StatusBar.ShowMessage($"页面加载失败：{args.WebErrorStatus}", InfoBarSeverity.Warning);
        }
    }

    private void OnSourceChanged(CoreWebView2 sender, CoreWebView2SourceChangedEventArgs args) => UpdateAddress();

    private void OnNavigationStarting(CoreWebView2 sender, CoreWebView2NavigationStartingEventArgs args)
    {
        if (Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
        {
            StatusBar.IsOpen = false;
            BrowserEmpty.Visibility = Visibility.Collapsed;
            return;
        }

        if (!string.Equals(args.Uri, "about:blank", StringComparison.OrdinalIgnoreCase))
        {
            args.Cancel = true;
            StatusBar.ShowMessage("已阻止非 http/https 导航。", InfoBarSeverity.Warning);
        }
    }

    private void OnNewWindowRequested(CoreWebView2 sender, CoreWebView2NewWindowRequestedEventArgs args)
    {
        args.Handled = true;
        if (Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
        {
            sender.Navigate(uri.AbsoluteUri);
        }
    }

    private void UpdateAddress()
    {
        var source = Web.CoreWebView2?.Source;
        if (!string.IsNullOrEmpty(source))
        {
            AddressBox.Text = source;
        }
    }

    private void UpdateNavigation()
    {
        BackButton.IsEnabled = _ready && Web.CanGoBack;
        ForwardButton.IsEnabled = _ready && Web.CanGoForward;
    }

    private void Navigate(string? input)
    {
        var raw = (input ?? "").Trim();
        if (raw.Length == 0)
        {
            StatusBar.ShowMessage("请输入网址。", InfoBarSeverity.Informational);
            return;
        }

        if (!_ready)
        {
            ShowNotReady();
            return;
        }

        if (!TryResolveTargetUri(raw, out var uri, out var error))
        {
            StatusBar.ShowMessage(error ?? "只支持 http/https 网址。", InfoBarSeverity.Warning);
            return;
        }

        try
        {
            Web.Source = uri!;
            AddressBox.Text = uri!.AbsoluteUri;
            BrowserEmpty.Visibility = Visibility.Collapsed;
        }
        catch (Exception exception)
        {
            StatusBar.ShowMessage(exception.Message, InfoBarSeverity.Error);
        }
    }

    private static bool TryResolveTargetUri(string raw, out Uri? uri, out string? error)
    {
        uri = null;
        error = null;
        if (raw.Contains("://", StringComparison.Ordinal))
        {
            if (Uri.TryCreate(raw, UriKind.Absolute, out var explicitUri) && explicitUri.Scheme is "http" or "https")
            {
                uri = explicitUri;
                return true;
            }

            error = "只支持 http/https 网址。";
            return false;
        }

        if (IsLocalAddress(raw))
        {
            if (Uri.TryCreate("http://" + raw, UriKind.Absolute, out uri))
            {
                return true;
            }
        }

        if (!raw.Contains(' ') && !raw.Contains('#') && raw.Contains('.'))
        {
            var hostCandidate = raw.Split('/', 2)[0].Split(':', 2)[0];
            if (IPAddress.TryParse(hostCandidate, out var ip) && IPAddress.IsLoopback(ip))
            {
                return Uri.TryCreate("http://" + raw, UriKind.Absolute, out uri);
            }

            if (hostCandidate.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '.' or '-'))
            {
                return Uri.TryCreate("https://" + raw, UriKind.Absolute, out uri);
            }
        }

        uri = new Uri("https://www.bing.com/search?q=" + Uri.EscapeDataString(raw));
        return true;
    }

    private static bool IsLocalAddress(string raw)
    {
        var head = raw.Split('/', 2)[0];
        return head.Equals("localhost", StringComparison.OrdinalIgnoreCase)
               || head.StartsWith("localhost:", StringComparison.OrdinalIgnoreCase)
               || head.StartsWith("127.0.0.1", StringComparison.Ordinal)
               || head.StartsWith("[::1]", StringComparison.Ordinal);
    }

    private void ShowNotReady()
    {
        if (_initError is null)
        {
            StatusBar.ShowMessage("浏览器正在初始化，请稍候。", InfoBarSeverity.Informational);
        }
        else
        {
            StatusBar.ShowMessage("浏览器不可用：" + _initError, InfoBarSeverity.Warning);
        }
    }

    private void Go_Click(object sender, RoutedEventArgs e) => Navigate(AddressBox.Text);

    private void AddressBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            Navigate(AddressBox.Text);
        }
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (_ready && Web.CanGoBack)
        {
            try
            {
                Web.GoBack();
            }
            catch (Exception exception)
            {
                StatusBar.ShowMessage(exception.Message, InfoBarSeverity.Warning);
            }
        }
    }

    private void Forward_Click(object sender, RoutedEventArgs e)
    {
        if (_ready && Web.CanGoForward)
        {
            try
            {
                Web.GoForward();
            }
            catch (Exception exception)
            {
                StatusBar.ShowMessage(exception.Message, InfoBarSeverity.Warning);
            }
        }
    }

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (!_ready)
        {
            ShowNotReady();
            return;
        }

        try
        {
            Web.Reload();
        }
        catch (Exception exception)
        {
            StatusBar.ShowMessage("刷新失败：" + exception.Message, InfoBarSeverity.Warning);
        }
    }
}
