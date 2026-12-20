using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Mochi.App.Features.Chat;
using Mochi.App.Services;
using Mochi.App.Theme;
using Mochi.Core;
using Mochi.Core.Agent;
using Mochi.Core.Data;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.Storage;
using WinRT.Interop;

namespace Mochi.App.Shell;

public sealed partial class PetWindow : Window
{
    private const int CollapsedLogical = 80;
    private const int ExpandedWidthLogical = 300;
    private const int ExpandedHeightLogical = 420;
    private const int DragThresholdPx = 5;

    private readonly AppServices _services;
    private readonly Action<string?> _openDaily;
    private readonly Action _openWork;
    private readonly Action _openSettings;
    private readonly Action _exitApp;
    private readonly Dictionary<string, MessageView> _messageViews = new();
    private readonly HashSet<string> _resolving = new();
    private readonly DispatcherQueueTimer _clickTimer;
    private readonly DispatcherQueueTimer _transientTimer;
    private readonly DispatcherQueueTimer _hintTimer;
    private readonly IntPtr _hwnd;
    private readonly int _doubleClickMs;

    private Flyout? _activeHint;
    private UIElement? _welcome;
    private string? _currentSessionId;
    private bool _expanded;
    private bool _visible;
    private bool _topmost;
    private bool _busy;
    private bool _sending;
    private bool _focusComposerOnIdle;
    private bool _pendingApproval;
    private volatile bool _subscribed;
    private bool _dragging;
    private bool _dragMoved;
    private DateTime _suppressClickUntilUtc;
    private uint _dragPointerId;
    private DateTime _lastClickUtc;
    private string? _errorText;
    private POINT _dragStartCursor;
    private PointInt32 _dragStartWindow;
    private int _collapsedX;
    private int _collapsedY;

