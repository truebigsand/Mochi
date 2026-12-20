using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Mochi.App.Features.Daily;
using Mochi.App.Features.Home;
using Mochi.App.Features.Settings;
using Mochi.App.Features.Work;
using Mochi.App.Services;
using Mochi.Core;
using Mochi.Core.Data;
using Windows.Graphics;
using WinRT.Interop;

namespace Mochi.App.Shell;

public sealed partial class MainWindow : Window
{
    private const int MinWindowWidthLogical = 1220;
    private const int MinWindowHeightLogical = 680;
    private const int DefaultWindowWidthLogical = 1240;
    private const int DefaultWindowHeightLogical = 800;
    private const double DefaultRightInsetLogical = 146;

    private readonly AppServices _services;
    private Action? _returnAction;
    private string _activePage = "home";
    private string _mode = "daily";
    private HomeView? _homeView;
    private DailyView? _dailyView;
    private WorkView? _workView;
    private SettingsView? _settingsView;

    private bool _appBarDragArmed;
    private bool _appBarDragging;
    private uint _appBarDragPointerId;
    private double _appBarDragStartX;
    private double _appBarDragStartY;
    private int _appBarDragCursorX;
    private int _appBarDragCursorY;
    private int _appBarDragWindowX;
    private int _appBarDragWindowY;
    private int _normalX;
    private int _normalY;
    private int _normalWidth;
    private int _normalHeight;
    private bool _hasNormalBounds;
    private bool _maximized;

    public MainWindow(AppServices services)
    {
        _services = services;
        InitializeComponent();
        AppWindow.Title = "Mochi";
        try
        {
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Mochi.ico");
            if (File.Exists(iconPath))
            {
                AppWindow.SetIcon(iconPath);
            }
        }
        catch (Exception)
        {
        }

        ExtendsContentIntoTitleBar = true;
        Shell.Loaded += OnShellLoaded;
        Shell.ActualThemeChanged += OnShellThemeChanged;
        AppWindow.Changed += OnAppWindowChanged;
        Closed += OnWindowClosed;

        ConfigureCaptionButtons();
        ConfigureMinimumSize();
        RestorePlacement();
        RememberNormalBounds();
        if (_services.Settings.Get(SettingKeys.MainMaximized, false) && AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.Maximize();
            _maximized = true;
        }
    }

    private void OnShellLoaded(object sender, RoutedEventArgs e)
    {
        SetTitleBar(TitleBarBrand);
        InitialFocusSink.Focus(FocusState.Programmatic);
        ConfigureCaptionButtons();
        UpdateRightInset();
    }

