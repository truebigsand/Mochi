using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Mochi.App.Services;
using Mochi.App.Views;
using Windows.Graphics;

namespace Mochi.App;

public sealed partial class MainWindow : Window
{
    private readonly AppServices _services;
    private Action? _returnAction;

    public MainWindow(AppServices services)
    {
        _services = services;
        InitializeComponent();
        AppWindow.Title = "Mochi";
        AppWindow.Resize(new SizeInt32(1180, 780));
    }

    public void ShowInitialPage()
    {
        var lastPage = _services.Settings.Get<string?>("lastPage", null);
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

    public void ShowHome()
    {
        _services.Settings.Set("lastPage", "home");
        var view = new HomeView(_services, ShowDaily, ShowWork, ShowSettings);
        _returnAction = ShowHome;
        RootHost.Children.Clear();
        RootHost.Children.Add(view);
    }

    public void ShowDaily(string? sessionId = null)
    {
        _services.Settings.Set("lastPage", "daily");
        var view = new DailyView(_services, sessionId, ShowHome, () => ShowWork(), ShowSettings);
        _returnAction = () => ShowDaily();
        RootHost.Children.Clear();
        RootHost.Children.Add(view);
    }

    public void ShowWork(string? sessionId = null)
    {
        _services.Settings.Set("lastPage", "work");
        var view = new WorkView(_services, sessionId, ShowHome, ShowDaily, ShowSettings);
        _returnAction = () => ShowWork();
        RootHost.Children.Clear();
        RootHost.Children.Add(view);
    }

    public void ShowSettings()
    {
        var returnAction = _returnAction ?? ShowHome;
        var view = new SettingsView(_services, returnAction);
        RootHost.Children.Clear();
        RootHost.Children.Add(view);
    }
}