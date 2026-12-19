using System.Runtime.InteropServices;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Mochi.App.Services;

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

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _instanceMutex = new Mutex(true, "Local\\Mochi.SingleInstance", out var createdNew);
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
            _instanceMutex.Dispose();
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
        if (Services.Settings.Get("petVisible", true))
        {
            _petWindow.ShowPet(persist: false);
        }

        _trayHost = new TrayHost(OnTrayLeftClick, OnGlobalHotkey, OnTrayMenu);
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
        if (_exiting)
        {
            return;
        }

        args.Cancel = true;
        sender.Hide();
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
            Services.Mcp.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(2));
        }
        catch (Exception)
        {
        }

        try
        {
            Services.Telemetry?.Dispose();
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