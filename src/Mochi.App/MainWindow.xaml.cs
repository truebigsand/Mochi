using System.IO;
using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Mochi.App.Services;
using Mochi.App.Views;
using Windows.Graphics;
using WinRT.Interop;

namespace Mochi.App;

public sealed partial class MainWindow : Window
{
    private const int MinWindowWidth = 1220;
    private const int MinWindowHeight = 680;
    private const int DefaultWindowWidth = 1240;
    private const int DefaultWindowHeight = 800;
    private readonly AppServices _services;
    private Action? _returnAction;
    private string _activePage = "home";
    private string _mode = "daily";
    private readonly IntPtr _hwnd;
    private long _lastAppBarClickTick;
    private double _lastAppBarClickX;
    private double _lastAppBarClickY;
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
        _hwnd = WindowNative.GetWindowHandle(this);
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
        Shell.Loaded += (_, _) =>
        {
            SetTitleBar(TitleBarBrand);
            InitialFocusSink.Focus(FocusState.Programmatic);
            ConfigureCaptionButtons();
        };
        Shell.ActualThemeChanged += (_, _) => ConfigureCaptionButtons();
        ConfigureCaptionButtons();
        ConfigureMinimumSize();
        AppWindow.Changed += OnAppWindowChanged;
        RestorePlacement();
        RememberNormalBounds();
        if (_services.Settings.Get("mainMaximized", false) && AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.Maximize();
            _maximized = true;
        }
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

        // The system caption buttons sit above the AppBar at the top right. Do not
        // turn their clicks into a window move; let Windows handle minimize/maximize/close.
        if (point.Position.X >= AppBar.ActualWidth - 146)
        {
            return;
        }

        var now = Environment.TickCount64;
        var position = point.Position;
        var isDoubleClick = now - _lastAppBarClickTick <= 450
            && Math.Abs(position.X - _lastAppBarClickX) < 6
            && Math.Abs(position.Y - _lastAppBarClickY) < 6;
        _lastAppBarClickTick = now;
        _lastAppBarClickX = position.X;
        _lastAppBarClickY = position.Y;
        e.Handled = true;
        if (isDoubleClick)
        {
            _lastAppBarClickTick = 0;
            ToggleMaximize();
            return;
        }

        ReleaseCapture();
        SendMessage(_hwnd, 0x00A1, new IntPtr(2), IntPtr.Zero);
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
            presenter.PreferredMinimumWidth = MinWindowWidth;
            presenter.PreferredMinimumHeight = MinWindowHeight;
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
        ModeThumbTransform.X = _mode == "work" ? 90 : 0;
        ModeThumbLabel.Text = _mode == "work" ? "工作" : "日常";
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
                _services.Settings.Set("mainX", _normalX);
                _services.Settings.Set("mainY", _normalY);
                _services.Settings.Set("mainW", _normalWidth);
                _services.Settings.Set("mainH", _normalHeight);
            }

            _services.Settings.Set("mainMaximized", _maximized);
        }
        catch (Exception)
        {
        }
    }

    private void RestorePlacement()
    {
        try
        {
            var width = _services.Settings.Get("mainW", 0);
            var height = _services.Settings.Get("mainH", 0);
            if (width >= MinWindowWidth && height >= MinWindowHeight)
            {
                var x = _services.Settings.Get<int?>("mainX", null);
                var y = _services.Settings.Get<int?>("mainY", null);
                if (x is not null && y is not null)
                {
                    var display = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
                    var work = display.WorkArea;
                    x = Math.Clamp(x.Value, work.X, Math.Max(work.X, work.X + work.Width - width));
                    y = Math.Clamp(y.Value, work.Y, Math.Max(work.Y, work.Y + work.Height - height));
                    AppWindow.MoveAndResize(new RectInt32(x.Value, y.Value, width, height));
                    return;
                }

                AppWindow.Resize(new SizeInt32(Math.Max(width, MinWindowWidth), Math.Max(height, MinWindowHeight)));
                return;
            }

            AppWindow.Resize(new SizeInt32(DefaultWindowWidth, DefaultWindowHeight));
        }
        catch (Exception)
        {
            AppWindow.Resize(new SizeInt32(DefaultWindowWidth, DefaultWindowHeight));
        }
    }

    public void ShowInitialPage()
    {
        var lastPage = _services.Settings.Get<string?>("lastPage", null);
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

    private void HomeNav_Click(object sender, RoutedEventArgs e) => ShowHome();

    private void DailyNav_Click(object sender, RoutedEventArgs e) => ShowDaily();

    private void WorkNav_Click(object sender, RoutedEventArgs e) => ShowWork();

    private void SettingsNav_Click(object sender, RoutedEventArgs e) => ShowSettings();

    public void ShowHome()
    {
        _services.Settings.Set("lastPage", "home");
        var view = new HomeView(_services, ShowDaily, ShowWork, ShowSettings);
        _returnAction = ShowHome;
        RootHost.Children.Clear();
        RootHost.Children.Add(view);
        UpdateNav("home");
    }

    public void ShowDaily(string? sessionId = null)
    {
        _services.Settings.Set("lastPage", "daily");
        var view = new DailyView(_services, sessionId, ShowHome, () => ShowWork(), ShowSettings);
        _returnAction = () => ShowDaily();
        RootHost.Children.Clear();
        RootHost.Children.Add(view);
        UpdateNav("daily");
    }

    public void ShowWork(string? sessionId = null)
    {
        _services.Settings.Set("lastPage", "work");
        var view = new WorkView(_services, sessionId, ShowHome, ShowDaily, ShowSettings);
        _returnAction = () => ShowWork();
        RootHost.Children.Clear();
        RootHost.Children.Add(view);
        UpdateNav("work");
    }

    public void ShowSettings()
    {
        var returnAction = _returnAction ?? ShowHome;
        var view = new SettingsView(_services, returnAction);
        RootHost.Children.Clear();
        RootHost.Children.Add(view);
        UpdateNav("settings");
    }

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
}