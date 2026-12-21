using Microsoft.UI.Xaml;
using Mochi.App.Services;
using Mochi.App.Shell;
using Mochi.Core.Domain;
using Mochi.Core.Storage;

namespace Mochi.App;

public partial class App : Application
{
    private const string MutexName = "Local\\Mochi.Desktop.SingleInstance";
    private const string ActivateEventName = "Local\\Mochi.Desktop.Activate";

    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _activateEvent;
    private CancellationTokenSource? _activateCts;
    private AppHost? _host;
    private MainWindow? _mainWindow;
    private OverlayWindow? _overlayWindow;
    private TrayService? _tray;
    private bool _exiting;

    public App()
    {
        InitializeComponent();
        UnhandledException += OnUnhandledException;
    }

    public static AppHost Host { get; private set; } = null!;
    public static MainWindow? CurrentMainWindow { get; private set; }
    public static bool IsExiting { get; private set; }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var dataRoot = ResolveDataRoot();
        var useSingleInstance = string.Equals(
            Path.GetFullPath(dataRoot).TrimEnd(Path.DirectorySeparatorChar),
            Path.GetFullPath(AppPaths.DefaultDataRoot).TrimEnd(Path.DirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase);

        if (useSingleInstance)
        {
            _singleInstanceMutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
            if (!createdNew)
            {
                try
                {
                    using var existing = EventWaitHandle.OpenExisting(ActivateEventName);
                    existing.Set();
                }
                catch (Exception)
                {
                }

                Exit();
                return;
            }

            _activateEvent = new EventWaitHandle(initialState: false, EventResetMode.AutoReset, ActivateEventName);
            _activateCts = new CancellationTokenSource();
            StartActivateListener(_activateCts.Token);
        }

        try
        {
            _host = new AppHost(dataRoot);
            Host = _host;

            _mainWindow = new MainWindow(_host);
            CurrentMainWindow = _mainWindow;
            _host.Theme.RegisterWindow(_mainWindow);

            _overlayWindow = new OverlayWindow(_host, ShowMainWindow);
            _host.Theme.RegisterWindow(_overlayWindow);

            _mainWindow.Closing += () =>
            {
            };

            _host.Navigation.OverlayToggleRequested += ToggleOverlay;
            _host.Theme.StyleDictionaryChanged += RecreateWindowsForStyleSwitch;

            InitializeTray();

            _mainWindow.Activate();
            _host.StartBackgroundMcpRefresh();

            if (_host.Settings.Get(SettingKeys.OverlayVisible, true))
            {
                _overlayWindow.ShowOverlay();
            }
        }
        catch (Exception ex)
        {
            LogCrash(dataRoot, "OnLaunched", ex);
            Exit();
        }
    }

    public void ShowMainWindow()
    {
        if (_mainWindow is null)
        {
            return;
        }

        _mainWindow.Activate();
        _mainWindow.RestoreAndBringToFront();
    }

    public bool HasTray => _tray is not null;

    public bool IsOverlayVisible => _overlayWindow?.IsShown ?? false;

    public void SetOverlayVisible(bool visible)
    {
        if (_overlayWindow is null || _host is null)
        {
            return;
        }

        if (visible)
        {
            _overlayWindow.ShowOverlay();
        }
        else
        {
            _overlayWindow.HideOverlay();
        }

        _host.Settings.Set(SettingKeys.OverlayVisible, visible);
    }

    private void RecreateWindowsForStyleSwitch()
    {
        if (_host is null || _exiting || _mainWindow is null)
        {
            return;
        }

        // 延后到当前点击事件栈结束后再销毁旧窗口，避免在 Click 回调内关闭所属窗口。
        _mainWindow.DispatcherQueue.TryEnqueue(() =>
        {
            if (_host is null || _exiting)
            {
                return;
            }

            var oldMain = _mainWindow;
            var oldOverlay = _overlayWindow;
            var wasInSettings = _host.Navigation.InSettings;
            var activeMode = _host.Navigation.CurrentMode;
            var settingsSection = _host.Settings.Get(SettingKeys.SettingsSection, "appearance");
            var overlayShown = oldOverlay?.IsShown ?? false;

            var nextMain = new MainWindow(_host);
            _mainWindow = nextMain;
            CurrentMainWindow = nextMain;
            _host.Theme.RegisterWindow(nextMain);

            if (wasInSettings)
            {
                nextMain.ShowSettings(settingsSection);
            }
            else
            {
                nextMain.ShowMode(activeMode);
            }

            var nextOverlay = new OverlayWindow(_host, ShowMainWindow);
            _overlayWindow = nextOverlay;
            _host.Theme.RegisterWindow(nextOverlay);

            nextMain.Activate();
            if (overlayShown)
            {
                nextOverlay.ShowOverlay();
            }

            oldOverlay?.ForceClose();
            oldMain?.ForceClose();
        });
    }

