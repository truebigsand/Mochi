using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Mochi.Core.Domain;
using Mochi.Core.Storage;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.System;
using Windows.UI.Core;
using WinRT.Interop;
using Mochi.App.Common;

namespace Mochi.App.Features.Overlay;

public sealed partial class OverlayWindow : Window
{
    private const int CollapsedSizeDip = 64;
    private const int ExpandedWidthDip = 328;
    private const int ExpandedHeightDip = 452;
    private const int SnapThresholdDip = 64;

    private readonly AppHost _host;
    private readonly Action _showMain;
    private readonly bool _acrylicSupported;
    private readonly DispatcherTimer _hintTimer;
    private bool _expanded;
    private bool _askTab = true;
    private bool _suppressTabSelection;
    private bool _dragging;
    private bool _movedDuringDrag;
    private POINT _dragStartCursor;
    private PointInt32 _dragStartWindow;
    private bool _forceClose;
    private string? _overlayConversationId;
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
        InitializeComponent();

        _hintTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        _hintTimer.Tick += (_, _) => ResetCaptureHint();

        ConfigureWindow();
        _acrylicSupported = CheckAcrylicSupported();
        RestorePosition();
        ApplyBadgeAppearance();
        UpdateBackdropForState();
        UpdateTabStyles();
        RefreshRecentCaptures();

        RootGrid.Loaded += OnRootGridLoaded;
        AppWindow.Changed += OnAppWindowChanged;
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
        _hintTimer.Stop();
        RootGrid.Loaded -= OnRootGridLoaded;
        if (_trackedXamlRoot is not null)
        {
            _trackedXamlRoot.Changed -= OnXamlRootChanged;
            _trackedXamlRoot = null;
        }

        AppWindow.Changed -= OnAppWindowChanged;
        _host.Theme.ThemeChanged -= OnThemeChanged;
        _host.Events.Published -= OnAppEvent;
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
            // 先记录收起态精确锚点；展开时依据球体所在屏幕半侧决定向左或向右展开。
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
        else
        {
            // 若用户在展开态拖动过顶栏或跨屏改变过 DPI，同步更新收起态锚点并吸附至对应侧边缘。
            var cur = AppWindow.Position;
            if (Math.Abs(scale - _expandedScale) > 0.01)
            {
                var curWork = GetWorkArea(new PointInt32(cur.X + (expW / 2), cur.Y + (expH / 2)));
                var anchoredX = _expandedFromRight ? cur.X + expW - collapsedPx : cur.X;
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
                    var movedWork = GetWorkArea(new PointInt32(cur.X + (expW / 2), cur.Y + (expH / 2)));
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
        AppWindow.Move(new PointInt32(x, y));

        // 移至目标显示器后按该屏 DPI 重算尺寸、夹紧边界与贴边吸附。
        var destScale = GetDpiScale();
        _lastDpiScale = destScale;
        collapsedPx = Scale(CollapsedSizeDip, destScale);
        var targetWork = GetWorkArea(new PointInt32(x + (collapsedPx / 2), y + (collapsedPx / 2)));
        _collapsedX = Math.Clamp(x, targetWork.X, Math.Max(targetWork.X, targetWork.X + targetWork.Width - collapsedPx));
        _collapsedX = SnapXIfClose(_collapsedX, collapsedPx, targetWork);
        _collapsedY = Math.Clamp(y, targetWork.Y, Math.Max(targetWork.Y, targetWork.Y + targetWork.Height - collapsedPx));
        AppWindow.MoveAndResize(new RectInt32(_collapsedX, _collapsedY, collapsedPx, collapsedPx));
    }

    private void ApplyBadgeAppearance()
    {
        // 与桌面图标及主窗口顶栏徽标统一为 28% 圆角 Squircle 与「麻」字标。
        CollapsedBadge.CornerRadius = new CornerRadius(18);
        BadgeText.Text = "麻";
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

    private void UpdateWindowRegion(double? scaleOverride = null)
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
                var ellipse = Scale(36, dpiScale); // 18px 圆角 × 2，与 28% Squircle 对齐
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
        catch (Exception)
        {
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
                if (_dragging)
                {
                    // 拖动跨屏引发 DPI 变更时按指针在窗口内的相对比例锚定新尺寸，避免悬浮球跳离鼠标。
                    GetCursorPos(out var cursor);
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
                Text = "输入一句话即可快速提问；点击右上角可打开主窗口。",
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
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 7, 10, 7),
                HorizontalAlignment = isUser ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                MaxWidth = 260,
                Child = new TextBlock
                {
                    Text = text.Trim(),
                    FontSize = 13,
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
        var total = _host.Captures.Count();
        CaptureCountText.Text = total > 0 ? $"· {total} 条" : "";

        var items = _host.Captures.List(limit: 8);
        if (items.Count == 0)
        {
            RecentCapturesPanel.Children.Add(new StackPanel
            {
                Spacing = 6,
                Margin = new Thickness(8, 28, 8, 12),
                HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    new FontIcon
                    {
                        Glyph = "\uE8A5",
                        FontSize = 20,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Foreground = _host.Theme.Brush("MochiTextMutedBrush"),
                    },
                    new TextBlock
                    {
                        Text = "暂无速记",
                        FontSize = 13,
                        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Foreground = _host.Theme.Brush("MochiTextSecondaryBrush"),
                    },
                    new TextBlock
                    {
                        Text = "输入内容，或拖入文本、文件快速保存",
                        FontSize = 11.5,
                        TextWrapping = TextWrapping.Wrap,
                        TextAlignment = TextAlignment.Center,
                        Foreground = _host.Theme.Brush("MochiTextMutedBrush"),
                    },
                },
            });
            return;
        }

        var iconButtonStyle = Application.Current.Resources.TryGetValue("IconButtonStyle", out var styleObj)
            ? styleObj as Style
            : null;

        foreach (var item in items)
        {
            var captured = item;
            var metaRow = new Grid { Margin = new Thickness(0, 4, 0, 0) };
            metaRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            metaRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var metaText = new TextBlock
            {
                Text = $"{AppUtilities.CaptureSourceLabel(captured.Source)} · {AppUtilities.FormatRelativeTime(captured.CreatedAt)}",
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = _host.Theme.Brush("MochiTextMutedBrush"),
            };
            metaRow.Children.Add(metaText);

            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 2,
                VerticalAlignment = VerticalAlignment.Center,
            };

            var copyBtn = new Button
            {
                Style = iconButtonStyle,
                Width = 24,
                Height = 24,
                Content = new FontIcon { Glyph = "\uE8C8", FontSize = 11 },
            };
            ToolTipService.SetToolTip(copyBtn, "复制内容");
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(copyBtn, "复制速记");
            copyBtn.Click += (_, _) =>
            {
                var data = new DataPackage();
                data.SetText(captured.Text);
                Clipboard.SetContent(data);
                ShowCaptureHint("已复制");
            };

            var deleteBtn = new Button
            {
                Style = iconButtonStyle,
                Width = 24,
                Height = 24,
                Content = new FontIcon { Glyph = "\uE74D", FontSize = 11 },
            };
            ToolTipService.SetToolTip(deleteBtn, "删除");
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(deleteBtn, "删除速记");
            deleteBtn.Click += (_, _) =>
            {
                _host.Captures.Delete(captured.Id);
                _host.Events.Publish(new DataChangedEvent("captures"));
                ShowCaptureHint("已删除");
                RefreshRecentCaptures();
            };

            actions.Children.Add(copyBtn);
            actions.Children.Add(deleteBtn);
            Grid.SetColumn(actions, 1);
            metaRow.Children.Add(actions);

            RecentCapturesPanel.Children.Add(new Border
            {
                Background = _host.Theme.Brush("MochiSurfaceAltBrush"),
                BorderBrush = _host.Theme.Brush("MochiBorderBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 8, 10, 6),
                Child = new StackPanel
                {
                    Spacing = 2,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = captured.Text,
                            FontSize = 12.5,
                            MaxLines = 3,
                            TextWrapping = TextWrapping.Wrap,
                            TextTrimming = TextTrimming.CharacterEllipsis,
                            IsTextSelectionEnabled = true,
                            Foreground = _host.Theme.Brush("MochiTextBrush"),
                        },
                        metaRow,
                    },
                },
            });
        }
    }

