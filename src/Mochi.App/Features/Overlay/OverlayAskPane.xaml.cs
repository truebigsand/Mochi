using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Mochi.App.Features.Chat;
using Windows.System;

namespace Mochi.App.Features.Overlay;

public sealed partial class OverlayAskPane : UserControl
{
    private readonly AppHost _host;
    private bool _stickyBottom = true;

    public OverlayAskPane(AppHost host)
    {
        _host = host;
        ViewModel = new OverlayAskViewModel(
            host.Conversations,
            host.Settings,
            host.Sessions,
            host.Events,
            host.Dispatcher);
        InitializeComponent();
        ViewModel.MessagesUpdated += OnMessagesUpdated;
    }

    public OverlayAskViewModel ViewModel { get; }

    public void Refresh()
    {
        _stickyBottom = true;
        ViewModel.LoadMessages();
    }

    public void FocusInput() => DispatcherQueue.TryEnqueue(() => AskInputBox.Focus(FocusState.Programmatic));

    public void DisposeSubscriptions()
    {
        ViewModel.MessagesUpdated -= OnMessagesUpdated;
        ViewModel.Dispose();
    }

    private void OnElementPrepared(ItemsRepeater sender, ItemsRepeaterElementPreparedEventArgs args)
    {
        if (args.Element is not Border bubble || args.Index < 0 || args.Index >= ViewModel.Messages.Count)
        {
            return;
        }

        var vm = ViewModel.Messages[args.Index];
        bubble.Background = _host.Theme.Brush(vm.IsUser ? "MochiUserBubbleBrush" : "MochiSurfaceAltBrush");
        bubble.HorizontalAlignment = vm.IsUser ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        bubble.Child = vm.IsUser
            ? new TextBlock
            {
                Text = vm.Text,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
                Foreground = _host.Theme.Brush("MochiTextBrush"),
            }
            : MarkdownRenderer.Render(vm.Text, _host.Theme, 13);
    }

    private void OnAskScrollViewChanged(object sender, ScrollViewerViewChangedEventArgs e)
    {
        var remaining = AskScroller.ScrollableHeight - AskScroller.VerticalOffset;
        _stickyBottom = remaining <= 60;
    }

    private void OnMessagesUpdated()
    {
        if (_stickyBottom)
        {
            ScrollToBottom();
        }
    }

    private void ScrollToBottom()
        => DispatcherQueue.TryEnqueue(() =>
            AskScroller.ChangeView(null, AskScroller.ScrollableHeight, null, disableAnimation: true));

    private async void SendCurrent()
    {
        var text = AskInputBox.Text;
        if (string.IsNullOrWhiteSpace(text) || !ViewModel.CanSend)
        {
            return;
        }

        _stickyBottom = true;
        AskInputBox.Text = "";
        var ok = await ViewModel.SendAsync(text);
        if (!ok && string.IsNullOrEmpty(AskInputBox.Text))
        {
            AskInputBox.Text = text;
            AskInputBox.SelectionStart = text.Length;
        }
    }

    private void OnSendClicked(object sender, RoutedEventArgs e) => SendCurrent();

    private void OnInputKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            SendCurrent();
        }
    }
}
