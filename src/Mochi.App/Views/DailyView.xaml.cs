using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Mochi.App.Controls;
using Mochi.App.Services;
using Mochi.Core;
using Mochi.Core.Agent;
using Mochi.Core.Data;
using Windows.System;
using Windows.UI.Core;

namespace Mochi.App.Views;

public sealed partial class DailyView : UserControl
{
    private readonly AppServices _services;
    private readonly Action _onHome;
    private readonly Action _onWork;
    private readonly Action _onSettings;
    private readonly string? _initialSessionId;
    private readonly Dictionary<string, MessageView> _messageViews = new();
    private readonly HashSet<string> _resolving = new();
    private List<ModelChoice> _modelChoices = [];
    private string? _currentSessionId;
    private bool _initialized;
    private bool _subscribed;
    private bool _busy;
    private bool _suppressSelection;
    private bool _suppressModelChange;
    private string? _errorText;
    private FrameworkElement? _welcome;

    private sealed class ModelChoice
    {
        public string Id { get; init; } = "";
        public string Label { get; init; } = "";
    }

    public DailyView(AppServices services, string? initialSessionId, Action onHome, Action onWork, Action onSettings)
    {
        _services = services;
        _initialSessionId = initialSessionId;
        _onHome = onHome;
        _onWork = onWork;
        _onSettings = onSettings;
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_subscribed)
        {
            _services.Events.Published += OnSessionEvent;
            _subscribed = true;
        }

        if (_initialized)
        {
            return;
        }

