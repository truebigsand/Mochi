using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace Mochi.App.Features.Overlay;

public sealed partial class OverlayAskPane : UserControl
{
    private readonly AppHost _host;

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
        ViewModel.MessagesUpdated += ScrollToBottom;
    }

    public OverlayAskViewModel ViewModel { get; }

    public void Refresh() => ViewModel.LoadMessages();

    public void FocusInput() => DispatcherQueue.TryEnqueue(() => AskInputBox.Focus(FocusState.Programmatic));

    public void DisposeSubscriptions()
    {
        ViewModel.MessagesUpdated -= ScrollToBottom;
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

        AskInputBox.Text = "";
        await ViewModel.SendAsync(text);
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
