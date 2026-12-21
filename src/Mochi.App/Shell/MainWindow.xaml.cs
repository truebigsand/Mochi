using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Mochi.App.Features.Daily;
using Mochi.App.Features.Settings;
using Mochi.App.Features.Work;
using Mochi.App.Platform;
using Mochi.Core.Domain;
using Mochi.Core.Storage;
using Windows.Graphics;
using WinRT.Interop;

namespace Mochi.App.Shell;

public sealed partial class MainWindow : Window
{
    private readonly AppHost _host;
    private readonly ILogger<MainWindow>? _logger;
    private DailyShellView? _dailyView;
    private WorkShellView? _workView;
    private SettingsShellView? _settingsView;
    private bool _forceClose;
    private bool _initialized;
    private bool _suppressModeSelection;

    public MainWindow(AppHost host)
    {
        _host = host;
        _logger = host.Services.GetService<ILogger<MainWindow>>();
        InitializeComponent();

        (_host.Dispatcher as WinUiDispatcher)?.Attach(DispatcherQueue);
        _host.Dialogs.AttachOwner(this);

        ConfigureWindowChrome();
        TryEnableMica();
        RestoreWindowBounds();
        UpdateThemeChrome();

        Activated += (_, e) =>
        {
            AppBarGrid.Opacity = e.WindowActivationState == WindowActivationState.Deactivated ? 0.78 : 1.0;
        };

        var commaAccel = new KeyboardAccelerator
        {
            Key = (Windows.System.VirtualKey)188,
            Modifiers = Windows.System.VirtualKeyModifiers.Control,
        };
        commaAccel.Invoked += OnSettingsAccelerator;
        RootGrid.KeyboardAccelerators.Add(commaAccel);

        _host.Theme.ThemeChanged += OnThemeChanged;
        _host.Navigation.ModeRequested += ShowMode;
        _host.Navigation.SettingsRequested += ShowSettings;
        _host.Navigation.DailySectionRequested += OnDailySectionRequested;
        _host.Navigation.SummarizeRequested += OnSummarizeRequested;
        _host.Navigation.OpenConversationRequested += OnOpenConversationRequested;
        _host.Navigation.NewConversationRequested += OnNewConversationRequested;

        RootGrid.Loaded += OnRootLoaded;
        AppWindow.Changed += OnAppWindowChanged;
        Closed += OnWindowClosed;
        AppWindow.Closing += OnAppWindowClosing;

        var savedMode = SqliteUtil.ParseEnum(_host.Settings.Get<string?>(SettingKeys.ActiveMode, null), AppMode.Daily);
        ShowMode(savedMode);
        _initialized = true;
    }

    public IntPtr Hwnd => WindowNative.GetWindowHandle(this);

    public void RestoreAndBringToFront()
    {
        try
        {
            if (AppWindow.Presenter is OverlappedPresenter presenter && presenter.State == OverlappedPresenterState.Minimized)
            {
                presenter.Restore();
            }

            AppWindow.Show();
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(ex, "恢复主窗口到前台失败。");
        }
    }

    public void ForceClose()
    {
        _forceClose = true;
        PersistWindowBounds();
        Close();
    }

    public void ShowMode(AppMode mode)
    {
        _host.Navigation.CurrentMode = mode;
        _host.Navigation.InSettings = false;
        _host.Settings.Set(SettingKeys.ActiveMode, mode.ToString());

        if (mode == AppMode.Daily)
        {
            _dailyView ??= new DailyShellView(_host, this);
            ContentHost.Content = _dailyView;
        }
        else
        {
            if (_workView is null)
            {
                _workView = new WorkShellView(_host, this);
                _workView.RightPanelVisibilityChanged += _ =>
                    UpdateSegmentStyles(_host.Navigation.CurrentMode, _host.Navigation.InSettings);
            }

            ContentHost.Content = _workView;
        }

        UpdateSegmentStyles(activeMode: mode, inSettings: false);
    }

    public void ShowSettings(string? section = null)
    {
        _host.Navigation.InSettings = true;
        _settingsView ??= new SettingsShellView(_host, this);
        if (!string.IsNullOrWhiteSpace(section))
        {
            _settingsView.SelectSection(section);
        }

        ContentHost.Content = _settingsView;
        UpdateSegmentStyles(activeMode: _host.Navigation.CurrentMode, inSettings: true);
    }

