using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Mochi.App.Controls;

public sealed partial class BrowserPanel : UserControl
{
    private bool _ready;
    private string? _initError;

    public BrowserPanel()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_ready)
        {
            return;
        }

        try
        {
            await Web.EnsureCoreWebView2Async();
            _ready = true;
            _initError = null;
            Web.CoreWebView2.NavigationCompleted += (_, _) =>
            {
                UpdateAddress();
                UpdateNavigation();
            };
            Web.CoreWebView2.SourceChanged += (_, _) => UpdateAddress();
            Web.CoreWebView2.NavigationStarting += (_, args) =>
            {
                StatusBar.IsOpen = false;
                if (args.Uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || args.Uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    BrowserEmpty.Visibility = Visibility.Collapsed;
                }
            };
        }
        catch (Exception exception)
        {
            _initError = exception.Message;
            ShowStatus("浏览器不可用：" + exception.Message, InfoBarSeverity.Warning);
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
            ShowStatus("请输入网址。", InfoBarSeverity.Informational);
            return;
        }

        if (!_ready)
        {
            ShowNotReady();
            return;
        }

        string target;
        if (raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            target = raw;
        }
        else if (!raw.Contains(' ') && raw.Contains('.'))
        {
            target = "https://" + raw;
        }
        else
        {
            target = "https://www.bing.com/search?q=" + Uri.EscapeDataString(raw);
        }

        if (!Uri.TryCreate(target, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            ShowStatus("只支持 http/https 网址。", InfoBarSeverity.Warning);
            return;
        }

        try
        {
            Web.Source = uri;
            AddressBox.Text = uri.AbsoluteUri;
            BrowserEmpty.Visibility = Visibility.Collapsed;
        }
        catch (Exception exception)
        {
            ShowStatus(exception.Message, InfoBarSeverity.Error);
        }
    }

    private void ShowNotReady()
    {
        if (_initError is null)
        {
            ShowStatus("浏览器正在初始化，请稍候。", InfoBarSeverity.Informational);
        }
        else
        {
            ShowStatus("浏览器不可用：" + _initError, InfoBarSeverity.Warning);
        }
    }

    private void ShowStatus(string message, InfoBarSeverity severity)
    {
        StatusBar.Severity = severity;
        StatusBar.Title = "";
        StatusBar.Message = message;
        StatusBar.IsOpen = true;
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
            Web.GoBack();
        }
    }

    private void Forward_Click(object sender, RoutedEventArgs e)
    {
        if (_ready && Web.CanGoForward)
        {
            Web.GoForward();
        }
    }

    private void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (!_ready)
        {
            ShowNotReady();
            return;
        }

        Web.Reload();
    }
}
