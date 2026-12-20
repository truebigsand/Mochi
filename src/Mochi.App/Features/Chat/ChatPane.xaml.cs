using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Mochi.App.Services;
using Mochi.Core;
using Mochi.Core.Agent;
using Mochi.Core.Data;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Windows.System;

namespace Mochi.App.Features.Chat;

public sealed partial class ChatPane : UserControl
{
    private const double BottomStickThreshold = 24;
    private const int MaxQuickFiles = 12;
    private const int MaxQuickScanEntries = 2000;
    private const long MaxClipboardImageBytes = 20 * 1024 * 1024;
    private static readonly HashSet<string> QuickSkipDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", "node_modules", "bin", "obj", ".vs", "packages",
    };

    private readonly Dictionary<string, MessageView> _views = new();
    private readonly List<MessageReference> _pendingReferences = [];
    private readonly List<AttachmentInput> _pendingAttachments = [];
    private readonly List<ModelChoice> _models = [];

    private AppServices? _services;
    private string? _currentSessionId;
    private string? _selectedProfileId;
    private string? _lastError;
    private string? _lastNotice;
    private bool _busy;
    private bool _sending;
    private bool _suppressModelChange;
    private bool _suppressInputChanged;
    private bool _focusComposerOnIdle;
    private bool _stickToBottom = true;
    private double _lastVerticalOffset;
    private int _refMenuVersion;
    private UIElement? _welcome;
    private bool _emptyMode;

    public ChatPane()
    {
        InitializeComponent();
        MessagesPanel.SizeChanged += (_, _) =>
        {
            if (_stickToBottom && !_emptyMode)
            {
                ScrollToBottom();
            }
        };
    }

    public AgentMode Mode { get; set; } = AgentMode.Daily;
    public bool CollapseTools { get; set; } = true;
    public bool CompactHints { get; set; }
    public string WelcomeTitle { get; set; } = "新对话";
    public string WelcomeSubtitle { get; set; } = "直接提问，或输入 / 选择常用指令。";
    public IReadOnlyList<(string Label, string Prompt)>? QuickPrompts { get; set; }
    public Func<string?>? GetWorkingRoot { get; set; }
    public Action? OpenSettingsRequested { get; set; }
    public Action<bool>? BusyChanged { get; set; }
    public Action<SessionRecord?>? SessionUpdated { get; set; }
    public Action<string>? SessionDeleted { get; set; }
    public Action<string>? SessionForked { get; set; }

    public string? CurrentSessionId => _currentSessionId;
    public bool IsBusy => _busy || _sending;

    public UIElement? HeaderExtraContent
    {
        get => HeaderExtraHost.Content as UIElement;
        set => HeaderExtraHost.Content = value;
    }

    public UIElement? BannerContent
    {
        get => BannerHost.Content as UIElement;
        set => BannerHost.Content = value;
    }

    public void Attach(AppServices services)
    {
        _services = services;
        SubtitleText.Text = Mode == AgentMode.Work ? "工作会话 · 文件、命令与工具调用" : "日常会话 · 随手记录与对话";
        AutomationProperties.SetName(InputBox, Mode == AgentMode.Work ? "输入任务或问题" : "输入消息");
        ModelPicker.MinWidth = Mode == AgentMode.Work ? 150 : 176;
        HeaderGrid.Margin = Mode == AgentMode.Work ? new Thickness(24, 13, 18, 11) : new Thickness(24, 14, 20, 12);
        RefreshComposerHints();
        ReloadModels();
    }

    public void RefreshComposerHints()
    {
        if (_services is null)
        {
            return;
        }

        var (placeholder, tooltip) = ChatHelpers.GetComposerHints(_services.Settings, CompactHints);
        InputBox.PlaceholderText = placeholder;
        ToolTipService.SetToolTip(InputBox, tooltip);
    }

    public void ReloadModels()
    {
        if (_services is null)
        {
            return;
        }

        _suppressModelChange = true;
        try
        {
            _models.Clear();
            ModelPicker.Items.Clear();
            var defaultId = _services.Settings.GetDefaultModelProfileId();
            var profiles = _services.Providers.List();
            var targetId = _selectedProfileId ?? defaultId;
            if (targetId is null || profiles.All(p => p.Id != targetId))
            {
                targetId = profiles.FirstOrDefault(p => p.Id == defaultId)?.Id ?? profiles.FirstOrDefault()?.Id;
                _selectedProfileId = targetId;
            }

            var selectedIndex = -1;
            for (var i = 0; i < profiles.Count; i++)
            {
                var p = profiles[i];
                var choice = new ModelChoice(p.Id, p.Id == defaultId ? $"★ {p.Name}" : p.Name);
                _models.Add(choice);
                ModelPicker.Items.Add(choice);
                if (p.Id == targetId)
                {
                    selectedIndex = i;
                }
            }

            ModelPicker.SelectedIndex = selectedIndex;
        }
        finally
        {
            _suppressModelChange = false;
        }

        UpdateNotice();
    }

    public void LoadSession(string? sessionId, bool focusComposer = false)
    {
        if (_services is null)
        {
            return;
        }

        if (_currentSessionId is not null && _currentSessionId != sessionId)
        {
            SaveComposerDraft();
        }

        _emptyMode = false;
        _focusComposerOnIdle = false;
        _lastError = null;
        _lastNotice = null;
        _currentSessionId = sessionId;
        MessagesPanel.Children.Clear();
        _views.Clear();
        _welcome = null;
        _stickToBottom = true;
        _lastVerticalOffset = 0;
        ScrollToBottomButton.Visibility = Visibility.Collapsed;

        var session = sessionId is null ? null : _services.Sessions.GetSession(sessionId);
        if (session is null)
        {
            _currentSessionId = null;
            _busy = false;
            ShowEmpty(WelcomeTitle, WelcomeSubtitle);
            UpdateUi();
            return;
        }

        SetTitle(session.Title);
        UpdatePinButton(session.Pinned);
        _selectedProfileId = session.LastModelProfileId ?? _services.Settings.GetDefaultModelProfileId();
        ReloadModels();
        RestoreComposerDraft(session.Id);
        RestorePendingDrafts(session.Id);

        var messages = _services.Sessions.GetMessages(session.Id);
        if (messages.Count == 0)
        {
            AddWelcome(WelcomeTitle, WelcomeSubtitle);
            _busy = false;
        }
        else
        {
            foreach (var message in messages)
            {
                AddMessageView(message);
            }

            _busy = messages[^1].Status == MessageStatus.Streaming;
            ScrollToBottom();
        }

        SessionUpdated?.Invoke(session);
        UpdateUi();
        if (focusComposer)
        {
            InputBox.Focus(FocusState.Programmatic);
        }
    }

    public void ShowEmpty(string title, string subtitle)
    {
        _emptyMode = true;
        _currentSessionId = null;
        _busy = false;
        _lastError = null;
        _lastNotice = null;
        SetTitle(title);
        UpdatePinButton(false);
        MessagesPanel.Children.Clear();
        _views.Clear();
        _welcome = null;
        _pendingReferences.Clear();
        _pendingAttachments.Clear();
        RebuildComposerChips();
        _suppressInputChanged = true;
        InputBox.Text = "";
        _suppressInputChanged = false;
        AddWelcome(title, subtitle);
        SessionUpdated?.Invoke(null);
        UpdateUi();
    }

    public void FocusComposer() => InputBox.Focus(FocusState.Programmatic);

    public void HandleSessionEvent(SessionEvent sessionEvent)
    {
        if (_services is null)
        {
            return;
        }

        switch (sessionEvent)
        {
            case MessageUpsertedEvent upserted when upserted.SessionId == _currentSessionId:
                ApplyMessage(upserted.Message);
                break;
            case SessionChangedEvent changed when changed.SessionId == _currentSessionId:
                SetTitle(changed.Session.Title);
                UpdatePinButton(changed.Session.Pinned);
                SessionUpdated?.Invoke(changed.Session);
                break;
            case SessionResetEvent reset when reset.SessionId == _currentSessionId:
                LoadSession(_currentSessionId);
                break;
            case SessionDeletedEvent deleted:
                ChatDrafts.Clear(deleted.SessionId);
                if (deleted.SessionId == _currentSessionId)
                {
                    _currentSessionId = null;
                    _busy = false;
                    UpdateUi();
                }

                break;
        }
    }

    public void ShowNotice(string message, InfoBarSeverity severity = InfoBarSeverity.Informational)
    {
        _lastNotice = message;
        NoticeBar.ActionButton = null;
        NoticeBar.ShowMessage(message, severity);
    }

    private void ApplyMessage(MessageRecord message)
    {
        if (_welcome is not null)
        {
            MessagesPanel.Children.Remove(_welcome);
            _welcome = null;
        }

        if (_views.TryGetValue(message.Id, out var view))
        {
            view.Update(message);
        }
        else
        {
            AddMessageView(message);
        }

        var isLatest = _services is null || _services.Sessions.GetMessages(message.SessionId).LastOrDefault()?.Id == message.Id;
        if (isLatest)
        {
            _busy = message.Status == MessageStatus.Streaming;
        }

        if (_stickToBottom)
        {
            ScrollToBottom();
        }

        UpdateUi();
    }

    private void AddMessageView(MessageRecord message)
    {
        var actions = new MessageViewActions(UndoMessageAsync, ForkMessageAsync, RegenerateMessageAsync);
        var view = new MessageView(message, CollapseTools, HandleApprovalAsync, hideTools: false, onCardAnswer: HandleCardAnswerAsync, actions: actions);
        _views[message.Id] = view;
        MessagesPanel.Children.Add(view);
    }

    private void AddWelcome(string title, string subtitle)
    {
        var stack = new StackPanel { Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 560 };
        var mark = new Border
        {
            Width = 48,
            Height = 48,
            CornerRadius = new CornerRadius(16),
            Background = Application.Current.Resources.TryGetValue("BrandMarkBrush", out var bm) ? bm as Microsoft.UI.Xaml.Media.Brush : null,
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = new TextBlock
            {
                Text = "麻",
                FontSize = 22,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = Application.Current.Resources.TryGetValue("BrandMarkTextBrush", out var bt) ? bt as Microsoft.UI.Xaml.Media.Brush : null,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        stack.Children.Add(mark);
        stack.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 20,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
        });
        stack.Children.Add(new TextBlock
        {
            Text = subtitle,
            FontSize = 13,
            Opacity = 0.62,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            LineHeight = 20,
        });

        if (QuickPrompts is { Count: > 0 } && _currentSessionId is not null)
        {
            var chipStyle = Application.Current.Resources.TryGetValue("GhostChipButtonStyle", out var cs) ? cs as Style : null;
            var chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
            foreach (var (label, prompt) in QuickPrompts)
            {
                var chip = new Button { Content = label, Style = chipStyle };
                AutomationProperties.SetName(chip, label);
                chip.Click += (_, _) =>
                {
                    if (IsBusy)
                    {
                        return;
                    }

                    InputBox.Text = prompt;
                    InputBox.SelectionStart = prompt.Length;
                    InputBox.Focus(FocusState.Programmatic);
                };
                chips.Children.Add(chip);
            }

            stack.Children.Add(chips);
        }

        var border = new Border { Margin = new Thickness(0, 56, 0, 0), Child = stack };
        _welcome = border;
        MessagesPanel.Children.Add(border);
    }

    private void SetTitle(string title)
    {
        TitleText.Text = title;
        ToolTipService.SetToolTip(TitleText, title);
        AutomationProperties.SetHelpText(TitleText, title);
    }

    private void UpdatePinButton(bool pinned)
    {
        var label = pinned ? "取消置顶" : "置顶";
        AutomationProperties.SetName(PinButton, label);
        ToolTipService.SetToolTip(PinButton, label);
        PinIcon.Glyph = pinned ? "\uE77A" : "\uE718";
    }

    private void UpdateUi()
    {
        var hasSession = _currentSessionId is not null;
        var busy = IsBusy;
        SendButton.IsEnabled = hasSession && !busy;
        AttachButton.IsEnabled = hasSession && !busy;
        StopButton.IsEnabled = hasSession && busy;
        StopButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        PinButton.IsEnabled = hasSession;
        RenameButton.IsEnabled = hasSession;
        ExportButton.IsEnabled = hasSession;
        DeleteButton.IsEnabled = hasSession && !busy;

        if (!busy && _focusComposerOnIdle)
        {
            _focusComposerOnIdle = false;
            InputBox.Focus(FocusState.Programmatic);
        }

        UpdateNotice();
        BusyChanged?.Invoke(busy);
    }

    private void UpdateNotice()
    {
        if (_services is null)
        {
            return;
        }

        if (!string.IsNullOrEmpty(_lastError))
        {
            NoticeBar.ActionButton = null;
            NoticeBar.ShowMessage(_lastError, InfoBarSeverity.Error);
            return;
        }

        if (_models.Count == 0)
        {
            var button = new Button
            {
                Content = "打开设置",
                Style = Application.Current.Resources.TryGetValue("MochiSubtleButtonStyle", out var style) ? style as Style : null,
            };
            button.Click += (_, _) => OpenSettingsRequested?.Invoke();
            NoticeBar.Severity = InfoBarSeverity.Informational;
            NoticeBar.Title = "还没有模型配置";
            NoticeBar.Message = "在设置中添加至少一个模型配置后即可开始对话。";
            NoticeBar.ActionButton = button;
            NoticeBar.IsOpen = true;
            return;
        }

        if (!string.IsNullOrEmpty(_lastNotice))
        {
            NoticeBar.ActionButton = null;
            NoticeBar.ShowMessage(_lastNotice, InfoBarSeverity.Informational);
            return;
        }

        NoticeBar.ActionButton = null;
        NoticeBar.IsOpen = false;
    }

    private void ScrollToBottom()
    {
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (MessagesScroll.ScrollableHeight > 0)
            {
                MessagesScroll.ChangeView(null, MessagesScroll.ScrollableHeight, null, disableAnimation: true);
                _lastVerticalOffset = MessagesScroll.ScrollableHeight;
            }
        });
    }

    private void MessagesScroll_ViewChanged(object sender, ScrollViewerViewChangedEventArgs e)
    {
        var offset = MessagesScroll.VerticalOffset;
        var distanceFromBottom = MessagesScroll.ScrollableHeight - offset;
        if (distanceFromBottom <= BottomStickThreshold)
        {
            _stickToBottom = true;
            ScrollToBottomButton.Visibility = Visibility.Collapsed;
        }
        else if (offset < _lastVerticalOffset - 1)
        {
            _stickToBottom = false;
            ScrollToBottomButton.Visibility = Visibility.Visible;
        }

        _lastVerticalOffset = offset;
    }

    private void ScrollToBottom_Click(object sender, RoutedEventArgs e)
    {
        _stickToBottom = true;
        ScrollToBottomButton.Visibility = Visibility.Collapsed;
        ScrollToBottom();
    }

    private void ModelPicker_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressModelChange || _services is null)
        {
            return;
        }

        if (ModelPicker.SelectedItem is ModelChoice choice)
        {
            _selectedProfileId = choice.Id;
            if (_currentSessionId is not null && _services.Sessions.GetSession(_currentSessionId) is { } session)
            {
                session.LastModelProfileId = choice.Id;
                _services.Sessions.UpdateSession(session);
            }
        }
    }

    private async void Send_Click(object sender, RoutedEventArgs e) => await SendAsync();

    private async Task SendAsync()
    {
        if (_services is null || _currentSessionId is null || IsBusy)
        {
            return;
        }

        var sessionId = _currentSessionId;
        var text = InputBox.Text.Trim();
        var references = _pendingReferences.ToList();
        var attachments = _pendingAttachments.ToList();
        if (text.Length == 0 && references.Count == 0 && attachments.Count == 0)
        {
            return;
        }

        _lastError = null;
        _lastNotice = null;
        _sending = true;
        _stickToBottom = true;
        ScrollToBottomButton.Visibility = Visibility.Collapsed;

        var savedText = InputBox.Text;
        _suppressInputChanged = true;
        InputBox.Text = "";
        _suppressInputChanged = false;
        _pendingReferences.Clear();
        _pendingAttachments.Clear();
        ChatDrafts.Clear(sessionId);
        RebuildComposerChips();
        UpdateUi();

        try
        {
            await _services.Runner.RunTurnAsync(sessionId, Mode, text, _selectedProfileId, references, attachments);
        }
        catch (Exception exception)
        {
            if (_currentSessionId == sessionId)
            {
                // 发送失败时恢复未发出的输入、引用与附件，避免丢失草稿。
                if (string.IsNullOrEmpty(InputBox.Text) && _pendingReferences.Count == 0 && _pendingAttachments.Count == 0)
                {
                    _suppressInputChanged = true;
                    InputBox.Text = savedText;
                    _suppressInputChanged = false;
                    _pendingReferences.AddRange(references);
                    _pendingAttachments.AddRange(attachments);
                    SaveComposerDraft();
                    SyncPendingDrafts(sessionId);
                    RebuildComposerChips();
                }

                _lastError = exception.Message;
            }
        }
        finally
        {
            _sending = false;
            UpdateUi();
        }
    }

    private async void Stop_Click(object sender, RoutedEventArgs e)
    {
        if (_services is null || _currentSessionId is null)
        {
            return;
        }

        _focusComposerOnIdle = true;
        try
        {
            await _services.Runner.CancelTurnAsync(_currentSessionId);
        }
        catch (Exception exception)
        {
            _lastError = exception.Message;
            UpdateNotice();
        }
    }

    private async Task HandleApprovalAsync(MessageRecord message, MessageBlock block, ApprovalDecision decision, ApprovalScope scope)
    {
        if (_services is null || string.IsNullOrEmpty(block.RequestId))
        {
            return;
        }

        var sessionId = message.SessionId;
        _lastError = null;
        _lastNotice = null;
        try
        {
            await _services.Runner.ResolveApprovalAsync(sessionId, block.RequestId, decision, scope);
        }
        catch (Exception exception)
        {
            if (_currentSessionId == sessionId)
            {
                _lastError = exception.Message;
                UpdateNotice();
            }

            throw;
        }
    }

    private async Task HandleCardAnswerAsync(MessageRecord message, MessageBlock block, string answerJson)
    {
        if (_services is null || string.IsNullOrEmpty(block.RequestId))
        {
            throw new InvalidOperationException("卡片标识缺失。");
        }

        await _services.Runner.AnswerCardAsync(message.SessionId, block.RequestId, answerJson);
    }

    private bool CanEditConversation()
    {
        if (_services is null || _currentSessionId is null || IsBusy)
        {
            return false;
        }

        if (_services.Approvals.GetPendingForSession(_currentSessionId).Count > 0)
        {
            _lastError = "请先处理待审批操作。";
            UpdateNotice();
            return false;
        }

        return true;
    }

    private async Task UndoMessageAsync(MessageRecord message)
    {
        if (_services is null || !CanEditConversation())
        {
            return;
        }

        var sessionId = message.SessionId;
        if (!await AppHelpers.ConfirmAsync(XamlRoot, "回到这里", "将删除这条消息及之后的所有消息和轮次快照，并将原文本放回输入框。", "撤销", defaultButton: ContentDialogButton.Close))
        {
            return;
        }

        try
        {
            var hasExtras = message.Blocks.Any(b => b.Kind is BlockKind.Reference or BlockKind.Attachment);
            var text = await _services.Runner.UndoToBeforeUserMessageAsync(sessionId, message.Seq);
            if (_currentSessionId == sessionId)
            {
                _suppressInputChanged = true;
                InputBox.Text = text;
                InputBox.SelectionStart = text.Length;
                _suppressInputChanged = false;
                SaveComposerDraft();
                InputBox.Focus(FocusState.Programmatic);
                if (hasExtras)
                {
                    ShowNotice("已撤销该轮。原消息中的引用或附件未放回输入框。");
                }
            }
        }
        catch (Exception exception)
        {
            if (_currentSessionId == sessionId)
            {
                _lastError = exception.Message;
                UpdateNotice();
            }
        }
    }

    private async Task RegenerateMessageAsync(MessageRecord message)
    {
        if (_services is null || !CanEditConversation())
        {
            return;
        }

        var sessionId = message.SessionId;
        var targetSeq = message.Role == MessageRole.User
            ? message.Seq
            : _services.Sessions.GetMessages(sessionId)
                .Where(m => m.Role == MessageRole.User && m.Seq < message.Seq)
                .Select(m => m.Seq)
                .DefaultIfEmpty(0)
                .Max();
        if (targetSeq <= 0)
        {
            return;
        }

        if (!await AppHelpers.ConfirmAsync(XamlRoot, "重新生成这一轮", "将截断到该用户消息并重新请求模型生成。", "重新生成", defaultButton: ContentDialogButton.Primary))
        {
            return;
        }

        _lastError = null;
        _lastNotice = null;
        _sending = true;
        UpdateUi();
        try
        {
            await _services.Runner.RegenerateFromUserMessageAsync(sessionId, targetSeq, Mode, _selectedProfileId);
        }
        catch (Exception exception)
        {
            if (_currentSessionId == sessionId)
            {
                _lastError = exception.Message;
                UpdateNotice();
            }
        }
        finally
        {
            _sending = false;
            UpdateUi();
        }
    }

    private async Task ForkMessageAsync(MessageRecord message)
    {
        if (_services is null || !CanEditConversation())
        {
            return;
        }

        var sessionId = message.SessionId;
        if (!await AppHelpers.ConfirmAsync(XamlRoot, "从这里分叉", "将创建一条新会话并复制截至此处的消息与快照。", "分叉", defaultButton: ContentDialogButton.Primary))
        {
            return;
        }

        try
        {
            var fork = await _services.Runner.ForkFromMessageAsync(sessionId, message.Seq);
            SessionForked?.Invoke(fork.Id);
        }
        catch (Exception exception)
        {
            if (_currentSessionId == sessionId)
            {
                _lastError = exception.Message;
                UpdateNotice();
            }
        }
    }

    private void Pin_Click(object sender, RoutedEventArgs e)
    {
        if (_services is null || _currentSessionId is null)
        {
            return;
        }

        var session = _services.Sessions.GetSession(_currentSessionId);
        if (session is null)
        {
            return;
        }

        session.Pinned = !session.Pinned;
        _services.Sessions.UpdateSession(session);
        UpdatePinButton(session.Pinned);
        _services.Events.Publish(new SessionChangedEvent(session));
        _lastError = null;
        ShowNotice(session.Pinned ? "已置顶会话。" : "已取消置顶。");
    }

    private async void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (_services is null || _currentSessionId is null)
        {
            return;
        }

        var session = _services.Sessions.GetSession(_currentSessionId);
        if (session is null)
        {
            return;
        }

        var newTitle = await AppHelpers.ShowRenameDialogAsync(XamlRoot, "重命名会话", "会话标题", "会话标题", session.Title);
        if (string.IsNullOrWhiteSpace(newTitle))
        {
            return;
        }

        session.Title = newTitle;
        session.UpdatedAt = SessionStore.NowMs();
        _services.Sessions.UpdateSession(session);
        SetTitle(newTitle);
        _services.Events.Publish(new SessionChangedEvent(session));
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (_services is null || _currentSessionId is null)
        {
            return;
        }

        try
        {
            var (exported, fileName, error) = await ChatHelpers.ExportSessionAsync(_services.Sessions, _currentSessionId, XamlRoot);
            if (error is not null)
            {
                _lastError = error;
                UpdateNotice();
            }
            else if (exported)
            {
                _lastError = null;
                ShowNotice($"已导出到 {fileName}。");
            }
        }
        catch (Exception exception)
        {
            _lastError = "导出失败：" + exception.Message;
            UpdateNotice();
        }
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_services is null || _currentSessionId is null || IsBusy)
        {
            return;
        }

        var sessionId = _currentSessionId;
        var session = _services.Sessions.GetSession(sessionId);
        if (session is null)
        {
            return;
        }

        if (!await AppHelpers.ConfirmAsync(XamlRoot, "删除会话", $"确定删除「{session.Title}」？会话消息与附件将被清除。", "删除", defaultButton: ContentDialogButton.Close))
        {
            return;
        }

        ChatDrafts.Clear(sessionId);
        _services.Sessions.DeleteSession(sessionId, _services.DataRoot);
        _services.Runner.ForgetSession(sessionId);
        _services.Events.Publish(new SessionDeletedEvent(sessionId));
        SessionDeleted?.Invoke(sessionId);
    }

    private void InputBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_services is null || e.Key != VirtualKey.Enter)
        {
            return;
        }

        if (ChatHelpers.IsEnterToSendPressed(_services.Settings, e.Key, out var insertNewline))
        {
            e.Handled = true;
            _ = SendAsync();
        }
        else if (insertNewline)
        {
            var pos = InputBox.SelectionStart;
            var len = InputBox.SelectionLength;
            var text = InputBox.Text;
            var updated = text.Remove(pos, len).Insert(pos, "\r");
            _suppressInputChanged = true;
            InputBox.Text = updated;
            InputBox.SelectionStart = pos + 1;
            _suppressInputChanged = false;
            SaveComposerDraft();
            e.Handled = true;
        }
    }

    private void InputBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressInputChanged || _services is null || _currentSessionId is null)
        {
            return;
        }

        SaveComposerDraft();
        var text = InputBox.Text;
        if (text == "/")
        {
            ShowSlashMenu();
        }
        else if (text.EndsWith('@') && (text.Length == 1 || char.IsWhiteSpace(text[^2])))
        {
            _ = ShowReferenceMenuAsync();
        }
    }

    private void SaveComposerDraft()
    {
        if (_currentSessionId is not null)
        {
            ChatDrafts.SetText(_currentSessionId, InputBox.Text);
        }
    }

    private void RestoreComposerDraft(string sessionId)
    {
        _suppressInputChanged = true;
        InputBox.Text = ChatDrafts.GetText(sessionId);
        InputBox.SelectionStart = InputBox.Text.Length;
        _suppressInputChanged = false;
    }

    private void SyncPendingDrafts(string sessionId)
        => ChatDrafts.SetPending(sessionId, _pendingReferences, _pendingAttachments);

    private void RestorePendingDrafts(string sessionId)
    {
        _pendingReferences.Clear();
        _pendingAttachments.Clear();
        _pendingReferences.AddRange(ChatDrafts.GetReferences(sessionId));
        _pendingAttachments.AddRange(ChatDrafts.GetAttachments(sessionId));
        RebuildComposerChips();
    }

    private void RebuildComposerChips()
    {
        ComposerChips.Children.Clear();
        foreach (var reference in _pendingReferences.ToList())
        {
            var label = $"@{reference.Title}";
            ComposerChips.Children.Add(BuildChip(label, $"移除引用：{reference.Title}", () =>
            {
                _pendingReferences.Remove(reference);
                if (_currentSessionId is not null)
                {
                    SyncPendingDrafts(_currentSessionId);
                }

                RebuildComposerChips();
            }));
        }

        foreach (var attachment in _pendingAttachments.ToList())
        {
            ComposerChips.Children.Add(BuildChip(attachment.FileName, $"移除附件：{attachment.FileName}", () =>
            {
                _pendingAttachments.Remove(attachment);
                if (_currentSessionId is not null)
                {
                    SyncPendingDrafts(_currentSessionId);
                }

                RebuildComposerChips();
            }));
        }

        ComposerChipsHost.Visibility = ComposerChips.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static Border BuildChip(string label, string removeName, Action onRemove)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        var text = new TextBlock
        {
            Text = label,
            FontSize = 11.5,
            MaxWidth = 180,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var remove = new Button
        {
            Content = "×",
            FontSize = 12,
            Padding = new Thickness(4, 0, 4, 0),
            MinWidth = 0,
            MinHeight = 0,
            Height = 20,
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(remove, removeName);
        ToolTipService.SetToolTip(remove, "移除");
        remove.Click += (_, _) => onRemove();
        row.Children.Add(text);
        row.Children.Add(remove);
        var border = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(8, 3, 4, 3),
            Background = Application.Current.Resources.TryGetValue("BrandSoftBrush", out var bg) ? bg as Microsoft.UI.Xaml.Media.Brush : null,
            Child = row,
        };
        ToolTipService.SetToolTip(border, label);
        return border;
    }

    private void ShowSlashMenu()
    {
        if (_services is null)
        {
            return;
        }

        var commands = _services.SlashCommands.List();
        if (commands.Count == 0)
        {
            return;
        }

        var flyout = new MenuFlyout();
        foreach (var cmd in commands)
        {
            var item = new MenuFlyoutItem { Text = $"{cmd.Name} — {cmd.Description}" };
            item.Click += (_, _) =>
            {
                _suppressInputChanged = true;
                InputBox.Text = cmd.Prompt;
                InputBox.SelectionStart = InputBox.Text.Length;
                _suppressInputChanged = false;
                SaveComposerDraft();
                InputBox.Focus(FocusState.Programmatic);
            };
            flyout.Items.Add(item);
        }

        flyout.ShowAt(InputBox);
    }

    private async Task ShowReferenceMenuAsync()
    {
        if (_services is null)
        {
            return;
        }

        var version = Interlocked.Increment(ref _refMenuVersion);
        var services = _services;
        var currentSessionId = _currentSessionId;
        var root = GetWorkingRoot?.Invoke() ?? services.Settings.GetDefaultWorkingDirectory();

        var (notes, todos, fragments, sessions, files) = await Task.Run(() =>
        {
            var n = services.Data.ListNotes().Take(6).ToList();
            var t = services.Data.ListTodos(TodoStatuses.Open).Take(6).ToList();
            var f = services.Data.ListFragments().Take(6).ToList();
            var s = services.Sessions.ListSessions().Where(item => item.Id != currentSessionId).Take(6).ToList();
            var fl = EnumerateQuickFiles(root);
            return (n, t, f, s, fl);
        });

        if (version != _refMenuVersion || _currentSessionId != currentSessionId)
        {
            return;
        }

        var flyout = new MenuFlyout();
        void AddItem(string label, MessageReference reference)
        {
            var item = new MenuFlyoutItem { Text = label };
            item.Click += (_, _) => SelectReference(reference);
            flyout.Items.Add(item);
        }

        foreach (var note in notes)
        {
            var title = string.IsNullOrWhiteSpace(note.Title) ? "未命名笔记" : note.Title;
            AddItem($"笔记：{title}", new MessageReference("note", note.Id, title));
        }

        foreach (var todo in todos)
        {
            AddItem($"待办：{todo.Title}", new MessageReference("todo", todo.Id, todo.Title));
        }

        foreach (var fragment in fragments)
        {
            var label = AppHelpers.TruncateSnippet(fragment.Text, 24);
            AddItem($"碎片：{label}", new MessageReference("fragment", fragment.Id, label));
        }

        foreach (var session in sessions)
        {
            AddItem($"会话：{session.Title}", new MessageReference("session", session.Id, session.Title));
        }

        foreach (var file in files)
        {
            AddItem($"文件：{file}", new MessageReference("file", file, file));
        }

        if (flyout.Items.Count > 0)
        {
            flyout.ShowAt(InputBox);
        }
    }

    private void SelectReference(MessageReference reference)
    {
        if (_currentSessionId is null)
        {
            return;
        }

        if (!_pendingReferences.Any(existing => existing.Kind == reference.Kind && existing.Id == reference.Id))
        {
            _pendingReferences.Add(reference);
            SyncPendingDrafts(_currentSessionId);
            RebuildComposerChips();
        }

        var text = InputBox.Text;
        var caret = Math.Clamp(InputBox.SelectionStart, 0, text.Length);
        var atIndex = text.LastIndexOf('@', Math.Max(0, caret - 1));
        if (atIndex >= 0 && caret > 0 && atIndex == caret - 1)
        {
            _suppressInputChanged = true;
            InputBox.Text = text.Remove(atIndex, 1);
            InputBox.SelectionStart = atIndex;
            _suppressInputChanged = false;
            SaveComposerDraft();
        }

        InputBox.Focus(FocusState.Programmatic);
    }

    private static List<string> EnumerateQuickFiles(string? root)
    {
        var results = new List<string>();
        if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
        {
            return results;
        }

        var scanned = 0;
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0 && results.Count < MaxQuickFiles && scanned < MaxQuickScanEntries)
        {
            var dir = stack.Pop();
            IEnumerable<string> entries;
            try
            {
                entries = Directory.EnumerateFileSystemEntries(dir);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var entry in entries)
            {
                scanned++;
                if (scanned >= MaxQuickScanEntries)
                {
                    break;
                }

                var name = Path.GetFileName(entry);
                if (Directory.Exists(entry))
                {
                    if (!QuickSkipDirs.Contains(name))
                    {
                        stack.Push(entry);
                    }

                    continue;
                }

                results.Add(Path.GetRelativePath(root, entry).Replace('\\', '/'));
                if (results.Count >= MaxQuickFiles)
                {
                    break;
                }
            }
        }

        return results;
    }

    private async void Attach_Click(object sender, RoutedEventArgs e)
    {
        if (_services is null || _currentSessionId is null || IsBusy)
        {
            return;
        }

        var sessionId = _currentSessionId;
        var picker = new FileOpenPicker();
        picker.FileTypeFilter.Add("*");
        if (!AppHelpers.InitPicker(picker))
        {
            return;
        }

        var files = await picker.PickMultipleFilesAsync();
        if (files is null || files.Count == 0)
        {
            return;
        }

        await AddFileAttachmentsAsync(sessionId, files.Select(f => f.Path));
    }

    private async Task AddFileAttachmentsAsync(string sessionId, IEnumerable<string> paths)
    {
        if (_services is null)
        {
            return;
        }

        var added = new List<AttachmentInput>();
        foreach (var path in paths)
        {
            try
            {
                var saved = await _services.Attachments.SaveFileAsync(sessionId, path);
                added.Add(saved);
            }
            catch (Exception exception)
            {
                if (_currentSessionId == sessionId)
                {
                    _lastError = $"添加附件失败：{exception.Message}";
                    UpdateNotice();
                }
            }
        }

        if (added.Count > 0 && _currentSessionId == sessionId)
        {
            _pendingAttachments.AddRange(added);
            SyncPendingDrafts(sessionId);
            RebuildComposerChips();
        }
    }

    private async void InputBox_Paste(object sender, TextControlPasteEventArgs e)
    {
        if (_services is null || _currentSessionId is null || IsBusy)
        {
            return;
        }

        var sessionId = _currentSessionId;
        DataPackageView view;
        try
        {
            view = Clipboard.GetContent();
        }
        catch (Exception)
        {
            return;
        }

        var hasText = view.Contains(StandardDataFormats.Text);
        var hasFiles = view.Contains(StandardDataFormats.StorageItems);
        var hasBitmap = view.Contains(StandardDataFormats.Bitmap);
        if (!hasFiles && !hasBitmap)
        {
            return;
        }

        if (hasFiles)
        {
            e.Handled = true;
            try
            {
                var items = await view.GetStorageItemsAsync();
                await AddFileAttachmentsAsync(sessionId, items.OfType<StorageFile>().Select(f => f.Path));
            }
            catch (Exception exception)
            {
                if (_currentSessionId == sessionId)
                {
                    _lastError = "粘贴文件失败：" + exception.Message;
                    UpdateNotice();
                }
            }

            return;
        }

        // 若同时包含文本与图片（如网页图文复制），优先放行文本粘贴。
        if (hasText)
        {
            return;
        }

        e.Handled = true;
        try
        {
            var bitmapRef = await view.GetBitmapAsync();
            using var sourceStream = await bitmapRef.OpenReadAsync();
            if (sourceStream.Size > (ulong)MaxClipboardImageBytes)
            {
                if (_currentSessionId == sessionId)
                {
                    _lastError = "粘贴图片超过 20 MB 上限。";
                    UpdateNotice();
                }

                return;
            }

            var decoder = await BitmapDecoder.CreateAsync(sourceStream);
            var pixelData = await decoder.GetPixelDataAsync();
            using var pngStream = new InMemoryRandomAccessStream();
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, pngStream);
            encoder.SetPixelData(
                decoder.BitmapPixelFormat,
                decoder.BitmapAlphaMode,
                decoder.PixelWidth,
                decoder.PixelHeight,
                decoder.DpiX,
                decoder.DpiY,
                pixelData.DetachPixelData());
            await encoder.FlushAsync();

            var bytes = new byte[pngStream.Size];
            using var reader = new DataReader(pngStream.GetInputStreamAt(0));
            await reader.LoadAsync((uint)pngStream.Size);
            reader.ReadBytes(bytes);

            var fileName = $"剪贴板图片-{DateTime.Now:yyyyMMdd-HHmmss-fff}.png";
            var saved = await _services.Attachments.SaveBytesAsync(sessionId, fileName, bytes, "image/png");
            if (_currentSessionId == sessionId)
            {
                _pendingAttachments.Add(saved);
                SyncPendingDrafts(sessionId);
                RebuildComposerChips();
            }
        }
        catch (Exception exception)
        {
            if (_currentSessionId == sessionId)
            {
                _lastError = "粘贴图片失败：" + exception.Message;
                UpdateNotice();
            }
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
        if (_services is null || _currentSessionId is null || IsBusy)
        {
            return;
        }

        var sessionId = _currentSessionId;
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            try
            {
                var items = await e.DataView.GetStorageItemsAsync();
                await AddFileAttachmentsAsync(sessionId, items.OfType<StorageFile>().Select(f => f.Path));
            }
            catch (Exception exception)
            {
                if (_currentSessionId == sessionId)
                {
                    _lastError = "拖入文件失败：" + exception.Message;
                    UpdateNotice();
                }
            }
        }
        else if (e.DataView.Contains(StandardDataFormats.Text))
        {
            try
            {
                var dropped = await e.DataView.GetTextAsync();
                if (!string.IsNullOrEmpty(dropped) && _currentSessionId == sessionId)
                {
                    _suppressInputChanged = true;
                    InputBox.Text = string.IsNullOrEmpty(InputBox.Text) ? dropped : InputBox.Text + "\n" + dropped;
                    InputBox.SelectionStart = InputBox.Text.Length;
                    _suppressInputChanged = false;
                    SaveComposerDraft();
                }
            }
            catch (Exception)
            {
            }
        }
    }

    private sealed record ModelChoice(string Id, string Label);
}
