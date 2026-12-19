using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;
using Mochi.Core;
using Mochi.Core.Data;

namespace Mochi.App.Views;

public sealed partial class HomeView : UserControl
{
    private readonly AppServices _services;
    private readonly Action<string?> _onDaily;
    private readonly Action<string?> _onWork;
    private readonly Action _onSettings;

    public HomeView(AppServices services, Action<string?> onDaily, Action<string?> onWork, Action onSettings)
    {
        _services = services;
        _onDaily = onDaily;
        _onWork = onWork;
        _onSettings = onSettings;
        InitializeComponent();
        Loaded += (_, _) => Load();
    }

    private void Load()
    {
        SetupBar.IsOpen = _services.Providers.List().Count == 0;
        RecentsList.Items.Clear();
        var sessions = _services.Sessions.ListSessions().Take(8).ToList();
        EmptyRecents.Visibility = sessions.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var session in sessions)
        {
            var mode = session.Origin == SessionOrigin.Work ? "工作模式" : "日常模式";
            var time = DateTimeOffset.FromUnixTimeMilliseconds(session.UpdatedAt).ToLocalTime().ToString("MM-dd HH:mm");
            var panel = new StackPanel { Spacing = 2 };
            panel.Children.Add(new TextBlock { Text = session.Title, FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis });
            panel.Children.Add(new TextBlock { Text = $"{mode} · {time}", FontSize = 11, Opacity = 0.6 });
            RecentsList.Items.Add(new ListViewItem { Content = panel, Tag = session, HorizontalAlignment = HorizontalAlignment.Stretch });
        }
    }

    private void Daily_Click(object sender, RoutedEventArgs e) => _onDaily(null);

    private void Work_Click(object sender, RoutedEventArgs e) => _onWork(null);

    private void Settings_Click(object sender, RoutedEventArgs e) => _onSettings();

    private void Recents_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is ListViewItem { Tag: SessionRecord session })
        {
            if (session.Origin == SessionOrigin.Work)
            {
                _onWork(session.Id);
            }
            else
            {
                _onDaily(session.Id);
            }
        }
    }
}
