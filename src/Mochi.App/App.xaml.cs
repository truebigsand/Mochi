using Microsoft.UI.Xaml;
using Mochi.App.Services;

namespace Mochi.App;

public partial class App : Application
{
    public static MainWindow? MainWindow { get; private set; }
    public static AppServices Services { get; private set; } = null!;

    public App()
    {
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Services = new AppServices();
        MainWindow = new MainWindow(Services);
        MainWindow.Activate();
        MainWindow.ShowInitialPage();
    }
}
