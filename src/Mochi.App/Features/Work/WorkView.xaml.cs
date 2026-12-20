using Microsoft.Agents.AI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Mochi.App.Features.Chat;
using Mochi.App.Services;
using Mochi.Core;
using Mochi.Core.Agent;
using Mochi.Core.Data;
using Windows.Storage.Pickers;

namespace Mochi.App.Features.Work;

public sealed partial class WorkView : UserControl
{
    private readonly AppServices _services;
    private readonly Action _goSettings;
    private readonly DispatcherQueueTimer? _searchTimer;
    private readonly Button _bindWorkspaceButton;
    private readonly Button _panelToggleButton;
    private readonly FontIcon _panelToggleIcon;
    private bool _rightPanelVisible = true;
    private double _rightPanelWidth = 340;
    private readonly Border _harnessBar;
    private readonly TextBlock _modeBadge;
    private readonly TextBlock _todoSummary;
    private readonly StackPanel _todoItemsPanel;

    private string? _initialSessionId;
    private string? _currentWorkspaceId;
    private bool _dailyModeList;
    private bool _suppressWorkspaceChange;
    private bool _suppressSelection;
    private bool _suppressSearchReload;
    private volatile bool _subscribed;

    public WorkView(AppServices services, string? initialSessionId, Action goHome, Action goDaily, Action goSettings)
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

        _bindWorkspaceButton = new Button
        {
            Content = "绑定当前工作区",
            Style = Application.Current.Resources.TryGetValue("MochiSubtleButtonStyle", out var style) ? style as Style : null,
            Visibility = Visibility.Collapsed,
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 12,
        };
        AutomationProperties.SetName(_bindWorkspaceButton, "绑定当前工作区");
        _bindWorkspaceButton.Click += BindWorkspace_Click;

        _modeBadge = new TextBlock
        {
            Text = "计划模式",
            FontSize = 11,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = Application.Current.Resources.TryGetValue("BrandTextBrush", out var bt) ? bt as Microsoft.UI.Xaml.Media.Brush : null,
        };
        _todoSummary = new TextBlock
        {
            Text = "暂无任务",
            FontSize = 11,
            Opacity = 0.55,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _todoItemsPanel = new StackPanel { Spacing = 2 };
        var topRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        topRow.Children.Add(new Border
        {
            Background = Application.Current.Resources.TryGetValue("BrandSoftBrush", out var bs) ? bs as Microsoft.UI.Xaml.Media.Brush : null,
            BorderBrush = Application.Current.Resources.TryGetValue("BrandBorderBrush", out var bb) ? bb as Microsoft.UI.Xaml.Media.Brush : null,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8, 2, 8, 2),
            Child = _modeBadge,
        });
        topRow.Children.Add(_todoSummary);
        var harnessStack = new StackPanel { Spacing = 5 };
        harnessStack.Children.Add(topRow);
        harnessStack.Children.Add(_todoItemsPanel);
        _harnessBar = new Border
        {
            Margin = new Thickness(24, 10, 24, 2),
            Padding = new Thickness(12, 7, 12, 7),
            CornerRadius = new CornerRadius(10),
            Background = Application.Current.Resources.TryGetValue("SubtleCardBrush", out var sb) ? sb as Microsoft.UI.Xaml.Media.Brush : null,
            BorderBrush = Application.Current.Resources.TryGetValue("HairlineBrush", out var hb) ? hb as Microsoft.UI.Xaml.Media.Brush : null,
            BorderThickness = new Thickness(1),
            Child = harnessStack,
        };

