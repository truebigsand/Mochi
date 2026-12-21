using System.Runtime.InteropServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Mochi.App.Platform;
using Mochi.App.Theme;
using Mochi.Core.Domain;
using Mochi.Core.Storage;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.System;
using WinRT.Interop;

namespace Mochi.App.Features.Overlay;

public sealed partial class OverlayWindow : Window
{
    private const int CollapsedSizeDip = 64;
    private const int ExpandedWidthDip = 328;
    private const int ExpandedHeightDip = 452;
    private const int SnapThresholdDip = 64;
    private const int GwlStyle = -16;
    private const long WsCaption = 0x00C00000L;
    private const long WsThickFrame = 0x00040000L;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaBorderColor = 34;
    private const int DwmwcpDoNotRound = 1;
    private const int DwmwcpRound = 2;
    private const int DwmwaColorNone = unchecked((int)0xFFFFFFFE);

    private readonly AppHost _host;
    private readonly Action _showMain;
    private readonly ILogger<OverlayWindow>? _logger;
    private readonly OverlayAskPane _askPane;
    private readonly OverlayCapturePane _capturePane;
    private readonly bool _acrylicSupported;
    private bool _expanded;
    private bool _askTab = true;
    private bool _suppressTabSelection;
    private bool _dragging;
    private bool _movedDuringDrag;
    private NativeMethods.Point _dragStartCursor;
    private PointInt32 _dragStartWindow;
    private bool _forceClose;
    private int _collapsedX;
    private int _collapsedY;
    private bool _expandedFromRight;
    private PointInt32 _expandedOrigin;
    private double _lastDpiScale = 1.0;
    private double _expandedScale = 1.0;
    private bool _syncingDpi;
    private XamlRoot? _trackedXamlRoot;

    public OverlayWindow(AppHost host, Action showMain)
    {
        _host = host;
        _showMain = showMain;
        _logger = host.Services.GetService<ILogger<OverlayWindow>>();
        _askPane = new OverlayAskPane(host);
        _capturePane = new OverlayCapturePane(host);
        _capturePane.OpenAllCapturesRequested += OnOpenAllCapturesRequested;

        InitializeComponent();

        AskPaneHost.Content = _askPane;
        CapturePaneHost.Content = _capturePane;

        ConfigureWindow();
        _acrylicSupported = CheckAcrylicSupported();
        RestorePosition();
        ApplyBadgeAppearance();
        UpdateBackdropForState();
        UpdateTabStyles();
        _capturePane.Refresh();

        RootGrid.Loaded += OnRootGridLoaded;
        AppWindow.Changed += OnAppWindowChanged;
        _host.Theme.ThemeChanged += OnThemeChanged;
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
        RootGrid.Loaded -= OnRootGridLoaded;
        if (_trackedXamlRoot is not null)
        {
            _trackedXamlRoot.Changed -= OnXamlRootChanged;
            _trackedXamlRoot = null;
        }

        AppWindow.Changed -= OnAppWindowChanged;
        AppWindow.Closing -= OnAppWindowClosing;
        _host.Theme.ThemeChanged -= OnThemeChanged;
        _capturePane.OpenAllCapturesRequested -= OnOpenAllCapturesRequested;
        _askPane.DisposeSubscriptions();
        _capturePane.DisposeSubscriptions();
        Close();
    }

