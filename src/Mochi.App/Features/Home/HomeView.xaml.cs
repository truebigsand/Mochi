using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;
using Mochi.Core;
using Mochi.Core.Agent;
using Mochi.Core.Data;

namespace Mochi.App.Features.Home;

public sealed partial class HomeView : UserControl
{
    private readonly AppServices _services;
    private readonly Action<string?> _onDaily;
    private readonly Action<string?> _onWork;
    private readonly Action _onSettings;
    private volatile bool _subscribed;

    public HomeView(AppServices services, Action<string?> onDaily, Action<string?> onWork, Action onSettings)
    {
        _services = services;
        _onDaily = onDaily;
        _onWork = onWork;
        _onSettings = onSettings;
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public void Refresh() => Load();

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_subscribed)
        {
            _services.Events.Published += OnSessionEvent;
            _subscribed = true;
        }

        Load();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_subscribed)
        {
            _services.Events.Published -= OnSessionEvent;
            _subscribed = false;
        }
    }

    private void OnSessionEvent(SessionEvent sessionEvent)
    {
        if (sessionEvent is SessionChangedEvent or SessionDeletedEvent or SessionResetEvent)
        {
            DispatcherQueue?.TryEnqueue(() =>
            {
                if (_subscribed)
                {
                    Load();
                }
            });
        }
    }

    private void Load()
    {
        SetupBar.IsOpen = _services.Providers.List().Count == 0;
        RecentsList.Items.Clear();
        var sessions = _services.Sessions.ListSessions().Take(8).ToList();
        EmptyRecents.Visibility = sessions.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        RecentsCard.Visibility = sessions.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        foreach (var session in sessions)
        {
            var mode = session.Origin switch
            {
                SessionOrigin.Work => "工作模式",
                SessionOrigin.Pet => "桌宠",
                _ => "日常模式",
            };
            var time = AppHelpers.FormatShortTime(session.UpdatedAt);
            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(new FontIcon
            {
                Glyph = session.Origin switch
                {
                    SessionOrigin.Work => "\uE943",
                    SessionOrigin.Pet => "\uE734",
                    _ => "\uE8BD",
                },
                FontSize = 14,
                Opacity = 0.72,
                VerticalAlignment = VerticalAlignment.Center,
            });
            var panel = new StackPanel { Spacing = 2 };
            panel.Children.Add(new TextBlock { Text = session.Title, FontSize = 13.5, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            panel.Children.Add(new TextBlock { Text = (session.Pinned ? "置顶 · " : "") + mode + " · " + time, FontSize = 11, Opacity = 0.55 });
            Grid.SetColumn(panel, 1);
            row.Children.Add(panel);
            var item = new ListViewItem { Content = row, Tag = session };
            ToolTipService.SetToolTip(item, session.Title);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(item, session.Title);
            if (session.Pinned)
            {
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(item, "已置顶");
            }

            RecentsList.Items.Add(item);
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