    private void OnShellThemeChanged(FrameworkElement sender, object args) => ConfigureCaptionButtons();

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        Shell.Loaded -= OnShellLoaded;
        Shell.ActualThemeChanged -= OnShellThemeChanged;
        AppWindow.Changed -= OnAppWindowChanged;
        Closed -= OnWindowClosed;
    }

    public void DisposeCachedViews()
    {
        _workView?.DisposeBrowser();
    }

    private double GetScale()
    {
        try
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            var dpi = GetDpiForWindow(hwnd);
            return dpi > 0 ? dpi / 96.0 : 1.0;
        }
        catch (Exception)
        {
            return 1.0;
        }
    }

    private double GetRightInsetLogical()
    {
        try
        {
            var scale = Shell.XamlRoot?.RasterizationScale ?? GetScale();
            if (AppWindow.TitleBar.RightInset > 0 && scale > 0)
            {
                return Math.Max(96, AppWindow.TitleBar.RightInset / scale);
            }
        }
        catch (Exception)
        {
        }

        return DefaultRightInsetLogical;
    }

    private void UpdateRightInset()
    {
        SettingsNav.Margin = new Thickness(0, 0, GetRightInsetLogical(), 0);
    }

    private void ConfigureCaptionButtons()
    {
        try
        {
            var bar = AppWindow.TitleBar;
            bar.PreferredHeightOption = TitleBarHeightOption.Tall;
            var dark = Shell.ActualTheme == ElementTheme.Dark;
            var foreground = dark ? Windows.UI.Color.FromArgb(255, 255, 255, 255) : Windows.UI.Color.FromArgb(255, 27, 30, 38);
            var inactive = dark ? Windows.UI.Color.FromArgb(153, 255, 255, 255) : Windows.UI.Color.FromArgb(153, 27, 30, 38);
            bar.ButtonForegroundColor = foreground;
            bar.ButtonInactiveForegroundColor = inactive;
            bar.ButtonHoverForegroundColor = foreground;
            bar.ButtonPressedForegroundColor = foreground;
            bar.ButtonBackgroundColor = Windows.UI.Color.FromArgb(0, 0, 0, 0);
            bar.ButtonInactiveBackgroundColor = Windows.UI.Color.FromArgb(0, 0, 0, 0);
            bar.ButtonHoverBackgroundColor = Windows.UI.Color.FromArgb(30, 128, 128, 128);
            bar.ButtonPressedBackgroundColor = Windows.UI.Color.FromArgb(46, 128, 128, 128);
        }
        catch (Exception)
        {
        }
    }

    private void AppBar_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(AppBar);
        if (!point.Properties.IsLeftButtonPressed || IsInteractiveSource(e.OriginalSource))
        {
            return;
        }

        var position = point.Position;
        if (position.X >= AppBar.ActualWidth - GetRightInsetLogical())
        {
            return;
        }

        if (!GetCursorPos(out var cursor))
        {
            return;
        }

        var windowPosition = AppWindow.Position;
        _appBarDragArmed = true;
        _appBarDragging = false;
        _appBarDragPointerId = e.Pointer.PointerId;
        _appBarDragStartX = position.X;
        _appBarDragStartY = position.Y;
        _appBarDragCursorX = cursor.X;
        _appBarDragCursorY = cursor.Y;
        _appBarDragWindowX = windowPosition.X;
        _appBarDragWindowY = windowPosition.Y;
        AppBar.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void AppBar_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_appBarDragArmed || e.Pointer.PointerId != _appBarDragPointerId)
        {
            return;
        }

        var point = e.GetCurrentPoint(AppBar);
        if (!point.Properties.IsLeftButtonPressed)
        {
            EndAppBarDrag();
            return;
        }

        if (!_appBarDragging && Math.Abs(point.Position.X - _appBarDragStartX) < 4 && Math.Abs(point.Position.Y - _appBarDragStartY) < 4)
        {
            return;
        }

        if (!GetCursorPos(out var cursor))
        {
            return;
        }

        if (!_appBarDragging && AppWindow.Presenter is OverlappedPresenter presenter && presenter.State == OverlappedPresenterState.Maximized)
        {
            var ratio = AppBar.ActualWidth > 0 ? Math.Clamp(_appBarDragStartX / AppBar.ActualWidth, 0.1, 0.9) : 0.5;
            presenter.Restore();
            var restoredSize = AppWindow.Size;
            var newX = cursor.X - (int)(restoredSize.Width * ratio);
            var newY = cursor.Y - Math.Max(12, (int)(_appBarDragStartY * GetScale()));
            AppWindow.Move(new PointInt32(newX, newY));
            _appBarDragWindowX = newX;
            _appBarDragWindowY = newY;
            _appBarDragCursorX = cursor.X;
            _appBarDragCursorY = cursor.Y;
        }

        _appBarDragging = true;
        AppWindow.Move(new PointInt32(
            _appBarDragWindowX + cursor.X - _appBarDragCursorX,
            _appBarDragWindowY + cursor.Y - _appBarDragCursorY));
        e.Handled = true;
    }

    private void AppBar_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_appBarDragArmed && e.Pointer.PointerId == _appBarDragPointerId)
        {
            EndAppBarDrag();
            e.Handled = true;
        }
    }

    private void AppBar_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        _appBarDragArmed = false;
        _appBarDragging = false;
    }

    private void AppBar_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        var position = e.GetPosition(AppBar);
        if (IsInteractiveSource(e.OriginalSource) || position.X >= AppBar.ActualWidth - GetRightInsetLogical())
        {
            return;
        }

        _appBarDragArmed = false;
        _appBarDragging = false;
        AppBar.ReleasePointerCaptures();
        ToggleMaximize();
        e.Handled = true;
    }

    private void EndAppBarDrag()
    {
        _appBarDragArmed = false;
        _appBarDragging = false;
        AppBar.ReleasePointerCaptures();
    }

    private void ToggleMaximize()
    {
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            if (presenter.State == OverlappedPresenterState.Maximized)
            {
                presenter.Restore();
            }
            else
            {
                presenter.Maximize();
            }
        }
    }

    private bool IsInteractiveSource(object? source)
    {
        var current = source as DependencyObject;
        while (current is not null && !ReferenceEquals(current, AppBar))
        {
            if (current is ButtonBase or TextBox or ComboBox)
            {
                return true;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return false;
    }

    private void ConfigureMinimumSize()
    {
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            var scale = GetScale();
            presenter.PreferredMinimumWidth = (int)Math.Round(MinWindowWidthLogical * scale);
            presenter.PreferredMinimumHeight = (int)Math.Round(MinWindowHeightLogical * scale);
        }
    }

    private void UpdateNav(string page)
    {
        _activePage = page;
        if (page is "daily" or "work")
        {
            _mode = page;
        }

        HomeNav.IsChecked = page == "home";
        SettingsNav.IsChecked = page == "settings";
        DailyModeButton.IsChecked = _mode == "daily";
        WorkModeButton.IsChecked = _mode == "work";
        var targetX = _mode == "work" ? 86d : 0d;
        ModeThumbLabel.Text = _mode == "work" ? "工作" : "日常";
        if (Math.Abs(ModeThumbTransform.X - targetX) > 0.5)
        {
            var animation = new DoubleAnimation
            {
                To = targetX,
                Duration = TimeSpan.FromMilliseconds(180),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            };
            var storyboard = new Storyboard();
            Storyboard.SetTarget(animation, ModeThumbTransform);
            Storyboard.SetTargetProperty(animation, "X");
            storyboard.Children.Add(animation);
            storyboard.Begin();
        }
        else
        {
            ModeThumbTransform.X = targetX;
        }
    }

    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (sender.Presenter is not OverlappedPresenter presenter)
        {
            return;
        }

        if (args.DidPresenterChange)
        {
            if (presenter.State == OverlappedPresenterState.Maximized)
            {
                _maximized = true;
            }
            else if (presenter.State == OverlappedPresenterState.Restored)
            {
                _maximized = false;
            }
        }

        if (args.DidSizeChange)
        {
            UpdateRightInset();
        }

        if ((args.DidPositionChange || args.DidSizeChange) && presenter.State == OverlappedPresenterState.Restored)
        {
            RememberNormalBounds();
        }
    }

    private void RememberNormalBounds()
    {
        if (AppWindow.Presenter is not OverlappedPresenter presenter || presenter.State != OverlappedPresenterState.Restored)
        {
            return;
        }

        var position = AppWindow.Position;
        var size = AppWindow.Size;
        _normalX = position.X;
        _normalY = position.Y;
        _normalWidth = size.Width;
        _normalHeight = size.Height;
        _hasNormalBounds = true;
    }

    public void PersistWindowPlacement()
    {
        try
        {
            if (AppWindow.Presenter is not OverlappedPresenter presenter)
            {
                return;
            }

            if (presenter.State == OverlappedPresenterState.Restored)
            {
                _maximized = false;
                RememberNormalBounds();
            }
            else if (presenter.State == OverlappedPresenterState.Maximized)
            {
                _maximized = true;
            }

            if (_hasNormalBounds)
            {
                _services.Settings.Set(SettingKeys.MainX, _normalX);
                _services.Settings.Set(SettingKeys.MainY, _normalY);
                _services.Settings.Set(SettingKeys.MainW, _normalWidth);
                _services.Settings.Set(SettingKeys.MainH, _normalHeight);
            }

            _services.Settings.Set(SettingKeys.MainMaximized, _maximized);
        }
        catch (Exception)
        {
        }
    }

    private void RestorePlacement()
    {
        var scale = GetScale();
        var minW = (int)Math.Round(MinWindowWidthLogical * scale);
        var minH = (int)Math.Round(MinWindowHeightLogical * scale);
        var defW = (int)Math.Round(DefaultWindowWidthLogical * scale);
        var defH = (int)Math.Round(DefaultWindowHeightLogical * scale);
        try
        {
            var width = _services.Settings.Get(SettingKeys.MainW, 0);
            var height = _services.Settings.Get(SettingKeys.MainH, 0);
            if (width >= minW && height >= minH)
            {
                var x = _services.Settings.Get<int?>(SettingKeys.MainX, null);
                var y = _services.Settings.Get<int?>(SettingKeys.MainY, null);
                if (x is not null && y is not null)
                {
                    var targetRect = new RectInt32(x.Value, y.Value, width, height);
                    var display = DisplayArea.GetFromRect(targetRect, DisplayAreaFallback.Primary);
                    var work = display.WorkArea;
                    var clampedW = Math.Min(width, Math.Max(minW, work.Width));
                    var clampedH = Math.Min(height, Math.Max(minH, work.Height));
                    var clampedX = Math.Clamp(x.Value, work.X, Math.Max(work.X, work.X + work.Width - clampedW));
                    var clampedY = Math.Clamp(y.Value, work.Y, Math.Max(work.Y, work.Y + work.Height - clampedH));
                    AppWindow.MoveAndResize(new RectInt32(clampedX, clampedY, clampedW, clampedH));
                    return;
                }

                AppWindow.Resize(new SizeInt32(width, height));
                return;
            }

            AppWindow.Resize(new SizeInt32(defW, defH));
        }
        catch (Exception)
        {
            AppWindow.Resize(new SizeInt32(defW, defH));
        }
    }

    public void ShowInitialPage()
    {
        var lastPage = _services.Settings.Get<string?>(SettingKeys.LastPage, null);
        if (lastPage is "daily" or "work")
        {
            _mode = lastPage;
        }

        switch (lastPage)
        {
            case "daily":
                ShowDaily();
                break;
            case "work":
                ShowWork();
                break;
            default:
                ShowHome();
                break;
        }
    }

    private async void GlobalSearch_Click(object sender, RoutedEventArgs e)
    {
        var hit = await GlobalSearchDialog.ShowAsync(_services, Shell.XamlRoot);
        if (hit is null)
        {
            return;
        }

        switch (hit.Kind)
        {
            case "session":
                if (hit.Origin == SessionOrigin.Work)
                {
                    ShowWork(hit.Id);
                }
                else
                {
                    ShowDaily(hit.Id);
                }

                break;
            case "note":
                ShowDaily();
                _dailyView?.OpenSection("notes", hit.Id);
                break;
            case "todo":
                ShowDaily();
                _dailyView?.OpenSection("todos");
                break;
            case "fragment":
                ShowDaily();
                _dailyView?.OpenSection("records");
                break;
        }
    }

    private void HomeNav_Click(object sender, RoutedEventArgs e)
    {
        if (_activePage == "home")
        {
            UpdateNav(_activePage);
            return;
        }

        ShowHome();
    }

    private void DailyNav_Click(object sender, RoutedEventArgs e)
    {
        if (_activePage == "daily")
        {
            UpdateNav(_activePage);
            return;
        }

        ShowDaily();
    }

    private void WorkNav_Click(object sender, RoutedEventArgs e)
    {
        if (_activePage == "work")
        {
            UpdateNav(_activePage);
            return;
        }

        ShowWork();
    }

    private void SettingsNav_Click(object sender, RoutedEventArgs e)
    {
        if (_activePage == "settings")
        {
            UpdateNav(_activePage);
            return;
        }

        ShowSettings();
    }

    private void SwitchHost(UIElement view)
    {
        if (!RootHost.Children.Contains(view))
        {
            RootHost.Children.Add(view);
        }

        foreach (var child in RootHost.Children)
        {
            child.Visibility = ReferenceEquals(child, view) ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    public void ShowHome()
    {
        _services.Settings.Set(SettingKeys.LastPage, "home");
        _homeView ??= new HomeView(_services, ShowDaily, ShowWork, ShowSettings, OpenDailySection);
        _homeView.Refresh();
        _returnAction = ShowHome;
        SwitchHost(_homeView);
        UpdateNav("home");
    }

    public void ShowDaily(string? sessionId = null)
    {
        _services.Settings.Set(SettingKeys.LastPage, "daily");
        if (_dailyView is null)
        {
            _dailyView = new DailyView(_services, sessionId, ShowHome, () => ShowWork(), ShowSettings);
        }
        else if (sessionId is not null)
        {
            _dailyView.ActivateSession(sessionId);
        }
        else
        {
            _dailyView.RefreshOnReturn();
        }

        _returnAction = () => ShowDaily();
        SwitchHost(_dailyView);
        UpdateNav("daily");
    }

    public void ShowWork(string? sessionId = null)
    {
        _services.Settings.Set(SettingKeys.LastPage, "work");
        if (_workView is null)
        {
            _workView = new WorkView(_services, sessionId, ShowHome, () => ShowDaily(), ShowSettings);
        }
        else if (sessionId is not null)
        {
            _workView.ActivateSession(sessionId);
        }
        else
        {
            _workView.RefreshOnReturn();
        }

        _returnAction = () => ShowWork();
        SwitchHost(_workView);
        UpdateNav("work");
    }

    private void OpenDailySection(string section)
    {
        ShowDaily();
        _dailyView?.OpenSection(section);
    }

    public void ShowSettings()
    {
        var returnAction = _returnAction ?? ShowHome;
        _settingsView ??= new SettingsView(_services, returnAction);
        _returnAction = returnAction;
        SwitchHost(_settingsView);
        UpdateNav("settings");
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }
}