    public PetWindow(AppServices services, Action<string?> openDaily, Action openWork, Action openSettings, Action exitApp)
    {
        _services = services;
        _openDaily = openDaily;
        _openWork = openWork;
        _openSettings = openSettings;
        _exitApp = exitApp;
        InitializeComponent();
        _hwnd = WindowNative.GetWindowHandle(this);
        _doubleClickMs = Math.Clamp((int)GetDoubleClickTime(), 250, 500);

        _clickTimer = DispatcherQueue.CreateTimer();
        _clickTimer.Interval = TimeSpan.FromMilliseconds(_doubleClickMs);
        _clickTimer.IsRepeating = false;
        _clickTimer.Tick += (_, _) =>
        {
            _clickTimer.Stop();
            ToggleExpanded();
        };
        _transientTimer = DispatcherQueue.CreateTimer();
        _transientTimer.IsRepeating = false;
        _transientTimer.Tick += (_, _) =>
        {
            _transientTimer.Stop();
            RefreshState();
        };
        _hintTimer = DispatcherQueue.CreateTimer();
        _hintTimer.Interval = TimeSpan.FromSeconds(2.5);
        _hintTimer.IsRepeating = false;
        _hintTimer.Tick += (_, _) =>
        {
            _hintTimer.Stop();
            _activeHint?.Hide();
            _activeHint = null;
        };

        ConfigureWindow();
        _topmost = _services.Settings.Get(SettingKeys.PetTopmost, true);
        Topmost(_topmost);
        _currentSessionId = EnsurePetSession();
        LoadPetChat(_currentSessionId);
        UpdateUi();

        PetButton.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(PetButton_PointerPressed), true);
        PetButton.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(PetButton_PointerMoved), true);
        PetButton.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(PetButton_PointerReleased), true);
        PetButton.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler(PetButton_PointerCaptureLost), true);
        PetButton.AddHandler(UIElement.RightTappedEvent, new RightTappedEventHandler(PetButton_RightTapped), true);
        PetButton.DragOver += PetButton_DragOver;
        PetButton.Drop += PetButton_Drop;

        _services.Events.Published += OnSessionEvent;
        _subscribed = true;
        Closed += (_, _) =>
        {
            if (_subscribed)
            {
                _services.Events.Published -= OnSessionEvent;
                _subscribed = false;
            }

            _clickTimer.Stop();
            _transientTimer.Stop();
            _hintTimer.Stop();
        };
    }

    public bool IsPetVisible => _visible;
    public bool IsExpanded => _expanded;

    private double CurrentScale()
    {
        var dpi = GetDpiForWindow(_hwnd);
        return dpi > 0 ? Math.Max(1.0, dpi / 96.0) : 1.0;
    }

    private int CollapsedSizePx() => (int)Math.Round(CollapsedLogical * CurrentScale());

    private void ConfigureWindow()
    {
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
        }

        AppWindow.IsShownInSwitchers = false;
        try
        {
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Mochi.ico");
            if (File.Exists(iconPath))
            {
                AppWindow.SetIcon(iconPath);
            }
        }
        catch (Exception)
        {
        }

        var exStyle = GetWindowLongPtr(_hwnd, -20).ToInt64();
        exStyle = (exStyle & ~0x00040000L) | 0x80L;
        SetWindowLongPtr(_hwnd, -20, new IntPtr(exStyle));
        var style = GetWindowLongPtr(_hwnd, -16).ToInt64();
        style &= ~(0x00C00000L | 0x00040000L);
        SetWindowLongPtr(_hwnd, -16, new IntPtr(style));
        SetWindowPos(_hwnd, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0004 | 0x0020);
        RemoveWindowBorder();

        var scale = CurrentScale();
        var size = (int)Math.Round(CollapsedLogical * scale);
        var margin = (int)Math.Round(28 * scale);
        var savedX = _services.Settings.Get<int?>(SettingKeys.PetX, null);
        var savedY = _services.Settings.Get<int?>(SettingKeys.PetY, null);
        if (savedX is not null && savedY is not null)
        {
            var display = DisplayArea.GetFromRect(new RectInt32(savedX.Value, savedY.Value, size, size), DisplayAreaFallback.Primary);
            var work = display.WorkArea;
            _collapsedX = Math.Clamp(savedX.Value, work.X, Math.Max(work.X, work.X + work.Width - size));
            _collapsedY = Math.Clamp(savedY.Value, work.Y, Math.Max(work.Y, work.Y + work.Height - size));
        }
        else
        {
            var work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
            _collapsedX = work.X + work.Width - size - margin;
            _collapsedY = work.Y + work.Height - size - margin;
        }

        AppWindow.MoveAndResize(new RectInt32(_collapsedX, _collapsedY, size, size));
        ApplyRegion();
    }

    private void ApplyRegion()
    {
        var scale = CurrentScale();
        IntPtr region;
        if (_expanded)
        {
            var width = (int)Math.Round(ExpandedWidthLogical * scale);
            var height = (int)Math.Round(ExpandedHeightLogical * scale);
            var radius = (int)Math.Round(14 * scale);
            region = CreateRoundRectRgn(0, 0, width + 1, height + 1, radius, radius);
        }
        else
        {
            var size = (int)Math.Round(CollapsedLogical * scale);
            region = CreateEllipticRgn(0, 0, size + 1, size + 1);
        }

        if (region != IntPtr.Zero)
        {
            if (SetWindowRgn(_hwnd, region, true) == 0)
            {
                DeleteObject(region);
            }
        }

        RemoveWindowBorder();
    }

    private void RemoveWindowBorder()
    {
        try
        {
            var none = unchecked((int)0xFFFFFFFE);
            DwmSetWindowAttribute(_hwnd, 34, ref none, sizeof(int));
            var noRound = 1;
            DwmSetWindowAttribute(_hwnd, 33, ref noRound, sizeof(int));
        }
        catch (Exception)
        {
        }
    }

    private void Topmost(bool value)
    {
        _topmost = value;
        SetWindowPos(_hwnd, value ? new IntPtr(-1) : new IntPtr(-2), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
    }

    public void SetTopmost(bool value)
    {
        Topmost(value);
        _services.Settings.Set(SettingKeys.PetTopmost, value);
    }

    public void ShowPet(bool persist = true)
    {
        try
        {
            if (!_visible)
            {
                AppWindow.Show();
                _visible = true;
            }

            AppWindow.IsShownInSwitchers = false;
            Topmost(_topmost);
            ApplyRegion();
            if (persist)
            {
                _services.Settings.Set(SettingKeys.PetVisible, true);
            }
        }
        catch (Exception)
        {
        }
    }

    public void HidePet(bool persist = true)
    {
        try
        {
            if (_visible)
            {
                AppWindow.Hide();
                _visible = false;
            }

            if (persist)
            {
                _services.Settings.Set(SettingKeys.PetVisible, false);
            }
        }
        catch (Exception)
        {
        }
    }

    public void ToggleExpanded()
    {
        if (_expanded)
        {
            Collapse();
        }
        else
        {
            Expand();
        }
    }

    public void Expand()
    {
        if (!_visible)
        {
            ShowPet();
        }

        if (_expanded)
        {
            return;
        }

        _expanded = true;
        CollapsedRoot.Visibility = Visibility.Collapsed;
        ExpandedRoot.Visibility = Visibility.Visible;
        var scale = CurrentScale();
        var width = (int)Math.Round(ExpandedWidthLogical * scale);
        var height = (int)Math.Round(ExpandedHeightLogical * scale);
        var work = DisplayArea.GetFromRect(new RectInt32(_collapsedX, _collapsedY, CollapsedSizePx(), CollapsedSizePx()), DisplayAreaFallback.Primary).WorkArea;
        var x = Math.Clamp(_collapsedX, work.X, Math.Max(work.X, work.X + work.Width - width));
        var y = Math.Clamp(_collapsedY, work.Y, Math.Max(work.Y, work.Y + work.Height - height));
        AppWindow.MoveAndResize(new RectInt32(x, y, width, height));
        ApplyRegion();
        Topmost(_topmost);
        LoadPetChat(_currentSessionId);
        UpdateUi();
        InputBox.Focus(FocusState.Programmatic);
    }

    public void Collapse()
    {
        if (!_expanded)
        {
            return;
        }

        _expanded = false;
        _focusComposerOnIdle = false;
        ExpandedRoot.Visibility = Visibility.Collapsed;
        CollapsedRoot.Visibility = Visibility.Visible;
        var size = CollapsedSizePx();
        AppWindow.MoveAndResize(new RectInt32(_collapsedX, _collapsedY, size, size));
        ApplyRegion();
        Topmost(_topmost);
    }

    private string EnsurePetSession()
    {
        var id = _services.Settings.Get<string?>(SettingKeys.LastPetSession, null);
        var session = id is null ? null : _services.Sessions.GetSession(id);
        if (session is null)
        {
            session = _services.Sessions.CreateSession("新对话", SessionOrigin.Pet);
            _services.Settings.Set(SettingKeys.LastPetSession, session.Id);
            _services.Events.Publish(new SessionChangedEvent(session));
        }

        return session.Id;
    }

    private void LoadPetChat(string? sessionId)
    {
        if (sessionId is null)
        {
            return;
        }

        _currentSessionId = sessionId;
        MessagesPanel.Children.Clear();
        _messageViews.Clear();
        _welcome = null;
        var messages = _services.Sessions.GetMessages(sessionId);
        if (messages.Count == 0)
        {
            var dark = Root.ActualTheme == ElementTheme.Dark;
            var body = new StackPanel { Spacing = 8 };
            body.Children.Add(new TextBlock
            {
                Text = "想记点什么，或者直接问我。",
                FontSize = 13,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
            });
            body.Children.Add(new TextBlock
            {
                Text = "也可以直接把文本或文件拖到桌宠窗口记为碎片。",
                FontSize = 11.5,
                Foreground = MochiPalette.SecondaryText(dark),
                TextWrapping = TextWrapping.Wrap,
            });
            var chipStyle = Application.Current.Resources.TryGetValue("GhostChipButtonStyle", out var res) && res is Style s ? s : null;
            var chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            Button QuickChip(string label, string template)
            {
                var btn = new Button { Content = label, Style = chipStyle, FontSize = 11.5, Padding = new Thickness(9, 4, 9, 4), MinHeight = 26 };
                btn.Click += (_, _) =>
                {
                    InputBox.Text = template;
                    InputBox.SelectionStart = template.Length;
                    InputBox.Focus(FocusState.Programmatic);
                };
                return btn;
            }

            chips.Children.Add(QuickChip("记一条", "帮我记一条："));
            chips.Children.Add(QuickChip("总结今天", "帮我总结今天的记录和待办"));
            body.Children.Add(chips);
            _welcome = new Border
            {
                Background = MochiPalette.Card(dark),
                BorderBrush = MochiPalette.CardStroke(dark),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(14, 12, 14, 12),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Child = body,
            };
            MessagesPanel.Children.Add(_welcome);
        }

        foreach (var message in messages)
        {
            AddMessageView(message);
        }

        var last = messages.Count > 0 ? messages[^1] : null;
        var lastAssistant = messages.LastOrDefault(message => message.Role == MessageRole.Assistant);
        _busy = last is not null && last.Status is MessageStatus.Streaming or MessageStatus.WaitingApproval;
        _pendingApproval = lastAssistant is not null && lastAssistant.Status is MessageStatus.Streaming or MessageStatus.WaitingApproval && lastAssistant.Blocks.Any(block => block.Decision == "pending" && (block.Kind == BlockKind.ApprovalRequest || block.Kind == BlockKind.Card));
        _errorText = null;
        RefreshState();
        ScrollToBottom();
    }

    private void AddMessageView(MessageRecord message)
    {
        if (_welcome is not null)
        {
            MessagesPanel.Children.Remove(_welcome);
            _welcome = null;
        }

        var view = new MessageView(message, collapseTools: true, HandleApprovalAsync, hideTools: true, onCardAnswer: HandleCardAnswerAsync);
        _messageViews[message.Id] = view;
        MessagesPanel.Children.Add(view);
    }

    private void ScrollToBottom()
    {
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (MessagesScroll.ScrollableHeight > 0)
            {
                MessagesScroll.ChangeView(null, MessagesScroll.ScrollableHeight, null, true);
            }
        });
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
            case MessageUpsertedEvent message when message.Message.SessionId == _currentSessionId:
                ApplyMessage(message.Message);
                break;
            case SessionDeletedEvent deleted when deleted.SessionId == _currentSessionId:
                _currentSessionId = EnsurePetSession();
                LoadPetChat(_currentSessionId);
                UpdateUi();
                break;
            case SessionResetEvent reset when reset.SessionId == _currentSessionId:
                _busy = false;
                _errorText = null;
                LoadPetChat(_currentSessionId);
                UpdateUi();
                break;
        }
    }

    private void ApplyMessage(MessageRecord message)
    {
        if (message.SessionId != _currentSessionId)
        {
            return;
        }

        var wasBusy = _busy;
        if (_messageViews.TryGetValue(message.Id, out var view))
        {
            view.Update(message);
        }
        else
        {
            AddMessageView(message);
        }

        var isLatest = _services.Sessions.GetMessages(message.SessionId).LastOrDefault()?.Id == message.Id;
        if (isLatest)
        {
            _busy = message.Status is MessageStatus.Streaming or MessageStatus.WaitingApproval;
            _pendingApproval = message.Role == MessageRole.Assistant
                && message.Status is MessageStatus.Streaming or MessageStatus.WaitingApproval
                && message.Blocks.Any(block => block.Decision == "pending" && (block.Kind == BlockKind.ApprovalRequest || block.Kind == BlockKind.Card));
        }

        if (wasBusy && message.Role == MessageRole.Assistant && message.Status == MessageStatus.Complete && !_busy)
        {
            TriggerTransient(PetVisualState.Done, 1600);
        }
        else if (wasBusy && message.Role == MessageRole.Assistant && message.Status == MessageStatus.Failed)
        {
            TriggerTransient(PetVisualState.Error, 2000);
        }
        else
        {
            RefreshState();
        }

        UpdateUi();
        ScrollToBottom();
    }

    private void RefreshState()
    {
        if (_pendingApproval)
        {
            SetVisualState(PetVisualState.WaitingApproval);
        }
        else if (_busy || _sending)
        {
            SetVisualState(PetVisualState.Thinking);
        }
        else
        {
            SetVisualState(PetVisualState.Idle);
        }
    }

    private void TriggerTransient(PetVisualState state, int milliseconds)
    {
        SetVisualState(state);
        _transientTimer.Stop();
        _transientTimer.Interval = TimeSpan.FromMilliseconds(milliseconds);
        _transientTimer.Start();
    }

    private void SetVisualState(PetVisualState state)
    {
        var dark = Root.ActualTheme == ElementTheme.Dark;
        (StatusText.Text, StatusDot.Fill) = state switch
        {
            PetVisualState.Thinking => ("思考中…", MochiPalette.Accent(dark)),
            PetVisualState.WaitingApproval => ("等你处理", MochiPalette.Warning(dark)),
            PetVisualState.Done => ("完成", MochiPalette.Success(dark)),
            PetVisualState.Error => ("出错了", MochiPalette.Error(dark)),
            _ => ("待机中", MochiPalette.SecondaryText(dark)),
        };
    }

    private void UpdateUi()
    {
        var busy = _busy || _sending;
        SendButton.IsEnabled = !busy;
        StopButton.IsEnabled = busy;
        StopButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        InputBox.IsEnabled = !busy;

        var hasModels = _services.Providers.List().Count > 0;
        if (_errorText is not null)
        {
            NoticeBar.ActionButton = null;
            NoticeBar.ShowMessage(_errorText, InfoBarSeverity.Error);
        }
        else if (!hasModels)
        {
            var button = new Button
            {
                Content = "打开设置",
                Style = Application.Current.Resources.TryGetValue("MochiSubtleButtonStyle", out var style) ? style as Style : null,
            };
            button.Click += (_, _) => _openSettings();
            NoticeBar.Severity = InfoBarSeverity.Informational;
            NoticeBar.Title = "未配置模型";
            NoticeBar.Message = "添加模型配置后即可对话。";
            NoticeBar.ActionButton = button;
            NoticeBar.IsOpen = true;
        }
        else
        {
            NoticeBar.ActionButton = null;
            NoticeBar.IsOpen = false;
        }

        if (_focusComposerOnIdle && !busy)
        {
            _focusComposerOnIdle = false;
            if (_expanded && InputBox.IsEnabled)
            {
                InputBox.Focus(FocusState.Programmatic);
            }
        }
    }

    private async Task SendAsync()
    {
        if (_busy || _sending || _currentSessionId is null)
        {
            return;
        }

        var text = InputBox.Text.Trim();
        if (text.Length == 0)
        {
            return;
        }

        var sessionId = _currentSessionId;
        var savedText = InputBox.Text;
        InputBox.Text = "";
        _errorText = null;
        _sending = true;
        _pendingApproval = false;
        UpdateUi();
        SetVisualState(PetVisualState.Thinking);
        try
        {
            await _services.Runner.RunTurnAsync(sessionId, AgentMode.Daily, text);
        }
        catch (Exception exception)
        {
            if (_currentSessionId == sessionId && string.IsNullOrEmpty(InputBox.Text))
            {
                InputBox.Text = savedText;
            }

            _errorText = exception.Message;
            TriggerTransient(PetVisualState.Error, 2000);
        }
        finally
        {
            _sending = false;
            UpdateUi();
        }
    }

    private void Send_Click(object sender, RoutedEventArgs e) => _ = SendAsync();

    private async void Stop_Click(object sender, RoutedEventArgs e)
    {
        if (_currentSessionId is null)
        {
            return;
        }

        _focusComposerOnIdle = _busy || _sending;
        try
        {
            await _services.Runner.CancelTurnAsync(_currentSessionId);
        }
        catch (Exception exception)
        {
            _focusComposerOnIdle = false;
            _errorText = exception.Message;
            UpdateUi();
        }
    }

    private void InputBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (ChatHelpers.IsEnterToSendPressed(_services.Settings, e.Key, out _))
        {
            e.Handled = true;
            if (!_busy && !_sending)
            {
                _ = SendAsync();
            }
        }
    }

    private async Task HandleApprovalAsync(MessageRecord record, MessageBlock block, ApprovalDecision decision, ApprovalScope scope)
    {
        var requestId = block.RequestId;
        if (string.IsNullOrEmpty(requestId) || _currentSessionId is null || !_resolving.Add(requestId))
        {
            return;
        }

        var sessionId = _currentSessionId;
        try
        {
            await _services.Runner.ResolveApprovalAsync(sessionId, requestId, decision, scope);
        }
        catch (Exception exception)
        {
            if (_currentSessionId == sessionId)
            {
                _errorText = exception.Message;
                LoadPetChat(sessionId);
                UpdateUi();
            }

            throw;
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
            throw new InvalidOperationException("卡片标识缺失。");
        }

        await _services.Runner.AnswerCardAsync(_currentSessionId, block.RequestId, answerJson);
    }

    private async void NewConversation_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await NewConversationAsync();
        }
        catch (Exception exception)
        {
            _errorText = exception.Message;
            UpdateUi();
        }
    }

    private async Task NewConversationAsync()
    {
        if ((_busy || _sending) && _currentSessionId is not null)
        {
            try
            {
                await _services.Runner.CancelTurnAsync(_currentSessionId);
            }
            catch (Exception)
            {
            }
        }

        var session = _services.Sessions.CreateSession("新对话", SessionOrigin.Pet);
        _services.Settings.Set(SettingKeys.LastPetSession, session.Id);
        _services.Events.Publish(new SessionChangedEvent(session));
        _currentSessionId = session.Id;
        _busy = false;
        _sending = false;
        _pendingApproval = false;
        _errorText = null;
        LoadPetChat(session.Id);
        _focusComposerOnIdle = false;
        UpdateUi();
        InputBox.Focus(FocusState.Programmatic);
    }

    private void OpenMain_Click(object sender, RoutedEventArgs e)
    {
        if (_currentSessionId is not null)
        {
            _openDaily(_currentSessionId);
        }

        Collapse();
    }

    private void Collapse_Click(object sender, RoutedEventArgs e) => Collapse();

    private void ExpandedRoot_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Escape)
        {
            e.Handled = true;
            Collapse();
        }
    }

    private void PetButton_Click(object sender, RoutedEventArgs e)
    {
        if (DateTime.UtcNow < _suppressClickUntilUtc)
        {
            _suppressClickUntilUtc = DateTime.MinValue;
            return;
        }

        var now = DateTime.UtcNow;
        if ((now - _lastClickUtc).TotalMilliseconds <= _doubleClickMs)
        {
            _lastClickUtc = DateTime.MinValue;
            _clickTimer.Stop();
            Collapse();
            if (_currentSessionId is not null)
            {
                _openDaily(_currentSessionId);
            }

            return;
        }

        _lastClickUtc = now;
        _clickTimer.Stop();
        _clickTimer.Start();
    }

    private void PetButton_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(PetButton);
        if (!point.Properties.IsLeftButtonPressed)
        {
            return;
        }

        _dragging = true;
        _dragMoved = false;
        _dragPointerId = e.Pointer.PointerId;
        GetCursorPos(out _dragStartCursor);
        _dragStartWindow = AppWindow.Position;
        _clickTimer.Stop();
    }

    private void PetButton_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging || e.Pointer.PointerId != _dragPointerId)
        {
            return;
        }

        var point = e.GetCurrentPoint(PetButton);
        if (!point.Properties.IsLeftButtonPressed)
        {
            EndDrag();
            return;
        }

        GetCursorPos(out var cursor);
        var dx = cursor.X - _dragStartCursor.X;
        var dy = cursor.Y - _dragStartCursor.Y;
        if (!_dragMoved && Math.Abs(dx) + Math.Abs(dy) < DragThresholdPx)
        {
            return;
        }

        if (!_dragMoved)
        {
            _lastClickUtc = DateTime.MinValue;
            _clickTimer.Stop();
        }

        _dragMoved = true;
        var newX = _dragStartWindow.X + dx;
        var newY = _dragStartWindow.Y + dy;
        AppWindow.Move(new PointInt32(newX, newY));
        _collapsedX = newX;
        _collapsedY = newY;
    }

    private void PetButton_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (_dragging && e.Pointer.PointerId == _dragPointerId)
        {
            EndDrag();
        }
    }

    private void PetButton_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        EndDrag();
    }

    private void EndDrag()
    {
        if (!_dragging)
        {
            return;
        }

        _dragging = false;
        if (_dragMoved)
        {
            _clickTimer.Stop();
            var size = CollapsedSizePx();
            var work = DisplayArea.GetFromRect(new RectInt32(_collapsedX, _collapsedY, size, size), DisplayAreaFallback.Primary).WorkArea;
            _collapsedX = Math.Clamp(_collapsedX, work.X, Math.Max(work.X, work.X + work.Width - size));
            _collapsedY = Math.Clamp(_collapsedY, work.Y, Math.Max(work.Y, work.Y + work.Height - size));
            AppWindow.Move(new PointInt32(_collapsedX, _collapsedY));
            _services.Settings.Set(SettingKeys.PetX, _collapsedX);
            _services.Settings.Set(SettingKeys.PetY, _collapsedY);
            _suppressClickUntilUtc = DateTime.UtcNow.AddMilliseconds(200);
            _dragMoved = false;
        }
    }

    private void PetButton_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        e.Handled = true;
        var flyout = new MenuFlyout();
        var workArea = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var petCenterY = AppWindow.Position.Y + AppWindow.Size.Height / 2;
        flyout.Placement = petCenterY < workArea.Y + workArea.Height / 2
            ? FlyoutPlacementMode.BottomEdgeAlignedLeft
            : FlyoutPlacementMode.TopEdgeAlignedLeft;

        var openDaily = new MenuFlyoutItem { Text = "打开日常主界面" };
        openDaily.Click += (_, _) =>
        {
            if (_currentSessionId is not null)
            {
                _openDaily(_currentSessionId);
            }
        };
        var openWork = new MenuFlyoutItem { Text = "打开工作模式" };
        openWork.Click += (_, _) => _openWork();
        var newChat = new MenuFlyoutItem { Text = "新建对话" };
        newChat.Click += async (_, _) =>
        {
            try
            {
                await NewConversationAsync();
            }
            catch (Exception exception)
            {
                _errorText = exception.Message;
                UpdateUi();
            }
        };
        var topmostItem = new MenuFlyoutItem { Text = _topmost ? "取消置顶" : "置顶显示" };
        topmostItem.Click += (_, _) => SetTopmost(!_topmost);
        var settingsItem = new MenuFlyoutItem { Text = "设置" };
        settingsItem.Click += (_, _) => _openSettings();
        var hideItem = new MenuFlyoutItem { Text = "隐藏桌宠" };
        hideItem.Click += (_, _) => HidePet();
        var exitItem = new MenuFlyoutItem { Text = "退出" };
        exitItem.Click += (_, _) => _exitApp();

        flyout.Items.Add(openDaily);
        flyout.Items.Add(openWork);
        flyout.Items.Add(newChat);
        flyout.Items.Add(topmostItem);
        flyout.Items.Add(settingsItem);
        flyout.Items.Add(hideItem);
        flyout.Items.Add(new MenuFlyoutSeparator());
        flyout.Items.Add(exitItem);
        flyout.ShowAt(PetButton);
    }

    private void PetButton_DragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems) || e.DataView.Contains(StandardDataFormats.Text))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
            if (e.DragUIOverride is not null)
            {
                e.DragUIOverride.Caption = "记一条";
            }
        }
    }

    private async void PetButton_Drop(object sender, DragEventArgs e) => await HandleDropAsync(e);

    private async Task HandleDropAsync(DragEventArgs e)
    {
        try
        {
            if (_currentSessionId is null)
            {
                return;
            }

            var added = 0;
            var failed = 0;
            if (e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                var items = await e.DataView.GetStorageItemsAsync();
                foreach (var file in items.OfType<StorageFile>())
                {
                    try
                    {
                        var attachment = await _services.Attachments.SaveFileAsync(_currentSessionId, file.Path);
                        _services.Data.AddFragment(FragmentSource.Drop, $"文件：{attachment.FileName}", attachment.StoredPath, "拖放");
                        added++;
                    }
                    catch (Exception)
                    {
                        failed++;
                    }
                }
            }
            else if (e.DataView.Contains(StandardDataFormats.Text))
            {
                var text = (await e.DataView.GetTextAsync()).Trim();
                if (text.Length > 0)
                {
                    _services.Data.AddFragment(FragmentSource.Drop, text, tags: "拖放");
                    added++;
                }
            }

            if (added > 0 || failed > 0)
            {
                var message = failed == 0 ? $"已记下 {added} 条碎片。" : $"已记下 {added} 条碎片，{failed} 个文件失败。";
                if (_expanded)
                {
                    NoticeBar.ShowMessage(message, failed == 0 ? InfoBarSeverity.Informational : InfoBarSeverity.Warning);
                }
                else
                {
                    _activeHint?.Hide();
                    _activeHint = new Flyout
                    {
                        Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                    };
                    _activeHint.ShowAt(PetButton);
                    _hintTimer.Stop();
                    _hintTimer.Start();
                }
            }
        }
        catch (Exception exception)
        {
            _errorText = "拖入失败：" + exception.Message;
            UpdateUi();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateEllipticRgn(int x1, int y1, int x2, int y2);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRoundRectRgn(int x1, int y1, int x2, int y2, int w, int h);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool bRedraw);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}

public enum PetVisualState
{
    Idle,
    Thinking,
    WaitingApproval,
    Done,
    Error,
}