        _panelToggleIcon = new FontIcon { Glyph = "\uE89F", FontSize = 14 };
        _panelToggleButton = new Button
        {
            Content = _panelToggleIcon,
            Style = Application.Current.Resources.TryGetValue("CompactIconButtonStyle", out var iconStyle) ? iconStyle as Style : null,
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(_panelToggleButton, "折叠右侧面板");
        ToolTipService.SetToolTip(_panelToggleButton, "折叠右侧面板");
        _panelToggleButton.Click += (_, _) => SetRightPanelVisible(!_rightPanelVisible);

        var headerExtra = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        headerExtra.Children.Add(_bindWorkspaceButton);
        headerExtra.Children.Add(_panelToggleButton);

        Chat.Mode = AgentMode.Work;
        Chat.CollapseTools = false;
        Chat.CompactHints = true;
        Chat.WelcomeTitle = "工作台";
        Chat.WelcomeSubtitle = "在当前工作区读写文件、运行命令、使用 Git、MCP、技能与子代理。";
        Chat.QuickPrompts =
        [
            ("概览项目结构", "查看当前工作区目录结构与主要文件，简要说明项目组成。"),
            ("检查 Git 状态", "检查当前仓库的 Git 状态和最近 5 次提交。"),
            ("排查潜在问题", "阅读核心模块代码，列出可能存在的 bug 或可优化项。"),
        ];
        Chat.HeaderExtraContent = headerExtra;
        Chat.BannerContent = _harnessBar;
        Chat.GetWorkingRoot = () => CurrentWorkspace()?.RootPath ?? _services.Settings.GetDefaultWorkingDirectory();
        Chat.OpenSettingsRequested = _goSettings;
        Chat.BusyChanged = busy => NewSessionButton.IsEnabled = !busy && (_dailyModeList || _currentWorkspaceId is not null);
        Chat.SessionUpdated = OnCurrentSessionUpdated;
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

    public void DisposeBrowser() => BrowserView.Dispose();

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_subscribed)
        {
            _services.Events.Published += OnSessionEvent;
            _subscribed = true;
        }

