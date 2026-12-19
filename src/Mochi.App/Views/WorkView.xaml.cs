using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;

namespace Mochi.App.Views;

public sealed partial class WorkView : UserControl
{
    private readonly Action _onHome;
    private readonly Action<string?> _onDaily;
    private readonly Action _onSettings;

    public WorkView(AppServices services, string? sessionId, Action onHome, Action<string?> onDaily, Action onSettings)
    {
        _onHome = onHome;
        _onDaily = onDaily;
        _onSettings = onSettings;
        InitializeComponent();
    }

    private void Home_Click(object sender, RoutedEventArgs e) => _onHome();

    private void Daily_Click(object sender, RoutedEventArgs e) => _onDaily(null);

    private void Settings_Click(object sender, RoutedEventArgs e) => _onSettings();
}
