using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace Mochi.App.Features.Overlay;

public sealed partial class OverlayCapturePane : UserControl
{
    private readonly AppHost _host;
    private readonly DispatcherTimer _hintTimer;

    public event Action? OpenAllCapturesRequested;

    public OverlayCapturePane(AppHost host)
    {
        _host = host;
        ViewModel = new OverlayCaptureViewModel(
            host.Captures,
            host.Events,
            host.Clipboard,
            host.Dispatcher,
            host.Services.GetService<ILogger<OverlayCaptureViewModel>>(),
            host.Todos,
            host.Attachments);
        InitializeComponent();

        _hintTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        _hintTimer.Tick += (_, _) => ResetHint();
        ViewModel.HintRequested += ShowHint;
    }

    public OverlayCaptureViewModel ViewModel { get; }

    public void Refresh() => ViewModel.Refresh();

    public void FocusInput() => DispatcherQueue.TryEnqueue(() => CaptureInputBox.Focus(FocusState.Programmatic));

    public void ShowHint(string text, bool isError = false, bool canUndo = false)
    {
        CaptureHintText.Text = text;
        CaptureHintText.Foreground = _host.Theme.Brush(isError ? "MochiDangerBrush" : "MochiSuccessBrush");
        UndoConvertButton.Visibility = canUndo ? Visibility.Visible : Visibility.Collapsed;
        _hintTimer.Stop();
        _hintTimer.Interval = TimeSpan.FromSeconds(canUndo ? 5.0 : 2.5);
        _hintTimer.Start();
    }

    public void ResetHintIfIdle()
    {
        if (!_hintTimer.IsEnabled)
        {
            ResetHint();
        }
    }

    public void DisposeSubscriptions()
    {
        _hintTimer.Stop();
        ViewModel.HintRequested -= ShowHint;
        ViewModel.Dispose();
    }

    private void ResetHint()
    {
        _hintTimer.Stop();
        UndoConvertButton.Visibility = Visibility.Collapsed;
        CaptureHintText.Text = "支持拖入文本或文件";
        CaptureHintText.Foreground = _host.Theme.Brush("MochiTextMutedBrush");
    }

    private void SaveCurrent()
    {
        if (ViewModel.SaveCapture(CaptureInputBox.Text))
        {
            CaptureInputBox.Text = "";
        }
    }

    private void OnInputTextChanged(object sender, TextChangedEventArgs e)
        => SaveCaptureButton.IsEnabled = !string.IsNullOrWhiteSpace(CaptureInputBox.Text);

    private void OnInputKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
        {
            return;
        }

        var ctrl = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control);
        if ((ctrl & CoreVirtualKeyStates.Down) == CoreVirtualKeyStates.Down)
        {
            e.Handled = true;
            SaveCurrent();
        }
    }

    private void OnSaveClicked(object sender, RoutedEventArgs e) => SaveCurrent();
    private void OnUndoConvertClicked(object sender, RoutedEventArgs e) => ViewModel.UndoLastConvert();
    private void OnOpenCapturesClicked(object sender, RoutedEventArgs e) => OpenAllCapturesRequested?.Invoke();

    private void OnToTodoClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: OverlayCaptureRowVm row })
        {
            ViewModel.ConvertToTodo(row);
        }
    }

    private void OnCopyClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: OverlayCaptureRowVm row })
        {
            ViewModel.Copy(row);
        }
    }

    private void OnDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: OverlayCaptureRowVm row })
        {
            ViewModel.Delete(row);
        }
    }
}