    private void ConfigureWindowChrome()
    {
        ExtendsContentIntoTitleBar = true;
        try
        {
            if (AppWindowTitleBar.IsCustomizationSupported())
            {
                AppWindow.TitleBar.ExtendsContentIntoTitleBar = true;
                AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
            }

            SetTitleBar(DragRegion);
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Mochi.ico");
            if (File.Exists(iconPath))
            {
                AppWindow.SetIcon(iconPath);
            }

            if (AppWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.PreferredMinimumWidth = 960;
                presenter.PreferredMinimumHeight = 620;
            }
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(ex, "配置主窗口标题栏失败。");
        }

        DragRegion.DoubleTapped += (_, _) =>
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
        };
    }

    private void RestoreWindowBounds()
    {
        var w = _host.Settings.Get(SettingKeys.MainW, 1260);
        var h = _host.Settings.Get(SettingKeys.MainH, 800);
        var hasPos = _host.Settings.Get<int?>(SettingKeys.MainX, null) is not null
                     && _host.Settings.Get<int?>(SettingKeys.MainY, null) is not null;

        w = Math.Clamp(w, 960, 3840);
        h = Math.Clamp(h, 620, 2160);

        if (hasPos)
        {
            var savedX = _host.Settings.Get(SettingKeys.MainX, 120);
            var savedY = _host.Settings.Get(SettingKeys.MainY, 80);
            var target = new RectInt32(savedX, savedY, w, h);
            try
            {
                var display = DisplayArea.GetFromRect(target, DisplayAreaFallback.Nearest);
                var work = display.WorkArea;
                var clampedX = Math.Clamp(savedX, work.X, Math.Max(work.X, work.X + work.Width - 200));
                var clampedY = Math.Clamp(savedY, work.Y, Math.Max(work.Y, work.Y + work.Height - 120));
                AppWindow.MoveAndResize(new RectInt32(clampedX, clampedY, Math.Min(w, work.Width), Math.Min(h, work.Height)));
            }
            catch (Exception ex)
            {
                _logger?.LogDebug(ex, "恢复主窗口位置失败，仅应用尺寸。");
                AppWindow.Resize(new SizeInt32(w, h));
            }
        }
        else
        {
            AppWindow.Resize(new SizeInt32(w, h));
            try
            {
                var display = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
                var work = display.WorkArea;
                var cx = work.X + Math.Max(0, (work.Width - w) / 2);
                var cy = work.Y + Math.Max(0, (work.Height - h) / 2);
                AppWindow.Move(new PointInt32(cx, cy));
            }
            catch (Exception ex)
            {
                _logger?.LogDebug(ex, "居中主窗口失败。");
            }
        }

        if (_host.Settings.Get(SettingKeys.MainMaximized, false) && AppWindow.Presenter is OverlappedPresenter p)
        {
            p.Maximize();
        }
    }

    private void PersistWindowBounds()
    {
        if (!_initialized)
        {
            return;
        }

        try
        {
            if (AppWindow.Presenter is OverlappedPresenter p)
            {
                var maximized = p.State == OverlappedPresenterState.Maximized;
                _host.Settings.Set(SettingKeys.MainMaximized, maximized);
                if (p.State == OverlappedPresenterState.Restored)
                {
                    _host.Settings.Set(SettingKeys.MainX, AppWindow.Position.X);
                    _host.Settings.Set(SettingKeys.MainY, AppWindow.Position.Y);
                    _host.Settings.Set(SettingKeys.MainW, AppWindow.Size.Width);
                    _host.Settings.Set(SettingKeys.MainH, AppWindow.Size.Height);
                }
            }
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(ex, "持久化主窗口位置失败。");
        }
    }

    private void TryEnableMica()
    {
        try
        {
            if (Microsoft.UI.Composition.SystemBackdrops.MicaController.IsSupported())
            {
                SystemBackdrop = new MicaBackdrop { Kind = Microsoft.UI.Composition.SystemBackdrops.MicaKind.Base };
                return;
            }
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(ex, "启用 Mica 背景失败，回退纯色。");
        }

        RootGrid.Background = _host.Theme.Brush("MochiBgBrush");
        AppBarGrid.Background = _host.Theme.Brush("MochiSidebarBrush");
    }

    private void UpdateSegmentStyles(AppMode activeMode, bool inSettings)
    {
        var workActive = !inSettings && activeMode == AppMode.Work;
        var target = activeMode == AppMode.Work ? WorkSelectorItem : DailySelectorItem;
        if (!ReferenceEquals(ModeSelectorBar.SelectedItem, target))
        {
            _suppressModeSelection = true;
            try
            {
                ModeSelectorBar.SelectedItem = target;
            }
            finally
            {
                _suppressModeSelection = false;
            }
        }

        ModeSelectorBar.Opacity = inSettings ? 0.55 : 1.0;
        SettingsButton.Style = Application.Current.Resources[inSettings ? "IconButtonActiveStyle" : "IconButtonStyle"] as Style;
        RightPanelToggleButton.Visibility = workActive ? Visibility.Visible : Visibility.Collapsed;
        var rightOpen = _workView?.IsRightPanelOpen ?? true;
        RightPanelToggleButton.Style = Application.Current.Resources[rightOpen ? "IconButtonActiveStyle" : "IconButtonStyle"] as Style;
        ToolTipService.SetToolTip(RightPanelToggleButton, rightOpen ? "隐藏右侧面板" : "显示右侧面板");
    }

    private void OnRootLoaded(object sender, RoutedEventArgs e) => UpdateRightInset();

    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (args.DidSizeChange || args.DidPresenterChange)
        {
            UpdateRightInset();
        }
    }

    private void UpdateRightInset()
    {
        try
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            var dpi = NativeMethods.GetDpiForWindow(hwnd);
            var scale = dpi > 0 ? dpi / 96.0 : 1.0;
            var rightPx = AppWindow.TitleBar.RightInset;
            var rightDip = rightPx > 0 ? Math.Ceiling(rightPx / scale) : 146;
            AppBarGrid.Padding = new Thickness(14, 0, Math.Max(rightDip, 140), 0);
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(ex, "更新标题栏右侧留白失败。");
        }
    }

    private void UpdateThemeChrome()
    {
        var fluent = _host.Theme.Palette == ThemePalette.Fluent;
        AppBarGrid.BorderThickness = fluent ? new Thickness(0) : new Thickness(0, 0, 0, 1);
    }

    private void OnThemeChanged() => DispatcherQueue.TryEnqueue(() =>
    {
        UpdateThemeChrome();
        UpdateSegmentStyles(_host.Navigation.CurrentMode, _host.Navigation.InSettings);
    });

    private void OnDailySectionRequested(string section, string? itemId)
    {
        ShowMode(AppMode.Daily);
        _dailyView?.SelectSection(section, itemId);
    }

    private void OnSummarizeRequested(string text, IReadOnlyList<MessageReference>? references)
    {
        ShowMode(AppMode.Daily);
        _dailyView?.OpenChatWithDraft(text, references);
    }

    private void OnOpenConversationRequested(string conversationId)
    {
        var conv = _host.Conversations.Get(conversationId);
        if (conv is null) return;

        ShowMode(conv.Mode);
        if (conv.Mode == AppMode.Work)
        {
            _workView?.OpenConversation(conversationId);
        }
        else
        {
            _dailyView?.OpenConversation(conversationId);
        }
    }

    private void OnNewConversationRequested()
    {
        if (_host.Navigation.CurrentMode == AppMode.Work)
        {
            _workView?.CreateNewConversation();
        }
        else
        {
            _dailyView?.CreateNewConversation();
        }
    }

    private bool _paletteOpen;

    private async void ShowCommandPalette()
    {
        if (_paletteOpen || RootGrid.XamlRoot is null) return;
        _paletteOpen = true;
        try
        {
            var palette = new CommandPalette(_host, RootGrid.XamlRoot);
            await palette.ShowAsync();
        }
        finally
        {
            _paletteOpen = false;
        }
    }

    private void OnModeItemTapped(object sender, TappedRoutedEventArgs e)
    {
        if (!_host.Navigation.InSettings) return;
        if (ReferenceEquals(sender, WorkSelectorItem)) ShowMode(AppMode.Work);
        else if (ReferenceEquals(sender, DailySelectorItem)) ShowMode(AppMode.Daily);
    }

    private void OnModeSelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (_suppressModeSelection || sender.SelectedItem is null) return;
        if (ReferenceEquals(sender.SelectedItem, WorkSelectorItem)) ShowMode(AppMode.Work);
        else if (ReferenceEquals(sender.SelectedItem, DailySelectorItem)) ShowMode(AppMode.Daily);
    }

    private void OnSearchPillClicked(object sender, RoutedEventArgs e) => ShowCommandPalette();
    private void OnRightPanelToggleClicked(object sender, RoutedEventArgs e) => _workView?.ToggleRightPanel();
    private void OnOverlayToggleClicked(object sender, RoutedEventArgs e) => _host.Navigation.RequestOverlayToggle();
    private void OnSettingsClicked(object sender, RoutedEventArgs e) => ShowSettings();

    private void OnCommandPaletteAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        ShowCommandPalette();
    }

    private void OnSettingsAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        ShowSettings();
    }

    private void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        PersistWindowBounds();
        if (_forceClose)
        {
            return;
        }

        var app = Application.Current as App;
        var closeToTray = _host.Settings.Get(SettingKeys.CloseToTray, true) && app?.HasTray == true;
        args.Cancel = true;
        if (closeToTray)
        {
            sender.Hide();
        }
        else
        {
            app?.ExitApplication();
        }
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        RootGrid.Loaded -= OnRootLoaded;
        AppWindow.Changed -= OnAppWindowChanged;
        AppWindow.Closing -= OnAppWindowClosing;
        _host.Theme.ThemeChanged -= OnThemeChanged;
        _host.Navigation.ModeRequested -= ShowMode;
        _host.Navigation.SettingsRequested -= ShowSettings;
        _host.Navigation.DailySectionRequested -= OnDailySectionRequested;
        _host.Navigation.SummarizeRequested -= OnSummarizeRequested;
        _host.Navigation.OpenConversationRequested -= OnOpenConversationRequested;
        _host.Navigation.NewConversationRequested -= OnNewConversationRequested;

        _dailyView?.DisposeSubscriptions();
        _workView?.DisposeSubscriptions();
        _settingsView?.DisposeSubscriptions();
    }
}
