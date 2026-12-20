using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Mochi.App.Services;
using Mochi.Core.Domain;
using Mochi.Core.Storage;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.System;
using WinRT.Interop;

namespace Mochi.App.Shell;

public sealed partial class OverlayWindow : Window
{
    private const int CollapsedSizeDip = 64;
    private const int ExpandedWidthDip = 328;
    private const int ExpandedHeightDip = 452;
    private const int SnapThresholdDip = 18;

    private readonly AppHost _host;
    private readonly Action _showMain;
    private readonly bool _acrylicSupported;
    private bool _expanded;
    private bool _askTab = true;
    private bool _dragging;
    private bool _movedDuringDrag;
    private POINT _dragStartCursor;
    private PointInt32 _dragStartWindow;
    private bool _forceClose;
    private string? _overlayConversationId;

    public OverlayWindow(AppHost host, Action showMain)
    {
        _host = host;
        _showMain = showMain;
        InitializeComponent();

        ConfigureWindow();
        _acrylicSupported = CheckAcrylicSupported();
        RestorePosition();
        ApplyBadgeAppearance();
        UpdateBackdropForState();
        UpdateTabStyles();
        RefreshRecentCaptures();

        _host.Theme.ThemeChanged += OnThemeChanged;
        _host.Events.Published += OnAppEvent;
        AppWindow.Closing += OnAppWindowClosing;
    }

    public bool IsShown { get; private set; }

    public void ShowOverlay()
    {
        IsShown = true;
        AppWindow.Show();
        AppWindow.IsShownInSwitchers = false;
        ApplyTopmost();
        ApplyBadgeAppearance();
        UpdateBackdropForState();
    }

    public void HideOverlay()
    {
        IsShown = false;
        AppWindow.Hide();
    }

    public bool ToggleOverlay()
    {
        if (IsShown)
        {
            HideOverlay();
        }
        else
        {
            ShowOverlay();
        }

        return IsShown;
    }