    public void ApplyOverlayTopmost() => _overlayWindow?.ApplyTopmost();

    public void ToggleOverlay()
    {
        if (_overlayWindow is null || _host is null)
        {
            return;
        }

        var visible = _overlayWindow.ToggleOverlay();
        _host.Settings.Set(SettingKeys.OverlayVisible, visible);
    }

    public bool UpdateHotkey(uint modifiers, uint virtualKey)
        => _tray?.UpdateHotkey(modifiers, virtualKey) ?? false;

    public bool HotkeyRegistered => _tray?.HotkeyRegistered ?? false;

    public async void ExitApplication()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        IsExiting = true;

        try
        {
            _activateCts?.Cancel();
            _activateCts?.Dispose();
            _activateCts = null;
            _activateEvent?.Dispose();
            _activateEvent = null;

            _tray?.Dispose();
            _tray = null;

            _overlayWindow?.ForceClose();
            _mainWindow?.ForceClose();

            if (_host is not null)
            {
                await _host.DisposeAsync();
                _host = null;
            }
        }
        catch (Exception)
        {
        }
        finally
        {
            _singleInstanceMutex?.Dispose();
            _singleInstanceMutex = null;
            Exit();
        }
    }

    private void InitializeTray()
    {
        if (_host is null || _mainWindow is null)
        {
            return;
        }

        var mods = _host.Settings.Get<uint>(SettingKeys.HotkeyModifiers, 0x0003);
        var vk = _host.Settings.Get<uint>(SettingKeys.HotkeyVirtualKey, 0x4D);

        try
        {
            _tray = new TrayService(
                onLeftClick: ShowMainWindow,
                onHotkey: ToggleOverlay,
                onMenu: HandleTrayMenu,
                dispatch: action => _mainWindow.DispatcherQueue.TryEnqueue(() => action()),
                hotkeyModifiers: mods,
                hotkeyVirtualKey: vk);
        }
        catch (Exception)
        {
            _tray = null;
        }
    }

    private void HandleTrayMenu(string action)
    {
        if (_host is null)
        {
            return;
        }

        switch (action)
        {
            case "toggleOverlay":
                ToggleOverlay();
                break;

            case "daily":
                ShowMainWindow();
                _host.Navigation.SwitchMode(AppMode.Daily);
                break;

            case "work":
                ShowMainWindow();
                _host.Navigation.SwitchMode(AppMode.Work);
                break;

            case "settings":
                ShowMainWindow();
                _host.Navigation.OpenSettings();
                break;

            case "togglePalette":
                _host.Theme.TogglePalette();
                break;

            case "exit":
                ExitApplication();
                break;
        }
    }

    private void StartActivateListener(CancellationToken token)
    {
        Task.Run(() =>
        {
            while (!token.IsCancellationRequested && _activateEvent is not null)
            {
                try
                {
                    if (_activateEvent.WaitOne(500) && !token.IsCancellationRequested)
                    {
                        _mainWindow?.DispatcherQueue.TryEnqueue(ShowMainWindow);
                    }
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
            }
        }, token);
    }

    private static string ResolveDataRoot()
    {
        var env = Environment.GetEnvironmentVariable("MOCHI_DATA_ROOT");
        if (!string.IsNullOrWhiteSpace(env))
        {
            return Path.GetFullPath(env.Trim());
        }

        return AppPaths.DefaultDataRoot;
    }

    private static void LogCrash(string dataRoot, string stage, Exception? ex)
    {
        try
        {
            Directory.CreateDirectory(dataRoot);
            File.AppendAllText(
                Path.Combine(dataRoot, "error.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {stage}: {ex}\n\n");
        }
        catch (Exception)
        {
        }
    }

    private static void OnUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        LogCrash(ResolveDataRoot(), $"UnhandledException({e.Message})", e.Exception);
        e.Handled = true;
    }
}
