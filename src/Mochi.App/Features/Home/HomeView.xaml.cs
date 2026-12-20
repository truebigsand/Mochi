using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;
using Mochi.App.Theme;
using Mochi.Core;
using Mochi.Core.Agent;
using Mochi.Core.Data;
using FontWeights = Microsoft.UI.Text.FontWeights;

namespace Mochi.App.Features.Home;

public sealed partial class HomeView : UserControl
{
    private readonly AppServices _services;
    private readonly Action<string?> _onDaily;
    private readonly Action<string?> _onWork;
    private readonly Action _onSettings;
    private readonly Action<string>? _onOpenDailySection;
    private volatile bool _subscribed;

    public HomeView(
        AppServices services,
        Action<string?> onDaily,
        Action<string?> onWork,
        Action onSettings,
        Action<string>? onOpenDailySection = null)
    {
        _services = services;
        _onDaily = onDaily;
        _onWork = onWork;
        _onSettings = onSettings;
        _onOpenDailySection = onOpenDailySection;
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
            _services.Data.Changed += OnDataChanged;
            _subscribed = true;
        }

        Load();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_subscribed)
        {
            _services.Events.Published -= OnSessionEvent;
            _services.Data.Changed -= OnDataChanged;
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

    private void OnDataChanged(string kind)
    {
        DispatcherQueue?.TryEnqueue(() =>
        {
            if (_subscribed)
            {
                LoadStats();
            }
        });
    }

    private void Load()
    {
        var profiles = _services.Providers.List();
        SetupBar.IsOpen = profiles.Count == 0;
        var defaultId = _services.Settings.GetDefaultModelProfileId();
        var activeProfile = profiles.FirstOrDefault(p => p.Id == defaultId) ?? profiles.FirstOrDefault();
        if (activeProfile is null)
        {
            ActiveModelBadge.Visibility = Visibility.Collapsed;
        }
        else
        {
            ActiveModelBadge.Visibility = Visibility.Visible;
            ActiveModelText.Text = $"{activeProfile.Name} · {activeProfile.Model}";
            ToolTipService.SetToolTip(ActiveModelBadge, "当前默认模型：" + ActiveModelText.Text);
        }

        LoadStats();
        LoadRecents();
    }

    private void LoadStats()
    {
        var dark = ActualTheme == ElementTheme.Dark;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var openTodos = _services.Data.ListTodos(TodoStatuses.Open);
        var overdue = openTodos.Count(todo => todo.DueDate is long due && due < now);
        StatTodosCount.Text = openTodos.Count.ToString();
        StatOverdueCount.Text = overdue.ToString();
        StatOverdueCount.Foreground = overdue > 0
            ? MochiPalette.Error(dark)
            : (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["TextFillColorPrimaryBrush"];
        StatNotesCount.Text = _services.Data.ListNotes().Count.ToString();
        StatRecordsCount.Text = _services.Data.ListFragments().Count.ToString();
    }

    private void LoadRecents()
    {
        var dark = ActualTheme == ElementTheme.Dark;
        RecentsList.Items.Clear();
        var allSessions = _services.Sessions.ListSessions();
        var sessions = allSessions.Take(8).ToList();
        RecentsCountText.Text = allSessions.Count == 0 ? "" : $"共 {allSessions.Count} 个会话";
        EmptyRecents.Visibility = sessions.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        RecentsCard.Visibility = sessions.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        foreach (var session in sessions)
        {
            var (modeLabel, glyph, tone) = session.Origin switch
            {
                SessionOrigin.Work => ("工作", "\uE943", BadgeTone.Brand),
                SessionOrigin.Pet => ("桌宠", "\uE734", BadgeTone.Warning),
                _ => ("日常", "\uE8BD", BadgeTone.Neutral),
            };
            var time = AppHelpers.FormatShortTime(session.UpdatedAt);

            var row = new Grid { ColumnSpacing = 12 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var iconBox = new Border
            {
                Width = 32,
                Height = 32,
                CornerRadius = new CornerRadius(9),
                Background = MochiPalette.SubtleCard(dark),
                Child = new FontIcon
                {
                    Glyph = glyph,
                    FontSize = 14,
                    Opacity = 0.78,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            row.Children.Add(iconBox);

            var panel = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            panel.Children.Add(new TextBlock
            {
                Text = session.Title,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            var badges = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            if (session.Pinned)
            {
                badges.Children.Add(AppHelpers.BuildBadge("置顶", dark, BadgeTone.Brand));
            }

            badges.Children.Add(AppHelpers.BuildBadge(modeLabel, dark, tone));
            panel.Children.Add(badges);
            Grid.SetColumn(panel, 1);
            row.Children.Add(panel);

            var timeText = new TextBlock
            {
                Text = time,
                FontSize = 11.5,
                Opacity = 0.5,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(timeText, 2);
            row.Children.Add(timeText);

            var arrow = new FontIcon
            {
                Glyph = "\uE76C",
                FontSize = 11,
                Opacity = 0.35,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(arrow, 3);
            row.Children.Add(arrow);

            var item = new ListViewItem { Content = row, Tag = session };
            ToolTipService.SetToolTip(item, session.Title);
            AutomationProperties.SetName(item, session.Title);
            if (session.Pinned)
            {
                AutomationProperties.SetHelpText(item, "已置顶");
            }

            RecentsList.Items.Add(item);
        }
    }

    private void Daily_Click(object sender, RoutedEventArgs e) => _onDaily(null);

    private void Work_Click(object sender, RoutedEventArgs e) => _onWork(null);

    private void Settings_Click(object sender, RoutedEventArgs e) => _onSettings();

    private void OpenTodos_Click(object sender, RoutedEventArgs e) => _onOpenDailySection?.Invoke("todos");

    private void OpenNotes_Click(object sender, RoutedEventArgs e) => _onOpenDailySection?.Invoke("notes");

    private void OpenRecords_Click(object sender, RoutedEventArgs e) => _onOpenDailySection?.Invoke("records");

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