    public void ApplyTopmost()
    {
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = _host.Settings.Get(SettingKeys.OverlayTopmost, true);
        }
    }

    public void ForceClose()
    {
        _forceClose = true;
        _host.Theme.ThemeChanged -= OnThemeChanged;
        _host.Events.Published -= OnAppEvent;
        Close();
    }

    public void SetExpanded(bool expanded)
    {
        _expanded = expanded;
        CollapsedBadge.Visibility = expanded ? Visibility.Collapsed : Visibility.Visible;
        ExpandedPanel.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;

        var scale = GetDpiScale();
        var size = expanded
            ? new SizeInt32(Scale(ExpandedWidthDip, scale), Scale(ExpandedHeightDip, scale))
            : new SizeInt32(Scale(CollapsedSizeDip, scale), Scale(CollapsedSizeDip, scale));
        var pos = AppWindow.Position;
        var work = GetWorkArea(pos);

        var newX = Math.Clamp(pos.X, work.X, Math.Max(work.X, work.X + work.Width - size.Width));
        var newY = Math.Clamp(pos.Y, work.Y, Math.Max(work.Y, work.Y + work.Height - size.Height));
        AppWindow.MoveAndResize(new RectInt32(newX, newY, size.Width, size.Height));

        if (expanded)
        {
            RefreshRecentCaptures();
            if (_askTab)
            {
                RenderAskMessages();
                DispatcherQueue.TryEnqueue(() => AskInputBox.Focus(FocusState.Programmatic));
            }
            else
            {
                DispatcherQueue.TryEnqueue(() => CaptureInputBox.Focus(FocusState.Programmatic));
            }
        }

        UpdateBackdropForState();
        UpdateWindowRegion();
    }

    private void ConfigureWindow()
    {
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsAlwaysOnTop = _host.Settings.Get(SettingKeys.OverlayTopmost, true);
        }

        try
        {
            AppWindow.IsShownInSwitchers = false;
        }
        catch (Exception)
        {
        }

        // 剥离标题栏/可变边框样式并标记为工具窗，允许窗口真正缩至 64×64 且不出现在任务栏/Alt+Tab。
        try
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            var exStyle = GetWindowLongPtr(hwnd, -20).ToInt64();
            exStyle = (exStyle & ~0x00040000L) | 0x80L;
            SetWindowLongPtr(hwnd, -20, new IntPtr(exStyle));
            var style = GetWindowLongPtr(hwnd, -16).ToInt64();
            style &= ~(0x00C00000L | 0x00040000L);
            SetWindowLongPtr(hwnd, -16, new IntPtr(style));
            SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0004 | 0x0020);
        }
        catch (Exception)
        {
        }

        RemoveDwmBorder(roundCorners: false);
        var scale = GetDpiScale();
        AppWindow.Resize(new SizeInt32(Scale(CollapsedSizeDip, scale), Scale(CollapsedSizeDip, scale)));
    }

    private void RestorePosition()
    {
        var scale = GetDpiScale();
        var collapsedPx = Scale(CollapsedSizeDip, scale);
        var work = GetPrimaryWorkArea();
        var defaultX = work.X + work.Width - collapsedPx - Scale(28, scale);
        var defaultY = work.Y + work.Height - collapsedPx - Scale(72, scale);
        var x = _host.Settings.Get(SettingKeys.OverlayX, defaultX);
        var y = _host.Settings.Get(SettingKeys.OverlayY, defaultY);
        var targetWork = GetWorkArea(new PointInt32(x, y));
        var clampedX = Math.Clamp(x, targetWork.X, Math.Max(targetWork.X, targetWork.X + targetWork.Width - collapsedPx));
        var clampedY = Math.Clamp(y, targetWork.Y, Math.Max(targetWork.Y, targetWork.Y + targetWork.Height - collapsedPx));
        AppWindow.Move(new PointInt32(clampedX, clampedY));
    }

    private void ApplyBadgeAppearance()
    {
        if (_host.Theme.Palette == ThemePalette.Mochi)
        {
            CollapsedBadge.CornerRadius = new CornerRadius(32);
            BadgeText.Text = "麻";
        }
        else
        {
            CollapsedBadge.CornerRadius = new CornerRadius(16);
            BadgeText.Text = "M";
        }

        UpdateWindowRegion();
    }

    private static bool CheckAcrylicSupported()
    {
        try
        {
            return Microsoft.UI.Composition.SystemBackdrops.DesktopAcrylicController.IsSupported();
        }
        catch (Exception)
        {
            return false;
        }
    }

    private void UpdateBackdropForState()
    {
        if (_expanded && _acrylicSupported)
        {
            // 仅展开态启用 Acrylic，避免收起态悬浮球两侧透出长方形亚克力框。
            if (SystemBackdrop is not DesktopAcrylicBackdrop)
            {
                SystemBackdrop = new DesktopAcrylicBackdrop();
            }

            ExpandedPanel.Background = _host.Theme.Brush("MochiAcrylicPanelBrush");
        }
        else
        {
            SystemBackdrop = null;
            if (_expanded)
            {
                ExpandedPanel.Background = _host.Theme.Brush("MochiSurfaceBrush");
            }
        }
    }

    private void RemoveDwmBorder(bool roundCorners)
    {
        try
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            // DWMWA_COLOR_NONE = 0xFFFFFFFE，消除无边框窗口默认的白色/灰色 DWM 外框。
            var borderNone = unchecked((int)0xFFFFFFFE);
            DwmSetWindowAttribute(hwnd, 34, ref borderNone, sizeof(int));
            var cornerPref = roundCorners ? 2 : 1; // DWMWCP_ROUND : DWMWCP_DONOTROUND
            DwmSetWindowAttribute(hwnd, 33, ref cornerPref, sizeof(int));
        }
        catch (Exception)
        {
        }
    }

    private void UpdateWindowRegion()
    {
        try
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            if (_expanded)
            {
                // 展开态使用 Windows 11 原生 DWM 圆角 + 投影，同时移除 DWM 系统描边。
                var cornerPref = 2; // DWMWCP_ROUND
                var hr = DwmSetWindowAttribute(hwnd, 33, ref cornerPref, sizeof(int));
                var borderNone = unchecked((int)0xFFFFFFFE);
                DwmSetWindowAttribute(hwnd, 34, ref borderNone, sizeof(int));
                if (hr == 0)
                {
                    SetWindowRgn(hwnd, IntPtr.Zero, bRedraw: true);
                    return;
                }
            }
            else
            {
                RemoveDwmBorder(roundCorners: false);
            }

            var dpiScale = GetDpiScale();
            var winW = AppWindow.Size.Width;
            var winH = AppWindow.Size.Height;
            IntPtr rgn;
            if (_expanded)
            {
                var r = Scale(8, dpiScale);
                rgn = CreateRoundRectRgn(0, 0, winW + 1, winH + 1, r * 2, r * 2);
            }
            else
            {
                var badgePx = Scale(64, dpiScale);
                var left = Math.Max(0, (winW - badgePx) / 2);
                var top = Math.Max(0, (winH - badgePx) / 2);
                rgn = _host.Theme.Palette == ThemePalette.Mochi
                    ? CreateEllipticRgn(left, top, left + badgePx + 1, top + badgePx + 1)
                    : CreateRoundRectRgn(left, top, left + badgePx + 1, top + badgePx + 1, Scale(32, dpiScale), Scale(32, dpiScale));
            }

            if (rgn != IntPtr.Zero)
            {
                if (SetWindowRgn(hwnd, rgn, bRedraw: true) == 0)
                {
                    DeleteObject(rgn);
                }
            }
        }
        catch (Exception)
        {
        }
    }

    private void UpdateTabStyles()
    {
        AskTabButton.Style = Application.Current.Resources[_askTab ? "SegmentButtonActiveStyle" : "SegmentButtonStyle"] as Style;
        CaptureTabButton.Style = Application.Current.Resources[!_askTab ? "SegmentButtonActiveStyle" : "SegmentButtonStyle"] as Style;

        AskPane.Visibility = _askTab ? Visibility.Visible : Visibility.Collapsed;
        CapturePane.Visibility = !_askTab ? Visibility.Visible : Visibility.Collapsed;
    }

    private string EnsureOverlayConversation()
    {
        if (_overlayConversationId is not null && _host.Conversations.Get(_overlayConversationId) is not null)
        {
            return _overlayConversationId;
        }

        var saved = _host.Settings.Get<string?>(SettingKeys.OverlayConversationId, null);
        if (!string.IsNullOrWhiteSpace(saved) && _host.Conversations.Get(saved) is not null)
        {
            _overlayConversationId = saved;
            return saved;
        }

        var conv = _host.Conversations.Create("悬浮快问", AppMode.Daily, ConversationOrigin.Overlay);
        _overlayConversationId = conv.Id;
        _host.Settings.Set(SettingKeys.OverlayConversationId, conv.Id);
        return conv.Id;
    }

    private void RenderAskMessages()
    {
        AskMessagesPanel.Children.Clear();
        var convId = EnsureOverlayConversation();
        var messages = _host.Conversations.GetMessages(convId).TakeLast(12).ToList();
        if (messages.Count == 0)
        {
            AskMessagesPanel.Children.Add(new TextBlock
            {
                Text = "输入一句话即可快速提问；点击右上角可投递到主窗口继续。",
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = _host.Theme.Brush("MochiTextMutedBrush"),
                Margin = new Thickness(4, 12, 4, 4),
            });
            return;
        }

        foreach (var msg in messages)
        {
            var text = string.Join("\n", msg.Blocks.Where(b => b.Kind == BlockKind.Text && !string.IsNullOrWhiteSpace(b.Text)).Select(b => b.Text));
            var err = msg.Blocks.FirstOrDefault(b => b.Kind == BlockKind.Error)?.ErrorMessage;
            if (string.IsNullOrWhiteSpace(text) && !string.IsNullOrWhiteSpace(err))
            {
                text = "错误：" + err;
            }
            else if (string.IsNullOrWhiteSpace(text) && msg.Status == MessageStatus.Streaming)
            {
                text = "正在生成…";
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            var isUser = msg.Role == MessageRole.User;
            var bubble = new Border
            {
                Background = _host.Theme.Brush(isUser ? "MochiUserBubbleBrush" : "MochiSurfaceAltBrush"),
                BorderBrush = _host.Theme.Brush("MochiBorderBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 7, 10, 7),
                HorizontalAlignment = isUser ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                MaxWidth = 260,
                Child = new TextBlock
                {
                    Text = text.Trim(),
                    FontSize = 12.5,
                    TextWrapping = TextWrapping.Wrap,
                    IsTextSelectionEnabled = true,
                    Foreground = _host.Theme.Brush("MochiTextBrush"),
                },
            };
            AskMessagesPanel.Children.Add(bubble);
        }

        AskScroller.ChangeView(null, AskScroller.ScrollableHeight, null, true);
    }

    private void RefreshRecentCaptures()
    {
        RecentCapturesPanel.Children.Clear();
        var items = _host.Captures.List(limit: 5);
        foreach (var item in items)
        {
            RecentCapturesPanel.Children.Add(new Border
            {
                Background = _host.Theme.Brush("MochiSurfaceAltBrush"),
                BorderBrush = _host.Theme.Brush("MochiBorderBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 6, 8, 6),
                Child = new StackPanel
                {
                    Spacing = 2,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = item.Text,
                            FontSize = 12,
                            MaxLines = 2,
                            TextWrapping = TextWrapping.Wrap,
                            TextTrimming = TextTrimming.CharacterEllipsis,
                            Foreground = _host.Theme.Brush("MochiTextBrush"),
                        },
                        new TextBlock
                        {
                            Text = $"{AppUtilities.CaptureSourceLabel(item.Source)} · {AppUtilities.FormatRelativeTime(item.CreatedAt)}",
                            FontSize = 10.5,
                            Foreground = _host.Theme.Brush("MochiTextMutedBrush"),
                        },
                    },
                },
            });
        }
    }

    private void OnBadgePointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!e.GetCurrentPoint(CollapsedBadge).Properties.IsLeftButtonPressed)
        {
            return;
        }

        BeginDrag(sender as UIElement, e);
    }

    private void OnHeaderPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!e.GetCurrentPoint(PanelHeader).Properties.IsLeftButtonPressed)
        {
            return;
        }

        BeginDrag(sender as UIElement, e);
    }

    private void BeginDrag(UIElement? element, PointerRoutedEventArgs e)
    {
        _dragging = true;
        _movedDuringDrag = false;
        GetCursorPos(out _dragStartCursor);
        _dragStartWindow = AppWindow.Position;
        element?.CapturePointer(e.Pointer);
    }

    private void OnBadgePointerMoved(object sender, PointerRoutedEventArgs e) => ContinueDrag();
    private void OnHeaderPointerMoved(object sender, PointerRoutedEventArgs e) => ContinueDrag();

    private void ContinueDrag()
    {
        if (!_dragging)
        {
            return;
        }

        GetCursorPos(out var current);
        var dx = current.X - _dragStartCursor.X;
        var dy = current.Y - _dragStartCursor.Y;
        if (Math.Abs(dx) > 4 || Math.Abs(dy) > 4)
        {
            _movedDuringDrag = true;
        }

        AppWindow.Move(new PointInt32(_dragStartWindow.X + dx, _dragStartWindow.Y + dy));
    }

    private void OnBadgePointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        var wasClick = !_movedDuringDrag;
        EndDrag(sender as UIElement, e);
        if (wasClick)
        {
            SetExpanded(true);
        }
    }

    private void OnHeaderPointerReleased(object sender, PointerRoutedEventArgs e) => EndDrag(sender as UIElement, e);

    private void EndDrag(UIElement? element, PointerRoutedEventArgs e)
    {
        _dragging = false;
        element?.ReleasePointerCapture(e.Pointer);
        ApplyEdgeSnapAndSave();
    }

    private void ApplyEdgeSnapAndSave()
    {
        var pos = AppWindow.Position;
        var size = AppWindow.Size;
        var work = GetWorkArea(pos);
        var targetX = pos.X;
        var targetY = Math.Clamp(pos.Y, work.Y, Math.Max(work.Y, work.Y + work.Height - size.Height));

        var snapThreshold = Scale(SnapThresholdDip, GetDpiScale());
        if (_host.Settings.Get(SettingKeys.OverlaySnapEdge, true))
        {
            if (Math.Abs(pos.X - work.X) <= snapThreshold)
            {
                targetX = work.X;
            }
            else if (Math.Abs((pos.X + size.Width) - (work.X + work.Width)) <= snapThreshold)
            {
                targetX = work.X + work.Width - size.Width;
            }
        }

        AppWindow.Move(new PointInt32(targetX, targetY));
        _host.Settings.Set(SettingKeys.OverlayX, targetX);
        _host.Settings.Set(SettingKeys.OverlayY, targetY);
    }

    private void OnBadgeRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        var menu = new MenuFlyout();
        var toggleItem = new MenuFlyoutItem { Text = _expanded ? "收起悬浮窗" : "展开悬浮窗" };
        toggleItem.Click += (_, _) => SetExpanded(!_expanded);
        menu.Items.Add(toggleItem);

        var openMainItem = new MenuFlyoutItem { Text = "打开主窗口" };
        openMainItem.Click += (_, _) => _showMain();
        menu.Items.Add(openMainItem);

        var themeItem = new MenuFlyoutItem { Text = _host.Theme.Palette == ThemePalette.Neutral ? "切到麻薯粉主题" : "切到中性石墨主题" };
        themeItem.Click += (_, _) => _host.Theme.TogglePalette();
        menu.Items.Add(themeItem);

        menu.Items.Add(new MenuFlyoutSeparator());

        var hideItem = new MenuFlyoutItem { Text = "隐藏悬浮窗" };
        hideItem.Click += (_, _) =>
        {
            HideOverlay();
            _host.Settings.Set(SettingKeys.OverlayVisible, false);
        };
        menu.Items.Add(hideItem);

        menu.MenuFlyoutPresenterStyle = null;
        if (menu.Items.Count > 0)
        {
            foreach (var item in menu.Items)
            {
                item.RequestedTheme = _host.Theme.CurrentElementTheme;
            }
        }

        // 显式指定位置，避免 WinUI 3 FlyoutPlacementMode.Auto 崩溃。
        var placement = AppWindow.Position.Y < GetWorkArea(AppWindow.Position).Height / 2
            ? FlyoutPlacementMode.Bottom
            : FlyoutPlacementMode.Top;
        menu.ShowAt(sender as FrameworkElement ?? RootGrid, new FlyoutShowOptions { Placement = placement });
    }

    private void OnAskTabClicked(object sender, RoutedEventArgs e)
    {
        _askTab = true;
        UpdateTabStyles();
        RenderAskMessages();
    }

    private void OnCaptureTabClicked(object sender, RoutedEventArgs e)
    {
        _askTab = false;
        UpdateTabStyles();
        RefreshRecentCaptures();
    }

    private void OnCollapseClicked(object sender, RoutedEventArgs e) => SetExpanded(false);

    private void OnDeliverClicked(object sender, RoutedEventArgs e)
    {
        _showMain();
        if (_askTab)
        {
            var convId = EnsureOverlayConversation();
            _host.Navigation.OpenConversation(convId);
        }
        else if (!string.IsNullOrWhiteSpace(CaptureInputBox.Text))
        {
            _host.Navigation.DeliverToConversation(CaptureInputBox.Text.Trim());
        }
        else
        {
            _host.Navigation.OpenDailySection("captures");
        }
    }

    private void OnAskInputKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            SendQuickQuestion();
        }
    }

    private void OnAskSendClicked(object sender, RoutedEventArgs e) => SendQuickQuestion();

    private async void SendQuickQuestion()
    {
        var text = AskInputBox.Text.Trim();
        if (text.Length == 0)
        {
            return;
        }

        AskInputBox.Text = "";
        AskSendButton.IsEnabled = false;
        try
        {
            var convId = EnsureOverlayConversation();
            await _host.Sessions.RunTurnAsync(convId, text);
        }
        catch (Exception ex)
        {
            AskMessagesPanel.Children.Add(new TextBlock
            {
                Text = "发送失败：" + ex.Message,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = _host.Theme.Brush("MochiDangerBrush"),
            });
        }
        finally
        {
            AskSendButton.IsEnabled = true;
            RenderAskMessages();
        }
    }

    private void OnSaveCaptureClicked(object sender, RoutedEventArgs e)
    {
        var text = CaptureInputBox.Text.Trim();
        if (text.Length == 0)
        {
            return;
        }

        _host.Captures.Add(text, CaptureSource.Overlay);
        _host.Events.Publish(new DataChangedEvent("captures"));
        CaptureInputBox.Text = "";
        CaptureHintText.Text = "已保存";
        RefreshRecentCaptures();
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.Text) || e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
        }
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        try
        {
            if (e.DataView.Contains(StandardDataFormats.Text))
            {
                var text = await e.DataView.GetTextAsync();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    _host.Captures.Add(text.Trim(), CaptureSource.Drop);
                    _host.Events.Publish(new DataChangedEvent("captures"));
                    CaptureHintText.Text = "已保存拖入文本";
                    RefreshRecentCaptures();
                }
            }
            else if (e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                var items = await e.DataView.GetStorageItemsAsync();
                foreach (var item in items)
                {
                    _host.Captures.Add($"拖入文件：{item.Name}", CaptureSource.Drop, item.Path);
                }

                _host.Events.Publish(new DataChangedEvent("captures"));
                CaptureHintText.Text = $"已保存 {items.Count} 个文件";
                RefreshRecentCaptures();
            }
        }
        catch (Exception)
        {
        }
    }

    private void OnThemeChanged()
        => DispatcherQueue.TryEnqueue(() =>
        {
            ApplyBadgeAppearance();
            UpdateTabStyles();
            if (_expanded)
            {
                RenderAskMessages();
                RefreshRecentCaptures();
            }
        });

    private void OnAppEvent(AppEvent appEvent)
    {
        if (appEvent is MessageUpsertedEvent msg && msg.Message.ConversationId == _overlayConversationId && _expanded && _askTab)
        {
            DispatcherQueue.TryEnqueue(RenderAskMessages);
        }
        else if (appEvent is DataChangedEvent { Kind: "captures" } && _expanded && !_askTab)
        {
            DispatcherQueue.TryEnqueue(RefreshRecentCaptures);
        }
    }

    private void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (!_forceClose)
        {
            args.Cancel = true;
            HideOverlay();
            _host.Settings.Set(SettingKeys.OverlayVisible, false);
        }
    }

    private RectInt32 GetWorkArea(PointInt32 point)
    {
        try
        {
            var area = DisplayArea.GetFromPoint(point, DisplayAreaFallback.Primary);
            return area.WorkArea;
        }
        catch (Exception)
        {
            return new RectInt32(0, 0, 1920, 1040);
        }
    }

    private RectInt32 GetPrimaryWorkArea()
    {
        try
        {
            return DisplayArea.Primary.WorkArea;
        }
        catch (Exception)
        {
            return new RectInt32(0, 0, 1920, 1040);
        }
    }

    private double GetDpiScale()
    {
        try
        {
            var dpi = GetDpiForWindow(WindowNative.GetWindowHandle(this));
            return dpi > 0 ? dpi / 96.0 : 1.0;
        }
        catch (Exception)
        {
            return 1.0;
        }
    }

    private static int Scale(int dip, double scale) => Math.Max(1, (int)Math.Round(dip * scale));

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRoundRectRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect, int nWidthEllipse, int nHeightEllipse);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateEllipticRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool bRedraw);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    private static IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex)
        => IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, nIndex) : new IntPtr(GetWindowLong32(hWnd, nIndex));

    private static IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong)
        => IntPtr.Size == 8 ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong) : new IntPtr(SetWindowLong32(hWnd, nIndex, dwNewLong.ToInt32()));

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);
}
