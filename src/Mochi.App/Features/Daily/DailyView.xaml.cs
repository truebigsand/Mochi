using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Features.Chat;
using Mochi.App.Services;
using Mochi.Core;
using Mochi.Core.Agent;
using Mochi.Core.Data;

namespace Mochi.App.Features.Daily;

public sealed partial class DailyView : UserControl
{
    private readonly AppServices _services;
    private readonly Action _goSettings;
    private readonly DispatcherQueueTimer? _searchTimer;
    private string? _initialSessionId;
    private bool _suppressSelection;
    private bool _suppressSearchReload;
    private volatile bool _subscribed;
    private RecordsView? _recordsView;
    private NotesView? _notesView;
    private TodosView? _todosView;

    public DailyView(AppServices services, string? initialSessionId, Action goHome, Action goWork, Action goSettings)
    {
        _services = services;
        _initialSessionId = initialSessionId;
        _goSettings = goSettings;
        InitializeComponent();

        _searchTimer = DispatcherQueue?.CreateTimer();
        if (_searchTimer is not null)
        {
            _searchTimer.Interval = TimeSpan.FromMilliseconds(150);
            _searchTimer.IsRepeating = false;
            _searchTimer.Tick += (_, _) => RefreshSessionList();
        }

        Chat.Mode = AgentMode.Daily;
        Chat.CollapseTools = true;
        Chat.CompactHints = false;
        Chat.WelcomeTitle = "有什么可以帮你？";
        Chat.WelcomeSubtitle = "随手记想法、整理笔记与待办，或输入 / 选择常用指令。";
        Chat.QuickPrompts =
        [
            ("总结今天的记录", "帮我总结今天的碎片记录，并提取值得跟进的要点。"),
            ("整理待办清单", "查看我当前的待办事项，按优先级建议今天先做什么。"),
            ("写一篇周复盘", "根据最近的笔记、待办与记录，帮我整理一份简短的周复盘草稿。"),
        ];
        Chat.GetWorkingRoot = () => _services.Settings.GetDefaultWorkingDirectory();
        Chat.OpenSettingsRequested = _goSettings;
        Chat.BusyChanged = busy => NewSessionButton.IsEnabled = !busy;
        Chat.SessionUpdated = _ => RefreshSessionList();
        Chat.SessionDeleted = _ => EnsureValidSelection();
        Chat.SessionForked = id =>
        {
            RefreshSessionList();
            SelectSession(id);
        };
        Chat.Attach(_services);

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        InitializeContent();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_subscribed)
        {
            _services.Events.Published += OnSessionEvent;
            _subscribed = true;
        }

