using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Mochi.App.Controls;
using Mochi.App.Services;
using Mochi.Core;
using Mochi.Core.Agent;
using Mochi.Core.Data;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.System;
using Windows.UI.Core;

namespace Mochi.App.Views;

public sealed partial class DailyView : UserControl
{
    private readonly AppServices _services;
    private readonly Action _onHome;
    private readonly Action _onWork;
    private readonly Action _onSettings;
    private static readonly Dictionary<string, string> ComposerDrafts = new();
    private static readonly Dictionary<string, List<MessageReference>> ReferenceDrafts = new();
    private static readonly Dictionary<string, List<AttachmentInput>> AttachmentDrafts = new();
    private readonly string? _initialSessionId;
    private readonly Dictionary<string, MessageView> _messageViews = new();
    private readonly HashSet<string> _resolving = new();
    private List<ModelChoice> _modelChoices = [];
    private string? _currentSessionId;
    private bool _initialized;
    private bool _subscribed;
    private bool _busy;
    private bool _focusComposerOnIdle;
    private bool _suppressSelection;
    private bool _suppressModelChange;
    private string? _errorText;
    private FrameworkElement? _welcome;
    private bool _stickToBottom = true;
    private double _lastVerticalOffset;
    private Button? _settingsActionButton;
    private readonly List<MessageReference> _pendingReferences = [];
    private readonly List<AttachmentInput> _pendingAttachments = [];
    private bool _suppressInputChanged;
    private string _dataView = "";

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
        var savedTab = _initialSessionId is null ? _services.Settings.Get("dailyTab", "") : "";
        LoadProviders();
        InitializeContent();
        if (savedTab is "records" or "notes" or "todos")
        {
            ShowDataView(savedTab);
        }

        DispatcherQueue.TryEnqueue(() =>
        {
            if (_dataView == "")
            {
                InputBox.Focus(FocusState.Programmatic);
            }
        });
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
                var saved = _services.Settings.Get<string?>("lastDailySession", null);
                target = sessions.FirstOrDefault(session => session.Id == saved)?.Id ?? sessions[0].Id;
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

