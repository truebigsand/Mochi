using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Mochi.App.Services;
using Mochi.App.Shell;
using Mochi.Core.Data;

namespace Mochi.App;

public partial class App : Application
{
    private MainWindow? _mainWindow;
    private PetWindow? _petWindow;
    private TrayHost? _trayHost;
    private Mutex? _instanceMutex;
    private EventWaitHandle? _activateEvent;
    private bool _exiting;

    public static MainWindow? MainWindow { get; private set; }
    public static AppServices Services { get; private set; } = null!;
    public static event Action? MainWindowClosing;

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        bool createdNew;
        try
        {
            _instanceMutex = new Mutex(true, "Local\\Mochi.SingleInstance", out createdNew);
        }
        catch (AbandonedMutexException)
        {
            createdNew = true;
        }

        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\Mochi.Activate");
        if (!createdNew)
        {
            try
            {
                _activateEvent.Set();
            }
            catch (Exception)
            {
            }

            _activateEvent.Dispose();
            _instanceMutex?.Dispose();
            Exit();
            return;
        }

        StartActivationListener();
        Services = new AppServices();
        _mainWindow = new MainWindow(Services);
        MainWindow = _mainWindow;
        _mainWindow.AppWindow.Closing += OnMainWindowClosing;
        _mainWindow.ShowInitialPage();
        _mainWindow.Activate();

        _petWindow = new PetWindow(Services, OpenDaily, OpenWork, OpenSettings, ExitApplication);
        _petWindow.AppWindow.Closing += OnPetWindowClosing;
        if (Services.Settings.Get(SettingKeys.PetVisible, true))
        {
            _petWindow.ShowPet(persist: false);
        }

        var hotkeyModifiers = (uint)Services.Settings.Get(SettingKeys.HotkeyModifiers, 0x0003);
        var hotkeyKey = (uint)Services.Settings.Get(SettingKeys.HotkeyVirtualKey, 0x4D);
        var queue = _mainWindow.DispatcherQueue;
        _trayHost = new TrayHost(
            OnTrayLeftClick,
            OnGlobalHotkey,
            OnTrayMenu,
            action => queue.TryEnqueue(() => action()),
            hotkeyModifiers,
            hotkeyKey);
    }

    private void StartActivationListener()
    {
        var activateEvent = _activateEvent;
        _ = Task.Run(() =>
        {
            try
            {
                while (true)
                {
                    activateEvent!.WaitOne();
                    if (_exiting)
                    {
                        break;
                    }

                    _mainWindow?.DispatcherQueue.TryEnqueue(ShowMainWindow);
                }
            }
            catch (Exception)
            {
            }
        });
    }

    private void OnMainWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        _mainWindow?.PersistWindowPlacement();
        if (!_exiting)
        {
            try
            {
                MainWindowClosing?.Invoke();
            }
            catch (Exception)
            {
            }

            args.Cancel = true;
            sender.Hide();
        }
    }

    private void OnPetWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_exiting)
        {
            return;
        }

        args.Cancel = true;
        _petWindow?.HidePet();
    }

    private void ShowMainWindow()
    {
        if (_mainWindow is null)
        {
            return;
        }

        _mainWindow.AppWindow.Show();
        if (_mainWindow.AppWindow.Presenter is OverlappedPresenter presenter && presenter.State == OverlappedPresenterState.Minimized)
        {
            presenter.Restore();
        }

        _mainWindow.Activate();
    }

    private void OpenDaily(string? sessionId)
    {
        ShowMainWindow();
        _mainWindow?.ShowDaily(sessionId);
    }

    private void OpenWork()
    {
        ShowMainWindow();
        _mainWindow?.ShowWork();
    }

    private void OpenSettings()
    {
        ShowMainWindow();
        _mainWindow?.ShowSettings();
    }

    public bool ApplyHotkey(uint modifiers, uint virtualKey) => _trayHost?.UpdateHotkey(modifiers, virtualKey) ?? false;

    public bool IsHotkeyRegistered => _trayHost?.HotkeyRegistered ?? false;

    public bool IsExiting => _exiting;

    public void ApplyPetVisibility(bool visible)
    {
        if (_petWindow is null)
        {
            return;
        }

        if (visible)
        {
            _petWindow.ShowPet();
        }
        else
        {
            _petWindow.HidePet();
        }
    }

    public void ApplyPetTopmost(bool topmost) => _petWindow?.SetTopmost(topmost);

    private void OnTrayLeftClick() => TogglePetDialog();

    private void OnGlobalHotkey() => TogglePetDialog();

    private void TogglePetDialog()
    {
        if (_petWindow is null)
        {
            return;
        }

        if (!_petWindow.IsPetVisible)
        {
            _petWindow.ShowPet();
            _petWindow.Expand();
        }
        else
        {
            _petWindow.ToggleExpanded();
        }
    }

    private void OnTrayMenu(string command)
    {
        switch (command)
        {
            case "togglePet":
                if (_petWindow is null)
                {
                    break;
                }

                if (_petWindow.IsPetVisible)
                {
                    _petWindow.HidePet();
                }
                else
                {
                    _petWindow.ShowPet();
                }

                break;
            case "daily":
                OpenDaily(null);
                break;
            case "work":
                OpenWork();
                break;
            case "settings":
                OpenSettings();
                break;
            case "exit":
                ExitApplication();
                break;
        }
    }

    private void ExitApplication()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        try
        {
            MainWindowClosing?.Invoke();
        }
        catch (Exception)
        {
        }

        try
        {
            _mainWindow?.DisposeCachedViews();
        }
        catch (Exception)
        {
        }

        try
        {
            // 放到线程池执行异步清理，避免 UI 线程同步等待导致死锁。
            Task.Run(() => Services.DisposeAsync().AsTask()).Wait(TimeSpan.FromSeconds(2));
        }
        catch (Exception)
        {
        }

        try
        {
            _trayHost?.Dispose();
        }
        catch (Exception)
        {
        }

        try
        {
            _petWindow?.Close();
        }
        catch (Exception)
        {
        }

        try
        {
            _mainWindow?.Close();
        }
        catch (Exception)
        {
        }

        try
        {
            _activateEvent?.Set();
            _activateEvent?.Dispose();
        }
        catch (Exception)
        {
        }

        try
        {
            _instanceMutex?.ReleaseMutex();
        }
        catch (Exception)
        {
        }

        _instanceMutex?.Dispose();
        Environment.Exit(0);
    }
}