    private void ShowCaptureHint(string text, string brushKey = "MochiSuccessBrush")
    {
        CaptureHintText.Text = text;
        CaptureHintText.Foreground = _host.Theme.Brush(brushKey);
        _hintTimer.Stop();
        _hintTimer.Start();
    }

    private void ResetCaptureHint()
    {
        _hintTimer.Stop();
        CaptureHintText.Text = "支持拖入文本或文件";
        CaptureHintText.Foreground = _host.Theme.Brush("MochiTextMutedBrush");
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

        // 不捕获 SelectorBar / 按钮内部的指针事件，确保「快问 / 速记」切换和顶栏按钮可正常点击。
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

        var snapThreshold = Scale(SnapThresholdDip, GetDpiScale());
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

        var nextPalette = Mochi.App.Theme.ThemeService.NextPalette(_host.Theme.Palette);
        var themeItem = new MenuFlyoutItem { Text = $"切到{Mochi.App.Theme.ThemeService.PaletteLabel(nextPalette)}主题" };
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
            RenderAskMessages();
            DispatcherQueue.TryEnqueue(() => AskInputBox.Focus(FocusState.Programmatic));
        }
        else
        {
            RefreshRecentCaptures();
            DispatcherQueue.TryEnqueue(() => CaptureInputBox.Focus(FocusState.Programmatic));
        }
    }

    private void OnCollapseClicked(object sender, RoutedEventArgs e) => SetExpanded(false);

    private void OnOpenMainClicked(object sender, RoutedEventArgs e) => _showMain();

    private void OnExpandedKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            SetExpanded(false);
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

    private void OnCaptureInputTextChanged(object sender, TextChangedEventArgs e)
        => SaveCaptureButton.IsEnabled = !string.IsNullOrWhiteSpace(CaptureInputBox.Text);

    private void OnCaptureInputKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
        {
            return;
        }

        var ctrl = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control);
        if ((ctrl & CoreVirtualKeyStates.Down) == CoreVirtualKeyStates.Down)
        {
            e.Handled = true;
            SaveCapture();
        }
    }

    private void OnSaveCaptureClicked(object sender, RoutedEventArgs e) => SaveCapture();

    private void SaveCapture()
    {
        var text = CaptureInputBox.Text.Trim();
        if (text.Length == 0)
        {
            return;
        }

        _host.Captures.Add(text, CaptureSource.Overlay);
        _host.Events.Publish(new DataChangedEvent("captures"));
        CaptureInputBox.Text = "";
        ShowCaptureHint("已保存");
        RefreshRecentCaptures();
    }

    private void OnOpenCapturesClicked(object sender, RoutedEventArgs e)
    {
        _showMain();
        _host.Navigation.OpenDailySection("captures");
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
                    ShowCaptureHint("已保存拖入文本");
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
                ShowCaptureHint($"已保存 {items.Count} 个文件");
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
            if (!_hintTimer.IsEnabled)
            {
                ResetCaptureHint();
            }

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