    public void SetExpanded(bool expanded)
    {
        if (expanded == _expanded)
        {
            return;
        }

        var scale = GetDpiScale();
        var collapsedPx = Scale(CollapsedSizeDip, scale);
        var expW = Scale(ExpandedWidthDip, scale);
        var expH = Scale(ExpandedHeightDip, scale);

        if (expanded)
        {
            _collapsedX = AppWindow.Position.X;
            _collapsedY = AppWindow.Position.Y;
            var work = GetWorkArea(new PointInt32(_collapsedX + (collapsedPx / 2), _collapsedY + (collapsedPx / 2)));
            _expandedFromRight = (_collapsedX + (collapsedPx / 2)) > (work.X + (work.Width / 2));

            var targetX = _expandedFromRight
                ? _collapsedX + collapsedPx - expW
                : _collapsedX;
            var newX = Math.Clamp(targetX, work.X, Math.Max(work.X, work.X + work.Width - expW));
            var newY = Math.Clamp(_collapsedY, work.Y, Math.Max(work.Y, work.Y + work.Height - expH));
            _expandedOrigin = new PointInt32(newX, newY);
            _expandedScale = scale;

            _expanded = true;
            CollapsedBadge.Visibility = Visibility.Collapsed;
            ExpandedPanel.Visibility = Visibility.Visible;
            AppWindow.MoveAndResize(new RectInt32(newX, newY, expW, expH));
            SyncWindowForDpi(forceRegion: true);

            _capturePane.Refresh();
            if (_askTab)
            {
                _askPane.Refresh();
                _askPane.FocusInput();
            }
            else
            {
                _capturePane.FocusInput();
            }
        }
        else
        {
            var cur = AppWindow.Position;
            var actualExpW = AppWindow.Size.Width > 0 ? AppWindow.Size.Width : expW;
            var actualExpH = AppWindow.Size.Height > 0 ? AppWindow.Size.Height : expH;
            if (Math.Abs(scale - _expandedScale) > 0.01)
            {
                var curWork = GetWorkArea(new PointInt32(cur.X + (actualExpW / 2), cur.Y + (actualExpH / 2)));
                var anchoredX = _expandedFromRight ? cur.X + actualExpW - collapsedPx : cur.X;
                _collapsedX = Math.Clamp(anchoredX, curWork.X, Math.Max(curWork.X, curWork.X + curWork.Width - collapsedPx));
                _collapsedY = Math.Clamp(cur.Y, curWork.Y, Math.Max(curWork.Y, curWork.Y + curWork.Height - collapsedPx));
                _collapsedX = SnapXIfClose(_collapsedX, collapsedPx, curWork);
            }
            else
            {
                var dx = cur.X - _expandedOrigin.X;
                var dy = cur.Y - _expandedOrigin.Y;
                if (Math.Abs(dx) > 1 || Math.Abs(dy) > 1)
                {
                    var movedWork = GetWorkArea(new PointInt32(cur.X + (actualExpW / 2), cur.Y + (actualExpH / 2)));
                    _collapsedX = Math.Clamp(_collapsedX + dx, movedWork.X, Math.Max(movedWork.X, movedWork.X + movedWork.Width - collapsedPx));
                    _collapsedY = Math.Clamp(_collapsedY + dy, movedWork.Y, Math.Max(movedWork.Y, movedWork.Y + movedWork.Height - collapsedPx));
                    _collapsedX = SnapXIfClose(_collapsedX, collapsedPx, movedWork);
                }
            }

            var work = GetWorkArea(new PointInt32(_collapsedX + (collapsedPx / 2), _collapsedY + (collapsedPx / 2)));
            _collapsedX = Math.Clamp(_collapsedX, work.X, Math.Max(work.X, work.X + work.Width - collapsedPx));
            _collapsedY = Math.Clamp(_collapsedY, work.Y, Math.Max(work.Y, work.Y + work.Height - collapsedPx));

            _expanded = false;
            CollapsedBadge.Visibility = Visibility.Visible;
            ExpandedPanel.Visibility = Visibility.Collapsed;
            AppWindow.MoveAndResize(new RectInt32(_collapsedX, _collapsedY, collapsedPx, collapsedPx));
            SyncWindowForDpi(forceRegion: true);
            SaveCollapsedPosition();
        }

        UpdateBackdropForState();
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
        catch (Exception ex)
        {
            _logger?.LogDebug(ex, "隐藏悬浮窗任务栏图标失败。");
        }

        try
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            var exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GwlExStyle).ToInt64();
            exStyle = (exStyle & ~WsThickFrame) | NativeMethods.WsExToolWindow;
            NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GwlExStyle, new IntPtr(exStyle));
            var style = NativeMethods.GetWindowLongPtr(hwnd, GwlStyle).ToInt64();
            style &= ~(WsCaption | WsThickFrame);
            NativeMethods.SetWindowLongPtr(hwnd, GwlStyle, new IntPtr(style));
            NativeMethods.SetWindowPos(
                hwnd,
                IntPtr.Zero,
                0,
                0,
                0,
                0,
                NativeMethods.SwpNoSize | NativeMethods.SwpNoMove | NativeMethods.SwpNoZOrder | NativeMethods.SwpFrameChanged);
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(ex, "配置悬浮窗原生样式失败。");
        }

        RemoveDwmBorder(roundCorners: false);
        _lastDpiScale = GetDpiScale();
        AppWindow.Resize(new SizeInt32(Scale(CollapsedSizeDip, _lastDpiScale), Scale(CollapsedSizeDip, _lastDpiScale)));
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

        var targetPoint = new PointInt32(x + (collapsedPx / 2), y + (collapsedPx / 2));
        var targetWork = GetWorkArea(targetPoint);
        var destScale = GetDpiScaleForPoint(new PointInt32(targetWork.X + (targetWork.Width / 2), targetWork.Y + (targetWork.Height / 2)));
        _lastDpiScale = destScale;
        collapsedPx = Scale(CollapsedSizeDip, destScale);
        _collapsedX = Math.Clamp(x, targetWork.X, Math.Max(targetWork.X, targetWork.X + targetWork.Width - collapsedPx));
        _collapsedX = SnapXIfClose(_collapsedX, collapsedPx, targetWork);
        _collapsedY = Math.Clamp(y, targetWork.Y, Math.Max(targetWork.Y, targetWork.Y + targetWork.Height - collapsedPx));
        AppWindow.MoveAndResize(new RectInt32(_collapsedX, _collapsedY, collapsedPx, collapsedPx));
    }

    private void ApplyBadgeAppearance() => UpdateWindowRegion();

    private bool CheckAcrylicSupported()
    {
        try
        {
            return Microsoft.UI.Composition.SystemBackdrops.DesktopAcrylicController.IsSupported();
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(ex, "检测 DesktopAcrylic 支持状态失败。");
            return false;
        }
    }

    private void UpdateBackdropForState()
    {
        if (_expanded && _acrylicSupported)
        {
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
            var borderNone = DwmwaColorNone;
            DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref borderNone, sizeof(int));
            var cornerPref = roundCorners ? DwmwcpRound : DwmwcpDoNotRound;
            DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref cornerPref, sizeof(int));
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(ex, "更新悬浮窗 DWM 边框属性失败。");
        }
    }

    private void UpdateWindowRegion(double? scaleOverride = null)
    {
        try
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            if (_expanded)
            {
                var cornerPref = DwmwcpRound;
                var hr = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref cornerPref, sizeof(int));
                var borderNone = DwmwaColorNone;
                DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref borderNone, sizeof(int));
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

            var dpiScale = scaleOverride ?? GetRenderDpiScale();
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
                var badgePx = Scale(CollapsedSizeDip, dpiScale);
                var left = Math.Max(0, (winW - badgePx) / 2);
                var top = Math.Max(0, (winH - badgePx) / 2);
                var ellipse = Scale(29, dpiScale);
                rgn = CreateRoundRectRgn(left, top, left + badgePx + 1, top + badgePx + 1, ellipse, ellipse);
            }

            if (rgn != IntPtr.Zero)
            {
                if (SetWindowRgn(hwnd, rgn, bRedraw: true) == 0)
                {
                    DeleteObject(rgn);
                }
            }
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(ex, "更新悬浮窗裁剪区域失败。");
        }
    }

    private void OnRootGridLoaded(object sender, RoutedEventArgs e)
    {
        if (RootGrid.XamlRoot is not null && !ReferenceEquals(_trackedXamlRoot, RootGrid.XamlRoot))
        {
            if (_trackedXamlRoot is not null)
            {
                _trackedXamlRoot.Changed -= OnXamlRootChanged;
            }

            _trackedXamlRoot = RootGrid.XamlRoot;
            _trackedXamlRoot.Changed += OnXamlRootChanged;
        }

        SyncWindowForDpi(forceRegion: true);
    }

    private void OnXamlRootChanged(XamlRoot sender, XamlRootChangedEventArgs args)
        => SyncWindowForDpi(forceRegion: true);

    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (_syncingDpi || (!args.DidPositionChange && !args.DidSizeChange))
        {
            return;
        }

        SyncWindowForDpi(forceRegion: false);
    }

    private void SyncWindowForDpi(bool forceRegion)
    {
        if (_syncingDpi || _forceClose)
        {
            return;
        }

        _syncingDpi = true;
        try
        {
            var winScale = GetDpiScale();
            var dpiChanged = Math.Abs(winScale - _lastDpiScale) > 0.01;
            var expectedW = Scale(_expanded ? ExpandedWidthDip : CollapsedSizeDip, winScale);
            var expectedH = Scale(_expanded ? ExpandedHeightDip : CollapsedSizeDip, winScale);
            var curPos = AppWindow.Position;
            var curSize = AppWindow.Size;
            var sizeMismatch = curSize.Width != expectedW || curSize.Height != expectedH;

            if (sizeMismatch)
            {
                if (_dragging && NativeMethods.GetCursorPos(out var cursor))
                {
                    var ratioX = curSize.Width > 0 ? Math.Clamp((cursor.X - curPos.X) / (double)curSize.Width, 0, 1) : 0.5;
                    var ratioY = curSize.Height > 0 ? Math.Clamp((cursor.Y - curPos.Y) / (double)curSize.Height, 0, 1) : 0.5;
                    var newX = cursor.X - (int)Math.Round(ratioX * expectedW);
                    var newY = cursor.Y - (int)Math.Round(ratioY * expectedH);
                    AppWindow.MoveAndResize(new RectInt32(newX, newY, expectedW, expectedH));
                    _dragStartCursor = cursor;
                    _dragStartWindow = new PointInt32(newX, newY);
                }
                else
                {
                    var work = GetWorkArea(new PointInt32(curPos.X + (expectedW / 2), curPos.Y + (expectedH / 2)));
                    var clampedX = Math.Clamp(curPos.X, work.X, Math.Max(work.X, work.X + work.Width - expectedW));
                    var clampedY = Math.Clamp(curPos.Y, work.Y, Math.Max(work.Y, work.Y + work.Height - expectedH));
                    AppWindow.MoveAndResize(new RectInt32(clampedX, clampedY, expectedW, expectedH));
                    if (_expanded)
                    {
                        _expandedOrigin = new PointInt32(clampedX, clampedY);
                        _expandedScale = winScale;
                    }
                    else
                    {
                        _collapsedX = clampedX;
                        _collapsedY = clampedY;
                    }
                }
            }

            if (forceRegion || dpiChanged || sizeMismatch)
            {
                _lastDpiScale = winScale;
                UpdateWindowRegion(winScale);
            }
        }
        finally
        {
            _syncingDpi = false;
        }
    }

    private void UpdateTabStyles()
    {
        var target = _askTab ? AskSelectorItem : CaptureSelectorItem;
        if (!ReferenceEquals(OverlayTabBar.SelectedItem, target))
        {
            _suppressTabSelection = true;
            try
            {
                OverlayTabBar.SelectedItem = target;
            }
            finally
            {
                _suppressTabSelection = false;
            }
        }

        AskPaneHost.Visibility = _askTab ? Visibility.Visible : Visibility.Collapsed;
        CapturePaneHost.Visibility = !_askTab ? Visibility.Visible : Visibility.Collapsed;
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

        if (IsInteractiveHeaderSource(e.OriginalSource as DependencyObject))
        {
            return;
        }

        BeginDrag(sender as UIElement, e);
    }

    private bool IsInteractiveHeaderSource(DependencyObject? source)
    {
        var current = source;
        while (current is not null && !ReferenceEquals(current, PanelHeader))
        {
            if (current is SelectorBar or SelectorBarItem or ButtonBase)
            {
                return true;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return false;
    }

    private void BeginDrag(UIElement? element, PointerRoutedEventArgs e)
    {
        if (!NativeMethods.GetCursorPos(out _dragStartCursor))
        {
            return;
        }

        _dragging = true;
        _movedDuringDrag = false;
        _dragStartWindow = AppWindow.Position;
        element?.CapturePointer(e.Pointer);
    }

    private void OnBadgePointerMoved(object sender, PointerRoutedEventArgs e) => ContinueDrag();
    private void OnHeaderPointerMoved(object sender, PointerRoutedEventArgs e) => ContinueDrag();

    private void ContinueDrag()
    {
        if (!_dragging || !NativeMethods.GetCursorPos(out var current))
        {
            return;
        }
        var dx = current.X - _dragStartCursor.X;
        var dy = current.Y - _dragStartCursor.Y;
        if (Math.Abs(dx) > 4 || Math.Abs(dy) > 4)
        {
            _movedDuringDrag = true;
        }

        if (!_movedDuringDrag)
        {
            return;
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
        _dragging = false;
        (sender as UIElement)?.ReleasePointerCapture(e.Pointer);
        if (wasClick)
        {
            SetExpanded(true);
            return;
        }

        ApplyEdgeSnapAndSave();
    }

    private void OnHeaderPointerReleased(object sender, PointerRoutedEventArgs e) => EndDrag(sender as UIElement, e);
    private void OnBadgePointerCanceled(object sender, PointerRoutedEventArgs e) => CancelDrag();
    private void OnHeaderPointerCanceled(object sender, PointerRoutedEventArgs e) => CancelDrag();

    private void CancelDrag()
    {
        if (!_dragging)
        {
            return;
        }

        var moved = _movedDuringDrag;
        _dragging = false;
        if (moved)
        {
            ApplyEdgeSnapAndSave();
        }
    }

    private void EndDrag(UIElement? element, PointerRoutedEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        var moved = _movedDuringDrag;
        _dragging = false;
        element?.ReleasePointerCapture(e.Pointer);
        if (moved)
        {
            ApplyEdgeSnapAndSave();
        }
    }

    private void ApplyEdgeSnapAndSave()
    {
        SyncWindowForDpi(forceRegion: true);
        var pos = AppWindow.Position;
        var size = AppWindow.Size;
        var work = GetWorkArea(new PointInt32(pos.X + (size.Width / 2), pos.Y + (size.Height / 2)));
        var clampedX = Math.Clamp(pos.X, work.X, Math.Max(work.X, work.X + work.Width - size.Width));
        var targetX = SnapXIfClose(clampedX, size.Width, work);
        var targetY = Math.Clamp(pos.Y, work.Y, Math.Max(work.Y, work.Y + work.Height - size.Height));

        AppWindow.Move(new PointInt32(targetX, targetY));
        SyncWindowForDpi(forceRegion: true);
        size = AppWindow.Size;
        if (_expanded)
        {
            var curScale = GetDpiScale();
            var collapsedPx = Scale(CollapsedSizeDip, curScale);
            if (Math.Abs(curScale - _expandedScale) > 0.01)
            {
                var anchoredX = _expandedFromRight ? targetX + size.Width - collapsedPx : targetX;
                _collapsedX = SnapXIfClose(
                    Math.Clamp(anchoredX, work.X, Math.Max(work.X, work.X + work.Width - collapsedPx)),
                    collapsedPx,
                    work);
                _collapsedY = Math.Clamp(targetY, work.Y, Math.Max(work.Y, work.Y + work.Height - collapsedPx));
            }
            else
            {
                var dx = targetX - _expandedOrigin.X;
                var dy = targetY - _expandedOrigin.Y;
                _collapsedX = SnapXIfClose(
                    Math.Clamp(_collapsedX + dx, work.X, Math.Max(work.X, work.X + work.Width - collapsedPx)),
                    collapsedPx,
                    work);
                _collapsedY = Math.Clamp(_collapsedY + dy, work.Y, Math.Max(work.Y, work.Y + work.Height - collapsedPx));
            }

            _expandedOrigin = new PointInt32(targetX, targetY);
            _expandedScale = curScale;
        }
        else
        {
            _collapsedX = targetX;
            _collapsedY = targetY;
        }

        SaveCollapsedPosition();
    }

    private int SnapXIfClose(int x, int width, RectInt32 work)
    {
        if (!_host.Settings.Get(SettingKeys.OverlaySnapEdge, true))
        {
            return x;
        }

        var targetScale = GetDpiScaleForPoint(new PointInt32(work.X + (work.Width / 2), work.Y + (work.Height / 2)));
        var snapThreshold = Scale(SnapThresholdDip, targetScale);
        if (Math.Abs(x - work.X) <= snapThreshold)
        {
            return work.X;
        }

        if (Math.Abs((x + width) - (work.X + work.Width)) <= snapThreshold)
        {
            return work.X + work.Width - width;
        }

        return x;
    }

    private void SaveCollapsedPosition()
    {
        _host.Settings.Set(SettingKeys.OverlayX, _collapsedX);
        _host.Settings.Set(SettingKeys.OverlayY, _collapsedY);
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

        var nextPalette = ThemeService.NextPalette(_host.Theme.Palette);
        var themeItem = new MenuFlyoutItem { Text = $"切到{ThemeService.PaletteLabel(nextPalette)}主题" };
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

        foreach (var item in menu.Items)
        {
            item.RequestedTheme = _host.Theme.CurrentElementTheme;
        }

        // 考虑副屏 work.Y 可能不为 0，使用窗口中心点和 work.Y + work.Height / 2 判定上下半屏。
        var center = new PointInt32(AppWindow.Position.X + (AppWindow.Size.Width / 2), AppWindow.Position.Y + (AppWindow.Size.Height / 2));
        var work = GetWorkArea(center);
        var placement = center.Y < work.Y + (work.Height / 2)
            ? FlyoutPlacementMode.Bottom
            : FlyoutPlacementMode.Top;
        menu.ShowAt(sender as FrameworkElement ?? RootGrid, new FlyoutShowOptions { Placement = placement });
    }

    private void OnOverlayTabSelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (_suppressTabSelection || sender.SelectedItem is null)
        {
            return;
        }

        _askTab = ReferenceEquals(sender.SelectedItem, AskSelectorItem);
        UpdateTabStyles();
        if (_askTab)
        {
            _askPane.Refresh();
            _askPane.FocusInput();
        }
        else
        {
            _capturePane.Refresh();
            _capturePane.FocusInput();
        }
    }

    private void OnCollapseClicked(object sender, RoutedEventArgs e) => SetExpanded(false);
    private void OnOpenMainClicked(object sender, RoutedEventArgs e) => _showMain();

    private void OnOpenAllCapturesRequested()
    {
        _showMain();
        _host.Navigation.OpenDailySection("captures");
    }

    private void OnExpandedKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            SetExpanded(false);
        }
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
            if (e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                var items = await e.DataView.GetStorageItemsAsync();
                var list = items.Select(i => (i.Name, i.Path)).ToList();
                await _capturePane.ViewModel.SaveDroppedFilesAsync(list);
                return;
            }

            if (e.DataView.Contains(StandardDataFormats.Text))
            {
                var text = await e.DataView.GetTextAsync();
                if (!string.IsNullOrWhiteSpace(text))
                {
                    _capturePane.ViewModel.SaveCapture(text, CaptureSource.Drop);
                    _capturePane.ShowHint("已保存拖入文本");
                }
            }
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "悬浮窗拖入保存失败。");
            _capturePane.ShowHint("拖入保存失败", isError: true);
        }
    }

    private void OnThemeChanged()
        => DispatcherQueue.TryEnqueue(() =>
        {
            ApplyBadgeAppearance();
            UpdateTabStyles();
            _capturePane.ResetHintIfIdle();
        });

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
            return DisplayArea.GetFromPoint(point, DisplayAreaFallback.Primary).WorkArea;
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(ex, "获取显示器工作区失败，回退默认值。");
            return new RectInt32(0, 0, 1920, 1040);
        }
    }

    private RectInt32 GetPrimaryWorkArea()
    {
        try
        {
            return DisplayArea.Primary.WorkArea;
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(ex, "获取主屏工作区失败，回退默认值。");
            return new RectInt32(0, 0, 1920, 1040);
        }
    }

    private double GetRenderDpiScale()
    {
        if (RootGrid.XamlRoot is { RasterizationScale: > 0 } root)
        {
            return root.RasterizationScale;
        }

        return GetDpiScale();
    }

    private double GetDpiScale()
    {
        try
        {
            var dpi = NativeMethods.GetDpiForWindow(WindowNative.GetWindowHandle(this));
            return dpi > 0 ? dpi / 96.0 : 1.0;
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(ex, "读取悬浮窗 DPI 失败，回退 1.0。");
            return 1.0;
        }
    }

    private static int Scale(int dip, double scale) => Math.Max(1, (int)Math.Round(dip * scale));

    private double GetDpiScaleForPoint(PointInt32 point)
    {
        try
        {
            var hmon = MonitorFromPoint(new NativeMethods.Point { X = point.X, Y = point.Y }, MonitorDefaultToNearest);
            if (hmon != IntPtr.Zero && GetDpiForMonitor(hmon, MdtEffectiveDpi, out var dpiX, out _) == 0 && dpiX > 0)
            {
                return dpiX / 96.0;
            }
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(ex, "读取目标显示器 DPI 失败，回退窗口 DPI。");
        }

        return GetDpiScale();
    }

    private const uint MonitorDefaultToNearest = 2;
    private const int MdtEffectiveDpi = 0;

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(NativeMethods.Point pt, uint dwFlags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRoundRectRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect, int nWidthEllipse, int nHeightEllipse);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool bRedraw);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);
}