        Chat.ReloadModels();
        Chat.RefreshComposerHints();
        RefreshWorkspaces();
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
            if (sessionEvent is HarnessStateChangedEvent harness && harness.SessionId == Chat.CurrentSessionId)
            {
                ApplyHarnessState(harness.Mode, harness.Todos);
            }
            else if (sessionEvent is SessionChangedEvent or SessionDeletedEvent)
            {
                RefreshSessionList();
            }
        });
    }

    private void InitializeContent()
    {
        var savedPanel = _initialSessionId is null ? _services.Settings.Get(SettingKeys.WorkPanel, "") : "";
        if (savedPanel == "browser")
        {
            ShowBrowserPanel();
        }
        else
        {
            ShowFilesPanel();
        }

        _dailyModeList = _initialSessionId is null && _services.Settings.Get(SettingKeys.WorkDailySessions, false);
        DailySessionsToggle.IsChecked = _dailyModeList;
        RefreshWorkspaces();
        FilesView.SetWorkspace(CurrentWorkspace()?.RootPath);

        var targetId = _initialSessionId;
        _initialSessionId = null;
        if (targetId is not null)
        {
            var session = _services.Sessions.GetSession(targetId);
            if (session is not null)
            {
                if (session.WorkspaceId is not null && session.WorkspaceId != _currentWorkspaceId)
                {
                    _currentWorkspaceId = session.WorkspaceId;
                    SyncWorkspacePicker();
                    FilesView.SetWorkspace(CurrentWorkspace()?.RootPath);
                }
                else if (session.Origin is SessionOrigin.Daily or SessionOrigin.Pet)
                {
                    _dailyModeList = true;
                    DailySessionsToggle.IsChecked = true;
                }
            }
        }

        RefreshSessionList();
        if (targetId is null || _services.Sessions.GetSession(targetId) is null)
        {
            var last = _services.Settings.Get<string?>(SettingKeys.LastWorkSession, null);
            targetId = last is not null && SessionList.Items.OfType<ListViewItem>().Any(item => item.Tag as string == last)
                ? last
                : FirstSessionId();
        }

        if (targetId is not null)
        {
            SelectSession(targetId, focusComposer: true);
        }
        else if (!_dailyModeList && _currentWorkspaceId is not null)
        {
            CreateSessionAndSelect();
        }
        else
        {
            ResetHarnessBar();
            Chat.ShowEmpty(
                _dailyModeList ? "没有日常会话" : "选择一个工作区",
                _dailyModeList ? "可以在日常模式发起会话，或点击「新对话」。" : "在左侧添加本地目录作为工作区后即可开始。");
        }
    }

    public void ActivateSession(string sessionId)
    {
        var session = _services.Sessions.GetSession(sessionId);
        if (session is null)
        {
            return;
        }

        ClearSearch();
        if (session.WorkspaceId is not null)
        {
            _dailyModeList = false;
            DailySessionsToggle.IsChecked = false;
            _services.Settings.Set(SettingKeys.WorkDailySessions, false);
            _currentWorkspaceId = session.WorkspaceId;
            _services.Settings.Set(SettingKeys.LastWorkspaceId, _currentWorkspaceId);
            SyncWorkspacePicker();
            FilesView.SetWorkspace(CurrentWorkspace()?.RootPath);
        }
        else if (session.Origin is SessionOrigin.Daily or SessionOrigin.Pet)
        {
            _dailyModeList = true;
            DailySessionsToggle.IsChecked = true;
            _services.Settings.Set(SettingKeys.WorkDailySessions, true);
        }

        RefreshSessionList();
        SelectSession(sessionId, focusComposer: true);
    }

    public void RefreshOnReturn()
    {
        Chat.ReloadModels();
        Chat.RefreshComposerHints();
        RefreshWorkspaces();
        RefreshSessionList();
    }

    private WorkspaceRecord? CurrentWorkspace()
        => _currentWorkspaceId is null ? null : _services.Workspaces.Get(_currentWorkspaceId);

    private void RefreshWorkspaces()
    {
        var list = _services.Workspaces.List();
        var saved = _services.Settings.Get<string?>(SettingKeys.LastWorkspaceId, null);
        if (_currentWorkspaceId is null || list.All(w => w.Id != _currentWorkspaceId))
        {
            _currentWorkspaceId = list.FirstOrDefault(w => w.Id == saved)?.Id ?? list.FirstOrDefault()?.Id;
        }

        _suppressWorkspaceChange = true;
        try
        {
            WorkspacePicker.ItemsSource = list;
            WorkspacePicker.SelectedItem = list.FirstOrDefault(w => w.Id == _currentWorkspaceId);
            ManageWorkspaceButton.IsEnabled = _currentWorkspaceId is not null;
        }
        finally
        {
            _suppressWorkspaceChange = false;
        }
    }

    private void SyncWorkspacePicker()
    {
        _suppressWorkspaceChange = true;
        try
        {
            if (WorkspacePicker.ItemsSource is List<WorkspaceRecord> list)
            {
                WorkspacePicker.SelectedItem = list.FirstOrDefault(w => w.Id == _currentWorkspaceId);
            }

            ManageWorkspaceButton.IsEnabled = _currentWorkspaceId is not null;
        }
        finally
        {
            _suppressWorkspaceChange = false;
        }
    }

    private void OnCurrentSessionUpdated(SessionRecord? session)
    {
        var canBind = session is not null && session.WorkspaceId is null && _currentWorkspaceId is not null;
        _bindWorkspaceButton.Visibility = canBind ? Visibility.Visible : Visibility.Collapsed;
        RefreshSessionList();
    }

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
        var all = query.Length == 0 ? _services.Sessions.ListSessions() : _services.Sessions.SearchSessions(query);
        List<SessionRecord> filtered;
        if (_dailyModeList)
        {
            filtered = all.Where(s => s.Origin is SessionOrigin.Daily or SessionOrigin.Pet).ToList();
        }
        else if (_currentWorkspaceId is not null)
        {
            filtered = all.Where(s => s.WorkspaceId == _currentWorkspaceId).ToList();
        }
        else
        {
            filtered = [];
        }

        _suppressSelection = true;
        try
        {
            SessionList.Items.Clear();
            ListViewItem? match = null;
            foreach (var session in filtered)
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

        if (filtered.Count == 0)
        {
            SessionEmptyText.Text = query.Length > 0
                ? "没有找到匹配的会话。"
                : (_dailyModeList ? "还没有日常会话。" : (_currentWorkspaceId is null ? "先添加或选择一个工作区。" : "还没有会话。"));
            SessionEmptyText.Visibility = Visibility.Visible;
        }
        else
        {
            SessionEmptyText.Visibility = Visibility.Collapsed;
        }

        NewSessionButton.IsEnabled = !Chat.IsBusy && (_dailyModeList || _currentWorkspaceId is not null);
    }

    private void SelectSession(string id, bool focusComposer = false)
    {
        _services.Settings.Set(SettingKeys.LastWorkSession, id);
        ResetHarnessBar();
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

        _ = LoadHarnessStateAsync(id);
    }

    private void ResetHarnessBar()
    {
        _modeBadge.Text = "计划模式";
        _todoSummary.Text = "暂无任务";
        _todoItemsPanel.Children.Clear();
    }

    private async Task LoadHarnessStateAsync(string sessionId)
    {
        try
        {
            var state = await _services.Runner.GetHarnessStateAsync(sessionId, AgentMode.Work);
            if (Chat.CurrentSessionId == sessionId)
            {
                ApplyHarnessState(state.Mode, state.Todos);
            }
        }
        catch (Exception)
        {
        }
    }

    private void ApplyHarnessState(string mode, IReadOnlyList<TodoItem> todos)
    {
        _modeBadge.Text = mode.Trim().ToLowerInvariant() switch
        {
            "plan" => "计划模式",
            "execute" or "execution" or "build" or "act" => "执行模式",
            _ => string.IsNullOrWhiteSpace(mode) ? "计划模式" : mode,
        };
        _todoItemsPanel.Children.Clear();
        if (todos.Count == 0)
        {
            _todoSummary.Text = "暂无任务";
            return;
        }

        var done = todos.Count(t => t.IsComplete);
        _todoSummary.Text = $"待办 {done}/{todos.Count}";
        foreach (var todo in todos.Take(6))
        {
            _todoItemsPanel.Children.Add(new TextBlock
            {
                Text = (todo.IsComplete ? "☑ " : "☐ ") + todo.Title + (string.IsNullOrWhiteSpace(todo.Description) ? "" : " — " + todo.Description),
                FontSize = 11,
                Opacity = todo.IsComplete ? 0.55 : 0.85,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
        }
    }

    private void CreateSessionAndSelect()
    {
        ClearSearch();
        SessionRecord session;
        if (_dailyModeList)
        {
            session = _services.Sessions.CreateSession("新对话", SessionOrigin.Daily);
        }
        else if (_currentWorkspaceId is not null)
        {
            _services.Settings.Set(SettingKeys.WorkDailySessions, false);
            session = _services.Sessions.CreateSession("新对话", SessionOrigin.Work, _currentWorkspaceId);
        }
        else
        {
            return;
        }

        _services.Events.Publish(new SessionChangedEvent(session));
        RefreshSessionList();
        SelectSession(session.Id, focusComposer: true);
    }

    private void EnsureValidSelection()
    {
        ClearSearch();
        RefreshSessionList();
        var first = FirstSessionId();
        if (first is not null)
        {
            SelectSession(first);
        }
        else if (!_dailyModeList && _currentWorkspaceId is not null)
        {
            CreateSessionAndSelect();
        }
        else
        {
            ResetHarnessBar();
            Chat.ShowEmpty(
                _dailyModeList ? "没有日常会话" : "选择一个工作区",
                _dailyModeList ? "点击「新对话」开始，或切换回工作区。" : "在左侧添加本地目录作为工作区后即可开始。");
        }
    }

    private void ActivateWorkspace(string workspaceId)
    {
        _currentWorkspaceId = workspaceId;
        _services.Settings.Set(SettingKeys.LastWorkspaceId, workspaceId);
        _dailyModeList = false;
        DailySessionsToggle.IsChecked = false;
        _services.Settings.Set(SettingKeys.WorkDailySessions, false);
        ClearSearch();
        FilesView.SetWorkspace(CurrentWorkspace()?.RootPath);
        RefreshSessionList();
        var first = FirstSessionId();
        if (first is not null)
        {
            SelectSession(first);
        }
        else
        {
            CreateSessionAndSelect();
        }
    }

    private async void AddWorkspace_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker();
        picker.FileTypeFilter.Add("*");
        if (!AppHelpers.InitPicker(picker))
        {
            return;
        }

        var folder = await picker.PickSingleFolderAsync();
        if (folder is null)
        {
            return;
        }

        var name = string.IsNullOrWhiteSpace(folder.Name) ? folder.Path : folder.Name;
        var ws = _services.Workspaces.Add(name, folder.Path);
        RefreshWorkspaces();
        ActivateWorkspace(ws.Id);
        SyncWorkspacePicker();
    }

    private async void ManageWorkspace_Click(object sender, RoutedEventArgs e)
    {
        var ws = CurrentWorkspace();
        if (ws is null)
        {
            return;
        }

        var flyout = new MenuFlyout();
        var rename = new MenuFlyoutItem { Text = "重命名工作区" };
        rename.Click += async (_, _) =>
        {
            var newName = await AppHelpers.ShowRenameDialogAsync(XamlRoot, "重命名工作区", "工作区名称", "工作区名称", ws.Name);
            if (string.IsNullOrWhiteSpace(newName))
            {
                return;
            }

            _services.Workspaces.Update(ws with { Name = newName });
            RefreshWorkspaces();
        };
        var openDir = new MenuFlyoutItem { Text = "在资源管理器中打开" };
        openDir.Click += (_, _) => AppHelpers.OpenFolderInExplorer(ws.RootPath);
        var remove = new MenuFlyoutItem { Text = "移除工作区" };
        remove.Click += async (_, _) =>
        {
            if (!await AppHelpers.ConfirmAsync(XamlRoot, "移除工作区", $"确定移除「{ws.Name}」？磁盘文件不会被删除，关联会话将解除绑定。", "移除", defaultButton: ContentDialogButton.Close))
            {
                return;
            }

            var affected = _services.Sessions.ListSessions().Where(s => s.WorkspaceId == ws.Id).ToList();
            _services.Workspaces.Delete(ws.Id);
            foreach (var session in affected)
            {
                session.WorkspaceId = null;
                _services.Events.Publish(new SessionChangedEvent(session));
            }

            _currentWorkspaceId = null;
            RefreshWorkspaces();
            FilesView.SetWorkspace(CurrentWorkspace()?.RootPath);
            EnsureValidSelection();
        };
        flyout.Items.Add(rename);
        flyout.Items.Add(openDir);
        flyout.Items.Add(remove);
        flyout.ShowAt(ManageWorkspaceButton);
    }

    private void WorkspacePicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressWorkspaceChange || WorkspacePicker.SelectedItem is not WorkspaceRecord ws)
        {
            return;
        }

        ActivateWorkspace(ws.Id);
    }

    private void DailySessions_Click(object sender, RoutedEventArgs e)
    {
        _dailyModeList = DailySessionsToggle.IsChecked == true;
        _services.Settings.Set(SettingKeys.WorkDailySessions, _dailyModeList);
        ClearSearch();
        RefreshSessionList();
        var first = FirstSessionId();
        if (first is not null)
        {
            SelectSession(first);
        }
        else
        {
            ResetHarnessBar();
            Chat.ShowEmpty(
                _dailyModeList ? "还没有日常会话" : (_currentWorkspaceId is null ? "选择一个工作区" : "还没有工作会话"),
                _dailyModeList ? "点击「新对话」创建一个日常会话。" : (_currentWorkspaceId is null ? "先添加或选择一个工作区。" : "点击「新对话」开始。"));
        }
    }

    private void BindWorkspace_Click(object sender, RoutedEventArgs e)
    {
        if (Chat.CurrentSessionId is null || _currentWorkspaceId is null)
        {
            return;
        }

        var session = _services.Sessions.GetSession(Chat.CurrentSessionId);
        if (session is null)
        {
            return;
        }

        session.WorkspaceId = _currentWorkspaceId;
        session.UpdatedAt = SessionStore.NowMs();
        _services.Sessions.UpdateSession(session);
        _bindWorkspaceButton.Visibility = Visibility.Collapsed;
        _services.Events.Publish(new SessionChangedEvent(session));
        Chat.ShowNotice("已绑定当前工作区。");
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

        SelectSession(id);
    }

    private void ShowFilesPanel()
    {
        FilesTab.IsChecked = true;
        BrowserTab.IsChecked = false;
        FilesView.Visibility = Visibility.Visible;
        BrowserView.Visibility = Visibility.Collapsed;
        _services.Settings.Set(SettingKeys.WorkPanel, "files");
    }

    private void ShowBrowserPanel()
    {
        FilesTab.IsChecked = false;
        BrowserTab.IsChecked = true;
        FilesView.Visibility = Visibility.Collapsed;
        BrowserView.Visibility = Visibility.Visible;
        _services.Settings.Set(SettingKeys.WorkPanel, "browser");
    }

    private void SetRightPanelVisible(bool visible)
    {
        _rightPanelVisible = visible;
        RightPanelBorder.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        RightSplitter.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        RightSplitterColumn.Width = visible ? new GridLength(6) : new GridLength(0);
        RightPanelColumn.Width = visible ? new GridLength(_rightPanelWidth) : new GridLength(0);
        _panelToggleIcon.Glyph = visible ? "\uE89F" : "\uE8A0";
        var label = visible ? "折叠右侧面板" : "展开右侧面板";
        AutomationProperties.SetName(_panelToggleButton, label);
        ToolTipService.SetToolTip(_panelToggleButton, label);
    }

    private void RightSplitter_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (!_rightPanelVisible)
        {
            return;
        }

        _rightPanelWidth = Math.Clamp(_rightPanelWidth - e.HorizontalChange, 280, 560);
        RightPanelColumn.Width = new GridLength(_rightPanelWidth);
    }

    private void RightSplitter_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        _rightPanelWidth = 340;
        if (_rightPanelVisible)
        {
            RightPanelColumn.Width = new GridLength(_rightPanelWidth);
        }
    }

    private void FilesTab_Click(object sender, RoutedEventArgs e) => ShowFilesPanel();
    private void BrowserTab_Click(object sender, RoutedEventArgs e) => ShowBrowserPanel();
}