        Chat.ReloadModels();
        Chat.RefreshComposerHints();
        RefreshSessionList();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _searchTimer?.Stop();
        if (_subscribed)
        {
            _services.Events.Published -= OnSessionEvent;
            _subscribed = false;
        }
    }

    private void OnSessionEvent(SessionEvent sessionEvent)
    {
        DispatcherQueue?.TryEnqueue(() =>
        {
            if (!_subscribed)
            {
                return;
            }

            Chat.HandleSessionEvent(sessionEvent);
            if (sessionEvent is SessionChangedEvent or SessionDeletedEvent)
            {
                RefreshSessionList();
            }
        });
    }

    private void InitializeContent()
    {
        var savedTab = _initialSessionId is null ? _services.Settings.Get(SettingKeys.DailyTab, "") : "";
        RefreshSessionList();
        var targetId = _initialSessionId;
        _initialSessionId = null;
        if (targetId is null || _services.Sessions.GetSession(targetId) is null)
        {
            var last = _services.Settings.Get<string?>(SettingKeys.LastDailySession, null);
            targetId = last is not null && _services.Sessions.GetSession(last) is not null ? last : FirstSessionId();
        }

        if (targetId is null)
        {
            CreateSessionAndSelect();
        }
        else
        {
            SelectSession(targetId, focusComposer: savedTab is "" or "chat");
        }

        if (savedTab is "records" or "notes" or "todos")
        {
            OpenSection(savedTab);
        }
        else
        {
            ShowChatView();
        }
    }

    public void ActivateSession(string sessionId)
    {
        ShowChatView();
        ClearSearch();
        RefreshSessionList();
        SelectSession(sessionId, focusComposer: true);
    }

    public void RefreshOnReturn()
    {
        Chat.ReloadModels();
        Chat.RefreshComposerHints();
        RefreshSessionList();
    }

    public void OpenSection(string section, string? noteId = null)
    {
        switch (section)
        {
            case "records":
                _recordsView ??= new RecordsView(_services);
                ShowDataView(_recordsView, "records");
                break;
            case "notes":
                _notesView ??= new NotesView(_services);
                ShowDataView(_notesView, "notes");
                if (!string.IsNullOrEmpty(noteId))
                {
                    _notesView.SelectNote(noteId);
                }

                break;
            case "todos":
                _todosView ??= new TodosView(_services);
                ShowDataView(_todosView, "todos");
                break;
            default:
                ShowChatView();
                break;
        }
    }

    private void ShowChatView()
    {
        DataHost.Visibility = Visibility.Collapsed;
        Chat.Visibility = Visibility.Visible;
        ChatTab.IsChecked = true;
        RecordsTab.IsChecked = false;
        NotesTab.IsChecked = false;
        TodosTab.IsChecked = false;
        _services.Settings.Set(SettingKeys.DailyTab, "chat");
    }

    private void ShowDataView(UIElement view, string key)
    {
        Chat.Visibility = Visibility.Collapsed;
        DataHost.Content = view;
        DataHost.Visibility = Visibility.Visible;
        ChatTab.IsChecked = false;
        RecordsTab.IsChecked = key == "records";
        NotesTab.IsChecked = key == "notes";
        TodosTab.IsChecked = key == "todos";
        _services.Settings.Set(SettingKeys.DailyTab, key);
    }

    private void ChatNav_Click(object sender, RoutedEventArgs e) => ShowChatView();
    private void RecordsNav_Click(object sender, RoutedEventArgs e) => OpenSection("records");
    private void NotesNav_Click(object sender, RoutedEventArgs e) => OpenSection("notes");
    private void TodosNav_Click(object sender, RoutedEventArgs e) => OpenSection("todos");

    private void ClearSearch()
    {
        if (SearchBox.Text.Length == 0)
        {
            return;
        }

        _suppressSearchReload = true;
        SearchBox.Text = "";
        _suppressSearchReload = false;
    }

    private string? FirstSessionId()
        => (SessionList.Items.FirstOrDefault() as ListViewItem)?.Tag as string;

    private void RefreshSessionList()
    {
        var query = SearchBox.Text.Trim();
        var selectedId = Chat.CurrentSessionId;
        var list = (query.Length == 0 ? _services.Sessions.ListSessions() : _services.Sessions.SearchSessions(query))
            .Where(s => s.Origin is SessionOrigin.Daily or SessionOrigin.Pet)
            .ToList();

        _suppressSelection = true;
        try
        {
            SessionList.Items.Clear();
            ListViewItem? match = null;
            foreach (var session in list)
            {
                var item = ChatHelpers.BuildSessionItem(session);
                SessionList.Items.Add(item);
                if (session.Id == selectedId)
                {
                    match = item;
                }
            }

            SessionList.SelectedItem = match;
        }
        finally
        {
            _suppressSelection = false;
        }

        SessionEmptyText.Text = query.Length > 0 ? "没有找到匹配的会话。" : "还没有会话。";
        SessionEmptyText.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SelectSession(string id, bool focusComposer = false)
    {
        _services.Settings.Set(SettingKeys.LastDailySession, id);
        Chat.LoadSession(id, focusComposer);
        _suppressSelection = true;
        try
        {
            SessionList.SelectedItem = SessionList.Items.OfType<ListViewItem>().FirstOrDefault(item => item.Tag as string == id);
        }
        finally
        {
            _suppressSelection = false;
        }
    }

    private void CreateSessionAndSelect()
    {
        ClearSearch();
        var session = _services.Sessions.CreateSession("新对话", SessionOrigin.Daily);
        _services.Events.Publish(new SessionChangedEvent(session));
        RefreshSessionList();
        ShowChatView();
        SelectSession(session.Id, focusComposer: true);
    }

    private void EnsureValidSelection()
    {
        ClearSearch();
        RefreshSessionList();
        var first = FirstSessionId();
        if (first is null)
        {
            CreateSessionAndSelect();
        }
        else
        {
            SelectSession(first);
        }
    }

    private void NewSession_Click(object sender, RoutedEventArgs e)
    {
        if (Chat.IsBusy)
        {
            return;
        }

        CreateSessionAndSelect();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressSearchReload)
        {
            return;
        }

        if (_searchTimer is null)
        {
            RefreshSessionList();
        }
        else
        {
            _searchTimer.Stop();
            _searchTimer.Start();
        }
    }

    private void SessionList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection || SessionList.SelectedItem is not ListViewItem { Tag: string id })
        {
            return;
        }

        ShowChatView();
        SelectSession(id);
    }

    private void SessionList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (DataHost.Visibility == Visibility.Visible)
        {
            ShowChatView();
        }
    }
}