        SessionEmptyText.Text = query.Length == 0 ? "还没有会话。" : "没有找到匹配的会话。";
        SessionEmptyText.Visibility = SessionList.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _suppressSelection = false;
    }

    private static ListViewItem BuildSessionItem(SessionRecord session)
    {
        var title = new TextBlock
        {
            Text = session.Title,
            FontSize = 13.5,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var time = DateTimeOffset.FromUnixTimeMilliseconds(session.UpdatedAt).ToLocalTime().ToString("MM-dd HH:mm");
        var suffix = session.Origin switch
        {
            SessionOrigin.Pet => " · 来自桌宠",
            SessionOrigin.Work => " · 工作",
            _ => "",
        };
        var meta = new TextBlock { Text = (session.Pinned ? "置顶 · " : "") + time + suffix, FontSize = 11, Opacity = 0.55 };
        var panel = new StackPanel { Spacing = 2 };
        panel.Children.Add(title);
        panel.Children.Add(meta);
        var row = new Grid { ColumnSpacing = 10 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(new FontIcon
        {
            Glyph = session.Origin == SessionOrigin.Work ? "\uE943" : "\uE8BD",
            FontSize = 14,
            Opacity = 0.68,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 0, 0),
        });
        Grid.SetColumn(panel, 1);
        row.Children.Add(panel);
        var item = new ListViewItem { Tag = session.Id, Content = row, HorizontalAlignment = HorizontalAlignment.Stretch };
        ToolTipService.SetToolTip(item, session.Title);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(item, session.Title);
        if (session.Pinned)
        {
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(item, "已置顶");
        }

        return item;
    }

    private void SelectSession(string id)
    {
        _focusComposerOnIdle = false;
        ShowChatView();
        _currentSessionId = id;
        _services.Settings.Set("lastDailySession", id);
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

        SetTitle(session.Title);
        UpdatePinButton(session.Pinned);
        MessagesPanel.Children.Clear();
        _messageViews.Clear();
        _welcome = null;
        _stickToBottom = true;
        _lastVerticalOffset = 0;
        ScrollToBottomButton.Visibility = Visibility.Collapsed;
        RestorePendingDrafts(id);
        RebuildComposerChips();
        RestoreComposerDraft(id);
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
        var dark = ActualTheme == ElementTheme.Dark;
        var welcome = new StackPanel
        {
            Spacing = 10,
            Margin = new Thickness(0, 84, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            MaxWidth = 460,
        };
        welcome.Children.Add(new Border
        {
            Width = 56,
            Height = 56,
            CornerRadius = new CornerRadius(20),
            Background = MochiPalette.Accent(dark),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = new TextBlock
            {
                Text = "麻",
                FontSize = 24,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = MochiPalette.OnAccent(dark),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        });
        welcome.Children.Add(new TextBlock { Text = "今天想记点什么？", FontSize = 24, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) });
        welcome.Children.Add(new TextBlock { Text = "可以让我总结今天的记录、整理待办，或者直接问点什么。", FontSize = 13, Foreground = MochiPalette.SecondaryText(dark), HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center });
        _welcome = welcome;
        MessagesPanel.Children.Add(welcome);
    }

    private void AddMessageView(MessageRecord message)
    {
        var view = new MessageView(message, collapseTools: true, HandleApprovalAsync, onCardAnswer: HandleCardAnswerAsync, actions: new MessageViewActions(UndoMessageAsync, ForkMessageAsync, RegenerateMessageAsync));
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
                    SetTitle(changed.Session.Title);
                    UpdatePinButton(changed.Session.Pinned);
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
            case SessionResetEvent reset:
                if (reset.SessionId == _currentSessionId)
                {
                    _busy = false;
                    _errorText = null;
                    LoadChat(_currentSessionId);
                }

                break;        }
    }

    private void EnsureValidSelection()
    {
        if (SearchBox.Text.Length > 0)
        {
            SearchBox.Text = "";
        }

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
        StopButton.Visibility = _busy ? Visibility.Visible : Visibility.Collapsed;
        ModelPicker.IsEnabled = !_busy && _modelChoices.Count > 0;
        InputBox.IsEnabled = !_busy;
        AttachButton.IsEnabled = !_busy && _currentSessionId is not null;
        NewSessionButton.IsEnabled = !_busy;
        if (_errorText is not null)
        {
            NoticeBar.Severity = InfoBarSeverity.Error;
            NoticeBar.Title = "";
            NoticeBar.Message = _errorText;
            NoticeBar.ActionButton = null;
            NoticeBar.IsOpen = true;
        }
        else if (_modelChoices.Count == 0)
        {
            NoticeBar.Severity = InfoBarSeverity.Informational;
            NoticeBar.Title = "还没有模型配置";
            NoticeBar.Message = "打开设置添加模型后即可开始对话。";
            NoticeBar.ActionButton = SettingsActionButton();
            NoticeBar.IsOpen = true;
        }
        else
        {
            NoticeBar.ActionButton = null;
            NoticeBar.IsOpen = false;
        }

        if (_focusComposerOnIdle && !_busy)
        {
            _focusComposerOnIdle = false;
            if (InputBox.IsEnabled)
            {
                InputBox.Focus(FocusState.Programmatic);
            }
        }
    }

    private Button SettingsActionButton()
    {
        if (_settingsActionButton is not null)
        {
            return _settingsActionButton;
        }

        var button = new Button { Content = "打开设置", FontSize = 12 };
        if (Application.Current.Resources.TryGetValue("MochiSubtleButtonStyle", out var resource) && resource is Style style)
        {
            button.Style = style;
        }

        button.Click += (_, _) => _onSettings();
        _settingsActionButton = button;
        return button;
    }

    private void ShowError(string message)
    {
        _errorText = message;
        UpdateUi();
    }

    private void ScrollToBottom()
    {
        if (!_stickToBottom)
        {
            return;
        }

        DispatcherQueue.TryEnqueue(() =>
        {
            if (_stickToBottom)
            {
                MessagesScroll.ChangeView(null, MessagesScroll.ScrollableHeight, null, true);
            }
        });
    }

    private void MessagesScroll_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        var offset = MessagesScroll.VerticalOffset;
        var atBottom = MessagesScroll.ScrollableHeight - offset <= 24;
        var movedUp = offset < _lastVerticalOffset - 1;
        _lastVerticalOffset = offset;
        if (atBottom)
        {
            _stickToBottom = true;
            ScrollToBottomButton.Visibility = Visibility.Collapsed;
            return;
        }

        if (movedUp)
        {
            _stickToBottom = false;
        }

        if (_stickToBottom)
        {
            ScrollToBottom();
            ScrollToBottomButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            ScrollToBottomButton.Visibility = Visibility.Visible;
        }
    }

    private void ScrollToBottom_Click(object sender, RoutedEventArgs e)
    {
        _stickToBottom = true;
        ScrollToBottomButton.Visibility = Visibility.Collapsed;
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
        var references = _pendingReferences.ToList();
        var attachments = _pendingAttachments.ToList();
        _stickToBottom = true;
        InputBox.Text = "";
        _pendingReferences.Clear();
        _pendingAttachments.Clear();
        RebuildComposerChips();
        _errorText = null;
        UpdateUi();
        try
        {
            await _services.Runner.RunTurnAsync(sessionId, AgentMode.Daily, text, choice.Id, references, attachments);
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

    private async Task HandleCardAnswerAsync(MessageRecord record, MessageBlock block, string answerJson)
    {
        if (string.IsNullOrEmpty(block.RequestId) || _currentSessionId is null)
        {
            return;
        }

        await _services.Runner.AnswerCardAsync(_currentSessionId, block.RequestId, answerJson);
    }

    private bool CanEditConversation()
    {
        if (_currentSessionId is null)
        {
            return false;
        }

        if (_busy)
        {
            ShowError("当前回合仍在运行，请先停止。");
            return false;
        }

        return true;
    }

    private async Task UndoMessageAsync(MessageRecord message)
    {
        if (message.Role != MessageRole.User || !CanEditConversation() || _currentSessionId is null)
        {
            return;
        }

        var dialog = new ContentDialog
        {
            Title = "回到这里",
            Content = "这条消息及之后的消息和快照会被删除，这条消息的文本会放回输入框。",
            PrimaryButtonText = "撤销",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot,
        };
        DialogTheme.Apply(dialog);
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        try
        {
            var text = await _services.Runner.UndoToBeforeUserMessageAsync(_currentSessionId, message.Seq);
            InputBox.Text = text;
            InputBox.SelectionStart = text.Length;
            InputBox.Focus(FocusState.Programmatic);
        }
        catch (Exception exception)
        {
            ShowError(exception.Message);
        }
    }

    private async Task ForkMessageAsync(MessageRecord message)
    {
        if (_currentSessionId is null)
        {
            return;
        }

        if (_busy)
        {
            ShowError("当前回合仍在运行，请先停止。");
            return;
        }

        var scopeText = message.Role == MessageRole.Assistant ? "会复制到这条回复为止的对话。" : "会复制这条消息之前的对话。";
        var dialog = new ContentDialog
        {
            Title = "从这里分叉",
            Content = $"将新建一个会话：{scopeText}原会话不受影响。",
            PrimaryButtonText = "分叉",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot,
        };
        DialogTheme.Apply(dialog);
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        try
        {
            var fork = await _services.Runner.ForkFromMessageAsync(_currentSessionId, message.Seq);
            RefreshSessionList();
            SelectSession(fork.Id);
        }
        catch (Exception exception)
        {
            ShowError(exception.Message);
        }
    }

    private async Task RegenerateMessageAsync(MessageRecord message)
    {
        if (!CanEditConversation() || _currentSessionId is null)
        {
            return;
        }

        var userMessage = message;
        if (message.Role != MessageRole.User)
        {
            userMessage = _services.Sessions.GetMessages(_currentSessionId)
                .LastOrDefault(item => item.Role == MessageRole.User && item.Seq < message.Seq)!;
            if (userMessage is null)
            {
                ShowError("找不到要重新生成的用户消息。");
                return;
            }
        }

        var dialog = new ContentDialog
        {
            Title = "重新生成这一轮",
            Content = "这一轮及之后的对话会被删除，然后按原来的输入重新生成。",
            PrimaryButtonText = "重新生成",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot,
        };
        DialogTheme.Apply(dialog);
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        try
        {
            var profileId = (ModelPicker.SelectedItem as ModelChoice)?.Id;
            await _services.Runner.RegenerateFromUserMessageAsync(_currentSessionId, userMessage.Seq, AgentMode.Daily, profileId);
        }
        catch (Exception exception)
        {
            ShowError(exception.Message);
        }
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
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

        try
        {
            var picker = new FileSavePicker
            {
                SuggestedFileName = string.IsNullOrWhiteSpace(session.Title) ? "会话" : session.Title.Trim(),
            };
            picker.FileTypeChoices.Add("Markdown 文档", new List<string> { ".md" });
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!));
            var file = await picker.PickSaveFileAsync();
            if (file is null)
            {
                return;
            }

            var markdown = SessionExporter.ToMarkdown(session, _services.Sessions.GetMessages(session.Id));
            await FileIO.WriteTextAsync(file, markdown, UnicodeEncoding.Utf8);
            _errorText = null;
            UpdateUi();
            NoticeBar.Severity = InfoBarSeverity.Success;
            NoticeBar.Title = "";
            NoticeBar.Message = "已导出到 " + file.Path;
            NoticeBar.IsOpen = true;
        }
        catch (Exception exception)
        {
            ShowError(exception.Message);
        }
    }

    private async void Send_Click(object sender, RoutedEventArgs e) => await SendAsync();

    private async void Stop_Click(object sender, RoutedEventArgs e)
    {
        if (_currentSessionId is null)
        {
            return;
        }

        _focusComposerOnIdle = _busy;
        try
        {
            await _services.Runner.CancelTurnAsync(_currentSessionId);
            if (_focusComposerOnIdle && !_busy)
            {
                UpdateUi();
            }
        }
        catch (Exception exception)
        {
            _focusComposerOnIdle = false;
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
        var control = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(CoreVirtualKeyStates.Down);
        var ctrlEnterSends = _services.Settings.Get("sendKeyMode", "enter") == "ctrlenter";
        if (ctrlEnterSends)
        {
            if (shift || !control)
            {
                return;
            }
        }
        else if (shift || control)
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
        if (_busy)
        {
            return;
        }

        var session = _services.Sessions.CreateSession("新对话", SessionOrigin.Daily);
        if (SearchBox.Text.Length > 0)
        {
            SearchBox.Text = "";
        }

        RefreshSessionList();
        SelectSession(session.Id);
        InputBox.Focus(FocusState.Programmatic);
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

    private void SessionList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (_dataView != "")
        {
            ShowChatView();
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

    private void SyncPendingDrafts()
    {
        if (_currentSessionId is null)
        {
            return;
        }

        if (_pendingReferences.Count == 0)
        {
            ReferenceDrafts.Remove(_currentSessionId);
        }
        else
        {
            ReferenceDrafts[_currentSessionId] = _pendingReferences.ToList();
        }

        if (_pendingAttachments.Count == 0)
        {
            AttachmentDrafts.Remove(_currentSessionId);
        }
        else
        {
            AttachmentDrafts[_currentSessionId] = _pendingAttachments.ToList();
        }
    }

    private void RestorePendingDrafts(string id)
    {
        _pendingReferences.Clear();
        _pendingAttachments.Clear();
        if (ReferenceDrafts.TryGetValue(id, out var references))
        {
            _pendingReferences.AddRange(references);
        }

        if (AttachmentDrafts.TryGetValue(id, out var attachments))
        {
            _pendingAttachments.AddRange(attachments);
        }
    }

    private void SaveComposerDraft()
    {
        if (_currentSessionId is null)
        {
            return;
        }

        if (InputBox.Text.Length == 0)
        {
            ComposerDrafts.Remove(_currentSessionId);
        }
        else
        {
            ComposerDrafts[_currentSessionId] = InputBox.Text;
        }
    }

    private void RestoreComposerDraft(string id)
    {
        var text = ComposerDrafts.GetValueOrDefault(id) ?? "";
        _suppressInputChanged = true;
        try
        {
            InputBox.Text = text;
            InputBox.SelectionStart = text.Length;
        }
        finally
        {
            _suppressInputChanged = false;
        }
    }

    private void SetTitle(string title)
    {
        TitleText.Text = title;
        ToolTipService.SetToolTip(TitleText, title);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(TitleText, title);
    }

    private void Pin_Click(object sender, RoutedEventArgs e)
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

        var pinned = !session.Pinned;
        session.Pinned = pinned;
        _services.Sessions.UpdateSession(session);
        _services.Events.Publish(new SessionChangedEvent(session));
        UpdatePinButton(pinned);
        NoticeBar.Severity = InfoBarSeverity.Success;
        NoticeBar.Title = "";
        NoticeBar.Message = pinned ? "已置顶会话。" : "已取消置顶。";
        NoticeBar.IsOpen = true;
    }

    private void UpdatePinButton(bool pinned)
    {
        var label = pinned ? "取消置顶" : "置顶";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(PinButton, label);
        ToolTipService.SetToolTip(PinButton, label);
        PinIcon.Glyph = pinned ? "\uE77A" : "\uE718";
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
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(box, "会话标题");
        var dialog = new ContentDialog
        {
            Title = "重命名会话",
            Content = box,
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot,
        };
        dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(box.Text);
        box.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(box.Text);
        DialogTheme.Apply(dialog);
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
        SetTitle(title);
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
        DialogTheme.Apply(dialog);
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        var id = _currentSessionId;
        _services.Sessions.DeleteSession(id);
        _services.Events.Publish(new SessionDeletedEvent(id));
    }

    private void ChatNav_Click(object sender, RoutedEventArgs e)
    {
        ShowChatView();
        UpdateSidebarTabs();
    }

    private void RecordsNav_Click(object sender, RoutedEventArgs e)
    {
        ShowDataView("records");
        UpdateSidebarTabs();
    }

    private void NotesNav_Click(object sender, RoutedEventArgs e)
    {
        ShowDataView("notes");
        UpdateSidebarTabs();
    }

    private void TodosNav_Click(object sender, RoutedEventArgs e)
    {
        ShowDataView("todos");
        UpdateSidebarTabs();
    }

    private void ShowChatView()
    {
        _services.Settings.Set("dailyTab", "chat");
        _dataView = "";
        ChatArea.Visibility = Visibility.Visible;
        DataHost.Visibility = Visibility.Collapsed;
        DataHost.Content = null;
        UpdateSidebarTabs();
    }

    private void ShowDataView(string key)
    {
        if (_dataView == key)
        {
            UpdateSidebarTabs();
            return;
        }

        _dataView = key;
        _services.Settings.Set("dailyTab", key);
        ChatArea.Visibility = Visibility.Collapsed;
        DataHost.Visibility = Visibility.Visible;
        DataHost.Content = key switch
        {
            "records" => new RecordsView(_services),
            "notes" => new NotesView(_services),
            "todos" => new TodosView(_services),
            _ => null,
        };
        UpdateSidebarTabs();
    }

    private void UpdateSidebarTabs()
    {
        ChatTab.IsChecked = _dataView == "";
        RecordsTab.IsChecked = _dataView == "records";
        NotesTab.IsChecked = _dataView == "notes";
        TodosTab.IsChecked = _dataView == "todos";
    }

    private void RebuildComposerChips()
    {
        SyncPendingDrafts();
        ComposerChips.Children.Clear();
        var dark = ActualTheme == ElementTheme.Dark;
        foreach (var reference in _pendingReferences)
        {
            var current = reference;
            ComposerChips.Children.Add(BuildChip("引用：" + current.Title, () =>
            {
                _pendingReferences.Remove(current);
                RebuildComposerChips();
            }, dark));
        }

        foreach (var attachment in _pendingAttachments)
        {
            var current = attachment;
            ComposerChips.Children.Add(BuildChip("附件：" + current.FileName, () =>
            {
                _pendingAttachments.Remove(current);
                RebuildComposerChips();
            }, dark));
        }

        ComposerChipsHost.Visibility = ComposerChips.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static Border BuildChip(string text, Action onRemove, bool dark)
    {
        var label = new TextBlock
        {
            Text = text,
            FontSize = 11,
            MaxWidth = 200,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = MochiPalette.UserText(dark),
        };
        ToolTipService.SetToolTip(label, text);
        var remove = new Button
        {
            Content = "×",
            FontSize = 11,
            Padding = new Thickness(4, 0, 4, 0),
            MinWidth = 0,
            MinHeight = 0,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(remove, "移除" + text);
        ToolTipService.SetToolTip(remove, "移除");
        remove.Click += (_, _) => onRemove();
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        row.Children.Add(label);
        row.Children.Add(remove);
        return new Border
        {
            Background = MochiPalette.Card(dark),
            BorderBrush = MochiPalette.CardStroke(dark),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 2, 2, 2),
            Child = row,
        };
    }

    private void InputBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        SaveComposerDraft();
        if (_suppressInputChanged)
        {
            return;
        }

        var text = InputBox.Text;
        if (text == "/")
        {
            ShowSlashMenu();
        }
        else if (text.EndsWith('@') && (text.Length == 1 || char.IsWhiteSpace(text[^2])))
        {
            ShowReferenceMenu();
        }
    }

    private void ShowSlashMenu()
    {
        var flyout = new MenuFlyout();
        foreach (var command in _services.SlashCommands.List())
        {
            var item = new MenuFlyoutItem { Text = command.Name };
            ToolTipService.SetToolTip(item, command.Description);
            item.Click += (_, _) =>
            {
                _suppressInputChanged = true;
                InputBox.Text = command.Prompt;
                InputBox.SelectionStart = InputBox.Text.Length;
                _suppressInputChanged = false;
                InputBox.Focus(FocusState.Programmatic);
            };
            flyout.Items.Add(item);
        }

        if (flyout.Items.Count > 0)
        {
            flyout.ShowAt(InputBox);
        }
    }

    private void ShowReferenceMenu()
    {
        var flyout = new MenuFlyout();
        var added = 0;
        void AddItem(string label, string kind, string id, string title)
        {
            var item = new MenuFlyoutItem { Text = label };
            item.Click += (_, _) => SelectReference(new MessageReference(kind, id, title));
            flyout.Items.Add(item);
            added++;
        }

        var currentSession = _currentSessionId is null ? null : _services.Sessions.GetSession(_currentSessionId);
        var workspace = currentSession?.WorkspaceId is null ? null : _services.Workspaces.Get(currentSession.WorkspaceId);
        var workingRoot = workspace?.RootPath ?? _services.Settings.GetDefaultWorkingDirectory();
        if (Directory.Exists(workingRoot))
        {
            foreach (var file in EnumerateQuickFiles(workingRoot, 12))
            {
                var relative = Path.GetRelativePath(workingRoot, file);
                AddItem("文件｜" + relative, "file", relative, relative);
            }
        }

        foreach (var note in _services.Data.ListNotes().Take(6))
        {
            AddItem("笔记｜" + note.Title, "note", note.Id, note.Title);
        }

        foreach (var fragment in _services.Data.ListFragments().Take(6))
        {
            var snippet = fragment.Text.Replace("\n", " ").Trim();
            if (snippet.Length > 24)
            {
                snippet = snippet[..24] + "…";
            }

            AddItem("记录｜" + snippet, "fragment", fragment.Id, snippet);
        }

        foreach (var todo in _services.Data.ListTodos(TodoStatuses.Open).Take(6))
        {
            AddItem("待办｜" + todo.Title, "todo", todo.Id, todo.Title);
        }

        foreach (var session in _services.Sessions.ListSessions().Where(item => item.Id != _currentSessionId).Take(6))
        {
            AddItem("会话｜" + session.Title, "session", session.Id, session.Title);
        }

        if (added == 0)
        {
            flyout.Items.Add(new MenuFlyoutItem { Text = "没有可引用的内容", IsEnabled = false });
        }

        flyout.ShowAt(InputBox);
    }

    private static IEnumerable<string> EnumerateQuickFiles(string root, int max)
    {
        var result = new List<string>();
        var queue = new Queue<(string Path, int Depth)>();
        var skipped = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".git", "node_modules" };
        queue.Enqueue((root, 0));
        while (queue.Count > 0 && result.Count < max)
        {
            var (directory, depth) = queue.Dequeue();
            string[] files;
            string[] subdirectories;
            try
            {
                files = Directory.GetFiles(directory);
                subdirectories = Directory.GetDirectories(directory);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var file in files.OrderBy(item => item, StringComparer.OrdinalIgnoreCase))
            {
                if (result.Count >= max)
                {
                    break;
                }

                result.Add(file);
            }

            if (depth >= 3)
            {
                continue;
            }

            foreach (var subdirectory in subdirectories.OrderBy(item => item, StringComparer.OrdinalIgnoreCase))
            {
                if (!skipped.Contains(Path.GetFileName(subdirectory)))
                {
                    queue.Enqueue((subdirectory, depth + 1));
                }
            }
        }

        return result;
    }

    private void SelectReference(MessageReference reference)
    {
        if (!_pendingReferences.Any(item => item.Kind == reference.Kind && item.Id == reference.Id))
        {
            _pendingReferences.Add(reference);
        }

        _suppressInputChanged = true;
        if (InputBox.Text.EndsWith('@'))
        {
            InputBox.Text = InputBox.Text[..^1];
            InputBox.SelectionStart = InputBox.Text.Length;
        }

        _suppressInputChanged = false;
        RebuildComposerChips();
        InputBox.Focus(FocusState.Programmatic);
    }

    private async void Attach_Click(object sender, RoutedEventArgs e)
    {
        if (_currentSessionId is null)
        {
            return;
        }

        try
        {
            var picker = new FileOpenPicker { ViewMode = PickerViewMode.List };
            picker.FileTypeFilter.Add("*");
            var handle = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow!);
            WinRT.Interop.InitializeWithWindow.Initialize(picker, handle);
            var files = await picker.PickMultipleFilesAsync();
            foreach (var file in files)
            {
                await AddAttachmentFileAsync(file.Path);
            }
        }
        catch (Exception exception)
        {
            ShowError("选择附件失败：" + exception.Message);
        }
    }

    private async Task AddAttachmentFileAsync(string path)
    {
        if (_currentSessionId is null || string.IsNullOrEmpty(path))
        {
            return;
        }

        try
        {
            var attachment = await _services.Attachments.SaveFileAsync(_currentSessionId, path);
            _pendingAttachments.Add(attachment);
            RebuildComposerChips();
        }
        catch (Exception exception)
        {
            ShowError("添加附件失败：" + exception.Message);
        }
    }

    private async void InputBox_Paste(object sender, TextControlPasteEventArgs e)
    {
        try
        {
            var package = Clipboard.GetContent();
            var hasBitmap = package.Contains(StandardDataFormats.Bitmap);
            var hasFiles = package.Contains(StandardDataFormats.StorageItems);
            if ((!hasBitmap && !hasFiles) || _currentSessionId is null)
            {
                return;
            }

            e.Handled = true;
            if (hasBitmap)
            {
                var reference = await package.GetBitmapAsync();
                using var stream = await reference.OpenReadAsync();
                var length = (int)stream.Size;
                var bytes = new byte[length];
                using (var reader = new DataReader(stream.GetInputStreamAt(0)))
                {
                    await reader.LoadAsync((uint)length);
                    reader.ReadBytes(bytes);
                }

                var attachment = await _services.Attachments.SaveBytesAsync(_currentSessionId, "剪贴板图片.png", bytes, "image/png");
                _pendingAttachments.Add(attachment);
            }

            if (hasFiles)
            {
                var items = await package.GetStorageItemsAsync();
                foreach (var file in items.OfType<StorageFile>())
                {
                    await AddAttachmentFileAsync(file.Path);
                }
            }

            RebuildComposerChips();
        }
        catch (Exception exception)
        {
            ShowError("读取剪贴板失败：" + exception.Message);
        }
    }

    private void Composer_DragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems) || e.DataView.Contains(StandardDataFormats.Text))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
        }
    }

    private async void Composer_Drop(object sender, DragEventArgs e)
    {
        try
        {
            if (_currentSessionId is null)
            {
                return;
            }

            if (e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                var items = await e.DataView.GetStorageItemsAsync();
                foreach (var file in items.OfType<StorageFile>())
                {
                    await AddAttachmentFileAsync(file.Path);
                }
            }
            else if (e.DataView.Contains(StandardDataFormats.Text))
            {
                var dropped = await e.DataView.GetTextAsync();
                if (!string.IsNullOrEmpty(dropped))
                {
                    InputBox.Text = InputBox.Text.Length == 0 ? dropped : InputBox.Text + "\n" + dropped;
                    InputBox.SelectionStart = InputBox.Text.Length;
                }
            }
        }
        catch (Exception exception)
        {
            ShowError("拖入失败：" + exception.Message);
        }
    }

    private void Home_Click(object sender, RoutedEventArgs e) => _onHome();

    private void Work_Click(object sender, RoutedEventArgs e) => _onWork();

    private void Settings_Click(object sender, RoutedEventArgs e) => _onSettings();
}