        _initialized = true;
        LoadProviders();
        InitializeContent();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (_subscribed)
        {
            _services.Events.Published -= OnSessionEvent;
            _subscribed = false;
        }
    }

    private void LoadProviders()
    {
        _modelChoices = _services.Providers.List()
            .Select(profile => new ModelChoice { Id = profile.Id, Label = profile.ToString() })
            .ToList();
        _suppressModelChange = true;
        ModelPicker.ItemsSource = _modelChoices;
        _suppressModelChange = false;
    }

    private void InitializeContent()
    {
        var sessions = _services.Sessions.ListSessions();
        var target = _initialSessionId;
        if (target is null || sessions.All(session => session.Id != target))
        {
            if (sessions.Count == 0)
            {
                var created = _services.Sessions.CreateSession("新对话", SessionOrigin.Daily);
                sessions = [created];
                target = created.Id;
            }
            else
            {
                target = sessions[0].Id;
            }
        }

        RefreshSessionList();
        SelectSession(target);
    }

    private void RefreshSessionList()
    {
        _suppressSelection = true;
        SessionList.Items.Clear();
        var query = SearchBox.Text.Trim();
        var sessions = query.Length == 0 ? _services.Sessions.ListSessions() : _services.Sessions.SearchSessions(query);
        ListViewItem? selected = null;
        foreach (var session in sessions)
        {
            var item = BuildSessionItem(session);
            SessionList.Items.Add(item);
            if (session.Id == _currentSessionId)
            {
                selected = item;
            }
        }

        if (selected is not null)
        {
            SessionList.SelectedItem = selected;
        }

        _suppressSelection = false;
    }

    private static ListViewItem BuildSessionItem(SessionRecord session)
    {
        var title = new TextBlock
        {
            Text = session.Title,
            FontSize = 14,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 210,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        var time = DateTimeOffset.FromUnixTimeMilliseconds(session.UpdatedAt).ToLocalTime().ToString("MM-dd HH:mm");
        var suffix = session.Origin switch
        {
            SessionOrigin.Pet => " · 来自桌宠",
            SessionOrigin.Work => " · 工作",
            _ => "",
        };
        var meta = new TextBlock { Text = time + suffix, FontSize = 11, Opacity = 0.6 };
        var panel = new StackPanel { Spacing = 2 };
        panel.Children.Add(title);
        panel.Children.Add(meta);
        return new ListViewItem { Tag = session.Id, Content = panel };
    }

    private void SelectSession(string id)
    {
        _currentSessionId = id;
        _suppressSelection = true;
        SessionList.SelectedItem = SessionList.Items
            .OfType<ListViewItem>()
            .FirstOrDefault(item => (string?)item.Tag == id);
        _suppressSelection = false;
        LoadChat(id);
    }

    private void LoadChat(string id)
    {
        var session = _services.Sessions.GetSession(id);
        if (session is null)
        {
            return;
        }

        TitleText.Text = session.Title;
        MessagesPanel.Children.Clear();
        _messageViews.Clear();
        _welcome = null;
        var messages = _services.Sessions.GetMessages(id);
        if (messages.Count == 0)
        {
            AddWelcome();
        }

        foreach (var message in messages)
        {
            AddMessageView(message);
        }

        UpdateModelSelection(session);
        _busy = messages.Count > 0 && messages[^1].Status is MessageStatus.Streaming or MessageStatus.WaitingApproval;
        _errorText = null;
        UpdateUi();
        ScrollToBottom();
    }

    private void AddWelcome()
    {
        var welcome = new StackPanel
        {
            Spacing = 8,
            Margin = new Thickness(0, 110, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        welcome.Children.Add(new TextBlock { Text = "今天想记点什么？", FontSize = 22, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center });
        welcome.Children.Add(new TextBlock { Text = "可以让我总结今天的记录、整理待办，或者直接问点什么。", FontSize = 13, Opacity = 0.65, HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        _welcome = welcome;
        MessagesPanel.Children.Add(welcome);
    }

    private void AddMessageView(MessageRecord message)
    {
        var view = new MessageView(message, collapseTools: true, HandleApprovalAsync);
        _messageViews[message.Id] = view;
        if (_welcome is not null)
        {
            MessagesPanel.Children.Remove(_welcome);
            _welcome = null;
        }

        MessagesPanel.Children.Add(view);
    }

    private void UpdateModelSelection(SessionRecord session)
    {
        var id = session.LastModelProfileId;
        if (id is null || _modelChoices.All(choice => choice.Id != id))
        {
            id = _services.Settings.GetDefaultModelProfileId();
        }

        if (id is null || _modelChoices.All(choice => choice.Id != id))
        {
            id = _modelChoices.FirstOrDefault()?.Id;
        }

        _suppressModelChange = true;
        ModelPicker.SelectedItem = _modelChoices.FirstOrDefault(choice => choice.Id == id);
        _suppressModelChange = false;
    }

    private void OnSessionEvent(SessionEvent sessionEvent)
    {
        if (!_subscribed)
        {
            return;
        }

        DispatcherQueue.TryEnqueue(() => HandleEvent(sessionEvent));
    }

    private void HandleEvent(SessionEvent sessionEvent)
    {
        if (!_subscribed)
        {
            return;
        }

        switch (sessionEvent)
        {
            case MessageUpsertedEvent message:
                ApplyMessage(message.Message);
                break;
            case SessionChangedEvent changed:
                RefreshSessionList();
                if (changed.Session.Id == _currentSessionId)
                {
                    TitleText.Text = changed.Session.Title;
                }

                break;
            case SessionDeletedEvent deleted:
                if (deleted.SessionId == _currentSessionId)
                {
                    _currentSessionId = null;
                    _busy = false;
                    EnsureValidSelection();
                }
                else
                {
                    RefreshSessionList();
                }

                break;
        }
    }

    private void EnsureValidSelection()
    {
        var sessions = _services.Sessions.ListSessions();
        if (sessions.Count == 0)
        {
            var created = _services.Sessions.CreateSession("新对话", SessionOrigin.Daily);
            sessions = [created];
        }

        RefreshSessionList();
        SelectSession(sessions[0].Id);
    }

    private void ApplyMessage(MessageRecord message)
    {
        if (message.SessionId != _currentSessionId)
        {
            return;
        }

        if (_messageViews.TryGetValue(message.Id, out var view))
        {
            view.Update(message);
        }
        else
        {
            AddMessageView(message);
        }

        _busy = message.Role == MessageRole.User || message.Status is MessageStatus.Streaming or MessageStatus.WaitingApproval;
        UpdateUi();
        ScrollToBottom();
    }

    private void UpdateUi()
    {
        SendButton.IsEnabled = !_busy && _currentSessionId is not null && _modelChoices.Count > 0;
        StopButton.IsEnabled = _busy;
        ModelPicker.IsEnabled = !_busy && _modelChoices.Count > 0;
        InputBox.IsEnabled = !_busy;
        if (_errorText is not null)
        {
            NoticeBar.Severity = InfoBarSeverity.Error;
            NoticeBar.Title = "";
            NoticeBar.Message = _errorText;
            NoticeBar.IsOpen = true;
        }
        else if (_modelChoices.Count == 0)
        {
            NoticeBar.Severity = InfoBarSeverity.Informational;
            NoticeBar.Title = "还没有模型配置";
            NoticeBar.Message = "打开设置添加模型后即可开始对话。";
            NoticeBar.IsOpen = true;
        }
        else
        {
            NoticeBar.IsOpen = false;
        }
    }

    private void ShowError(string message)
    {
        _errorText = message;
        UpdateUi();
    }

    private void ScrollToBottom()
    {
        DispatcherQueue.TryEnqueue(() => MessagesScroll.ChangeView(null, MessagesScroll.ScrollableHeight, null, true));
    }

    private async Task SendAsync()
    {
        if (_busy || _currentSessionId is null)
        {
            return;
        }

        var text = InputBox.Text.Trim();
        if (text.Length == 0)
        {
            return;
        }

        if (ModelPicker.SelectedItem is not ModelChoice choice)
        {
            _errorText = "请先在设置中添加并选择模型配置。";
            UpdateUi();
            return;
        }

        var sessionId = _currentSessionId;
        InputBox.Text = "";
        _errorText = null;
        UpdateUi();
        try
        {
            await _services.Runner.RunTurnAsync(sessionId, AgentMode.Daily, text, choice.Id);
        }
        catch (Exception exception)
        {
            ShowError(exception.Message);
        }
    }

    private async Task HandleApprovalAsync(MessageRecord record, MessageBlock block, ApprovalDecision decision, ApprovalScope scope)
    {
        var requestId = block.RequestId;
        if (string.IsNullOrEmpty(requestId) || _currentSessionId is null)
        {
            return;
        }

        if (!_resolving.Add(requestId))
        {
            return;
        }

        try
        {
            await _services.Runner.ResolveApprovalAsync(_currentSessionId, requestId, decision, scope);
        }
        catch (Exception exception)
        {
            ShowError(exception.Message);
            if (_currentSessionId is not null)
            {
                LoadChat(_currentSessionId);
            }
        }
        finally
        {
            _resolving.Remove(requestId);
        }
    }

    private async void Send_Click(object sender, RoutedEventArgs e) => await SendAsync();

    private async void Stop_Click(object sender, RoutedEventArgs e)
    {
        if (_currentSessionId is null)
        {
            return;
        }

        try
        {
            await _services.Runner.CancelTurnAsync(_currentSessionId);
        }
        catch (Exception exception)
        {
            ShowError(exception.Message);
        }
    }

    private void InputBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
        {
            return;
        }

        var shift = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down);
        if (shift)
        {
            return;
        }

        e.Handled = true;
        if (!_busy)
        {
            _ = SendAsync();
        }
    }

    private void NewSession_Click(object sender, RoutedEventArgs e)
    {
        var session = _services.Sessions.CreateSession("新对话", SessionOrigin.Daily);
        RefreshSessionList();
        SelectSession(session.Id);
    }

    private void SessionList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection)
        {
            return;
        }

        if (SessionList.SelectedItem is ListViewItem { Tag: string id } && id != _currentSessionId)
        {
            SelectSession(id);
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshSessionList();

    private void ModelPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressModelChange || _currentSessionId is null || ModelPicker.SelectedItem is not ModelChoice choice)
        {
            return;
        }

        var session = _services.Sessions.GetSession(_currentSessionId);
        if (session is null || session.LastModelProfileId == choice.Id)
        {
            return;
        }

        session.LastModelProfileId = choice.Id;
        _services.Sessions.UpdateSession(session);
    }

    private async void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (_currentSessionId is null)
        {
            return;
        }

        var session = _services.Sessions.GetSession(_currentSessionId);
        if (session is null)
        {
            return;
        }

        var box = new TextBox { Text = session.Title, PlaceholderText = "会话标题" };
        var dialog = new ContentDialog
        {
            Title = "重命名会话",
            Content = box,
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        var title = box.Text.Trim();
        if (title.Length == 0)
        {
            return;
        }

        session.Title = title;
        _services.Sessions.UpdateSession(session);
        TitleText.Text = title;
        _services.Events.Publish(new SessionChangedEvent(session));
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_currentSessionId is null)
        {
            return;
        }

        if (_busy)
        {
            ShowError("当前回合仍在运行，请先点击停止再删除会话。");
            return;
        }

        var session = _services.Sessions.GetSession(_currentSessionId);
        if (session is null)
        {
            return;
        }

        var dialog = new ContentDialog
        {
            Title = "删除会话",
            Content = $"确定删除「{session.Title}」吗？消息、审批记录和快照会一起删除。",
            PrimaryButtonText = "删除",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        var id = _currentSessionId;
        _services.Sessions.DeleteSession(id);
        _services.Events.Publish(new SessionDeletedEvent(id));
    }

    private void Home_Click(object sender, RoutedEventArgs e) => _onHome();

    private void Work_Click(object sender, RoutedEventArgs e) => _onWork();

    private void Settings_Click(object sender, RoutedEventArgs e) => _onSettings();
}