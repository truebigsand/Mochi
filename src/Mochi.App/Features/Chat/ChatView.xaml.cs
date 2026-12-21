using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Mochi.App.Services;
using Mochi.Core.Domain;
using Mochi.Core.Storage;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.System;

namespace Mochi.App.Features.Chat;

public sealed partial class ChatView : UserControl
{
    private readonly AppHost _host;
    private readonly Window _ownerWindow;
    private readonly ChatViewModel _vm;
    private readonly MessageRenderer _renderer;
    private bool _stickyBottom = true;
    private bool _suppressProviderChange;
    private bool _suppressComposerChange;
    private readonly List<MessageReference> _pendingRefs = [];
    private readonly List<AttachmentInput> _pendingAttachments = [];
    private readonly List<string> _renderedMessageIds = [];
    private string? _popupMode;

    public ChatView(AppHost host, Window ownerWindow, AppMode mode)
    {
        _host = host;
        _ownerWindow = ownerWindow;
        _vm = new ChatViewModel(host, mode);
        _renderer = new MessageRenderer(
            host,
            onApproval: HandleApprovalAsync,
            onCardAnswer: HandleCardAnswerAsync,
            onCardCancel: HandleCardCancelAsync,
            onUndo: HandleUndoAsync,
            onFork: HandleForkAsync,
            onRegenerate: HandleRegenerateAsync);

        InitializeComponent();

        var maxWidth = mode == AppMode.Work ? 1040.0 : 820.0;
        MessagesContainer.MaxWidth = maxWidth;
        ComposerOuter.MaxWidth = maxWidth;

        _vm.PropertyChanged += OnViewModelPropertyChanged;
        _host.Events.Published += OnAppEvent;
        _host.Theme.ThemeChanged += OnThemeChanged;
        Unloaded += (_, _) =>
        {
            SaveCurrentDraft();
        };

        RefreshProviders();
        RefreshBannerAndButtons();
        RenderEmptyState();
    }

    public ChatViewModel ViewModel => _vm;

    public void LoadConversation(Conversation? conversation)
    {
        SaveCurrentDraft();
        _vm.AttachConversation(conversation);
        _pendingRefs.Clear();
        _pendingAttachments.Clear();

        if (conversation is not null)
        {
            var draft = _vm.Drafts.Get(conversation.Id);
            _suppressComposerChange = true;
            ComposerBox.Text = draft.Text;
            _suppressComposerChange = false;
            _pendingRefs.AddRange(draft.References);
            _pendingAttachments.AddRange(draft.Attachments);
        }
        else
        {
            _suppressComposerChange = true;
            ComposerBox.Text = "";
            _suppressComposerChange = false;
        }

        RefreshChips();
        RefreshProviders();
        RefreshToolGroupsLabel();
        RefreshHarnessBar();
        RefreshBannerAndButtons();
        RenderAllMessages(forceFull: true);
    }

    public void FocusInput() => ComposerBox.Focus(FocusState.Programmatic);

    public void AppendDraftText(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var existing = ComposerBox.Text;
        ComposerBox.Text = string.IsNullOrWhiteSpace(existing) ? text : existing.TrimEnd() + "\n\n" + text;
        ComposerBox.SelectionStart = ComposerBox.Text.Length;
        ComposerBox.Focus(FocusState.Programmatic);
    }

    public void RefreshProviders()
    {
        _suppressProviderChange = true;
        try
        {
            var providers = _vm.ListProviders();
            ProviderCombo.ItemsSource = providers;
            var targetId = _vm.SelectedProviderId ?? _host.Providers.GetDefault()?.Id;
            var selected = providers.FirstOrDefault(p => p.Id == targetId) ?? providers.FirstOrDefault();
            ProviderCombo.SelectedItem = selected;
            NoProviderBanner.Visibility = providers.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            _suppressProviderChange = false;
        }
    }

    public void DisposeSubscriptions()
    {
        _vm.PropertyChanged -= OnViewModelPropertyChanged;
        _host.Events.Published -= OnAppEvent;
        _host.Theme.ThemeChanged -= OnThemeChanged;
    }

    private void SaveCurrentDraft()
    {
        if (_vm.Conversation is null)
        {
            return;
        }

        var draft = _vm.Drafts.Get(_vm.Conversation.Id);
        draft.Text = ComposerBox.Text;
        draft.References.Clear();
        draft.References.AddRange(_pendingRefs);
        draft.Attachments.Clear();
        draft.Attachments.AddRange(_pendingAttachments);
    }

    private void RenderAllMessages(bool forceFull = false)
    {
        var messages = _vm.LoadMessages();
        if (messages.Count == 0)
        {
            _renderedMessageIds.Clear();
            MessagesContainer.Children.Clear();
            RenderEmptyState();
            return;
        }

        var maxWidth = _vm.Mode == AppMode.Work ? 1040.0 : 820.0;

        // 流式生成或末尾状态更新时，仅原地替换最后一条消息，保留历史消息的滚动与选区状态。
        if (!forceFull
            && _renderedMessageIds.Count > 0
            && messages.Count == _renderedMessageIds.Count
            && MessagesContainer.Children.Count == _renderedMessageIds.Count
            && PrefixMatches(_renderedMessageIds, messages, messages.Count))
        {
            MessagesContainer.Children[^1] = _renderer.Render(messages[^1], maxWidth);
            if (_stickyBottom)
            {
                ScrollToBottom();
            }

            return;
        }

        if (!forceFull
            && _renderedMessageIds.Count > 0
            && messages.Count == _renderedMessageIds.Count + 1
            && MessagesContainer.Children.Count == _renderedMessageIds.Count
            && PrefixMatches(_renderedMessageIds, messages, _renderedMessageIds.Count))
        {
            _renderedMessageIds.Add(messages[^1].Id);
            MessagesContainer.Children.Add(_renderer.Render(messages[^1], maxWidth));
            if (_stickyBottom)
            {
                ScrollToBottom();
            }

            return;
        }

        _renderedMessageIds.Clear();
        MessagesContainer.Children.Clear();
        foreach (var msg in messages)
        {
            _renderedMessageIds.Add(msg.Id);
            MessagesContainer.Children.Add(_renderer.Render(msg, maxWidth));
        }

        if (_stickyBottom)
        {
            ScrollToBottom();
        }
    }

    private static bool PrefixMatches(List<string> renderedIds, List<MessageEntry> messages, int count)
    {
        for (var i = 0; i < count; i++)
        {
            if (!string.Equals(renderedIds[i], messages[i].Id, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private void RenderEmptyState()
    {
        MessagesContainer.Children.Clear();
        var isWork = _vm.Mode == AppMode.Work;

        var panel = new StackPanel
        {
            Spacing = 14,
            Margin = new Thickness(0, 64, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center,
            MaxWidth = 560,
        };

        panel.Children.Add(new TextBlock
        {
            Text = isWork ? "工作区已就绪" : "今天想处理什么？",
            FontSize = 22,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = _host.Theme.Brush("MochiTextBrush"),
            HorizontalAlignment = HorizontalAlignment.Center,
        });

        panel.Children.Add(new TextBlock
        {
            Text = isWork
                ? "可直接读写代码、执行审批命令、操作 Git、调用 MCP 工具与子代理。"
                : "输入 / 使用指令，@ 引用速记、笔记、待办或文件；也支持粘贴截图。",
            FontSize = 13,
            Foreground = _host.Theme.Brush("MochiTextMutedBrush"),
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        });

        var prompts = isWork
            ? new[] { "查看当前仓库状态与最近 5 次提交", "梳理项目目录结构并总结入口文件", "检查代码中潜在的错误处理问题" }
            : new[] { "/总结今天的记录", "/整理今天的待办", "帮我起草一份本周学习与开发计划" };

        var grid = new StackPanel { Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
        foreach (var prompt in prompts)
        {
            var captured = prompt;
            var btn = new Button
            {
                Content = captured,
                Style = Application.Current.Resources["OutlineButtonStyle"] as Style,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(14, 10, 14, 10),
                CornerRadius = new CornerRadius(8),
            };
            btn.Click += (_, _) =>
            {
                ComposerBox.Text = captured;
                ComposerBox.SelectionStart = captured.Length;
                ComposerBox.Focus(FocusState.Programmatic);
            };
            grid.Children.Add(btn);
        }

        panel.Children.Add(grid);
        MessagesContainer.Children.Add(panel);
    }

    private void RefreshBannerAndButtons()
    {
        SendButton.Visibility = _vm.IsBusy ? Visibility.Collapsed : Visibility.Visible;
        StopButton.Visibility = _vm.IsBusy ? Visibility.Visible : Visibility.Collapsed;
        ErrorBanner.Visibility = string.IsNullOrWhiteSpace(_vm.StatusError) ? Visibility.Collapsed : Visibility.Visible;
        ErrorBannerText.Text = _vm.StatusError ?? "";
    }

    private void RefreshToolGroupsLabel()
    {
        var count = _vm.EnabledToolGroups.Count;
        ToolGroupsLabel.Text = $"工具 ({count})";
    }

    private void RefreshHarnessBar()
    {
        if (_vm.Mode != AppMode.Work || (_vm.HarnessTodos.Count == 0 && _vm.Conversation is null))
        {
            HarnessBar.Visibility = Visibility.Collapsed;
            return;
        }

        HarnessPanel.Children.Clear();
        var modeBadge = _vm.HarnessMode.Equals("execute", StringComparison.OrdinalIgnoreCase) ? "执行模式" : "计划模式";
        HarnessPanel.Children.Add(new Border
        {
            Background = _host.Theme.Brush("MochiInfoSoftBrush"),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6, 2, 6, 2),
            Child = new TextBlock
            {
                Text = modeBadge,
                FontSize = 11,
                Foreground = _host.Theme.Brush("MochiInfoBrush"),
            },
        });

        if (_vm.HarnessTodos.Count > 0)
        {
            var done = _vm.HarnessTodos.Count(t => t.IsComplete);
            HarnessPanel.Children.Add(new TextBlock
            {
                Text = $"任务进度 {done}/{_vm.HarnessTodos.Count}",
                FontSize = 12,
                Foreground = _host.Theme.Brush("MochiTextSecondaryBrush"),
                VerticalAlignment = VerticalAlignment.Center,
            });
            HarnessBar.Visibility = Visibility.Visible;
        }
        else
        {
            HarnessBar.Visibility = Visibility.Collapsed;
        }
    }

    private void RefreshChips()
    {
        ChipRow.Children.Clear();
        foreach (var reference in _pendingRefs.ToList())
        {
            var captured = reference;
            ChipRow.Children.Add(MakeRemovableChip($"@{captured.Title}", () =>
            {
                _pendingRefs.Remove(captured);
                RefreshChips();
            }));
        }

        foreach (var attachment in _pendingAttachments.ToList())
        {
            var captured = attachment;
            ChipRow.Children.Add(MakeRemovableChip(captured.FileName, () =>
            {
                _pendingAttachments.Remove(captured);
                RefreshChips();
            }));
        }

        ChipRow.Visibility = ChipRow.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private Border MakeRemovableChip(string text, Action onRemove)
    {
        var removeBtn = new Button
        {
            Content = new FontIcon { Glyph = "\uE711", FontSize = 10 },
            Style = Application.Current.Resources["IconButtonStyle"] as Style,
            Width = 20,
            Height = 20,
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(0),
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(removeBtn, $"移除 {text}");
        removeBtn.Click += (_, _) => onRemove();

        return new Border
        {
            Background = _host.Theme.Brush("MochiSurfaceAltBrush"),
            BorderBrush = _host.Theme.Brush("MochiBorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 2, 3, 2),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 2,
                Children =
                {
                    new TextBlock
                    {
                        Text = text,
                        FontSize = 12,
                        Foreground = _host.Theme.Brush("MochiTextSecondaryBrush"),
                        VerticalAlignment = VerticalAlignment.Center,
                    },
                    removeBtn,
                },
            },
        };
    }

    private async void SendCurrent()
    {
        if (_vm.IsBusy || _vm.Conversation is null)
        {
            return;
        }

        var text = ComposerBox.Text.Trim();
        if (text.Length == 0 && _pendingAttachments.Count == 0 && _pendingRefs.Count == 0)
        {
            return;
        }

        // 若匹配 /斜杠指令，则自动展开指令提示词。
        if (text.StartsWith('/'))
        {
            var commandName = text[1..].Trim();
            var matched = _host.SlashCommands.List()
                .FirstOrDefault(c => string.Equals(c.Name, commandName, StringComparison.OrdinalIgnoreCase));
            if (matched is not null)
            {
                text = matched.Prompt;
            }
        }

        var refs = _pendingRefs.ToList();
        var atts = _pendingAttachments.ToList();
        _pendingRefs.Clear();
        _pendingAttachments.Clear();
        _suppressComposerChange = true;
        ComposerBox.Text = "";
        _suppressComposerChange = false;
        PopupHost.Visibility = Visibility.Collapsed;
        _popupMode = null;
        _vm.Drafts.Clear(_vm.Conversation.Id);
        RefreshChips();

        _stickyBottom = true;
        await _vm.SendAsync(text, refs, atts);
        RenderAllMessages();
    }

    private void OnComposerTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressComposerChange)
        {
            return;
        }

        SaveCurrentDraft();
        var text = ComposerBox.Text;
        if (text.StartsWith('/') && !text.Contains('\n'))
        {
            ShowSlashPopup(text[1..].Trim());
        }
        else if (text.EndsWith('@'))
        {
            ShowReferencePopup("");
        }
        else
        {
            var atIndex = text.LastIndexOf('@');
            if (atIndex >= 0 && _popupMode == "ref" && !text[atIndex..].Contains(' '))
            {
                ShowReferencePopup(text[(atIndex + 1)..]);
            }
            else
            {
                PopupHost.Visibility = Visibility.Collapsed;
                _popupMode = null;
            }
        }
    }

    private void ShowSlashPopup(string query)
    {
        _popupMode = "slash";
        PopupListPanel.Children.Clear();
        var commands = _host.SlashCommands.List()
            .Where(c => query.Length == 0 || c.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || c.Description.Contains(query, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (commands.Count == 0)
        {
            PopupHost.Visibility = Visibility.Collapsed;
            return;
        }

        foreach (var cmd in commands)
        {
            var captured = cmd;
            var btn = new Button
            {
                Style = Application.Current.Resources["NavButtonStyle"] as Style,
                Padding = new Thickness(8, 6, 8, 6),
                Content = new StackPanel
                {
                    Spacing = 1,
                    Children =
                    {
                        new TextBlock { Text = "/" + captured.Name, FontSize = 13, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, Foreground = _host.Theme.Brush("MochiTextBrush") },
                        new TextBlock { Text = captured.Description, FontSize = 12, Foreground = _host.Theme.Brush("MochiTextMutedBrush") },
                    },
                },
            };
            btn.Click += (_, _) =>
            {
                _suppressComposerChange = true;
                ComposerBox.Text = captured.Prompt;
                ComposerBox.SelectionStart = ComposerBox.Text.Length;
                _suppressComposerChange = false;
                PopupHost.Visibility = Visibility.Collapsed;
                _popupMode = null;
                ComposerBox.Focus(FocusState.Programmatic);
            };
            PopupListPanel.Children.Add(btn);
        }

        PopupHost.Visibility = Visibility.Visible;
    }

    private void ShowReferencePopup(string query)
    {
        _popupMode = "ref";
        PopupListPanel.Children.Clear();
        var refs = new List<(string Label, MessageReference Ref)>();

        foreach (var c in _host.Captures.Search(query, 4))
        {
            var title = c.Text.ReplaceLineEndings(" ").Trim();
            if (title.Length > 28) title = title[..28] + "…";
            refs.Add(($"速记 · {title}", new MessageReference("capture", c.Id, title)));
        }

        foreach (var n in _host.Notes.Search(query, 4))
        {
            refs.Add(($"笔记 · {n.Title}", new MessageReference("note", n.Id, n.Title)));
        }

        foreach (var t in _host.Todos.Search(query, 4))
        {
            refs.Add(($"待办 · {t.Title}", new MessageReference("todo", t.Id, t.Title)));
        }

        foreach (var conv in _host.Conversations.Search(query, 3))
        {
            refs.Add(($"对话 · {conv.Title}", new MessageReference("conversation", conv.Id, conv.Title)));
        }

        if (refs.Count == 0)
        {
            PopupHost.Visibility = Visibility.Collapsed;
            return;
        }

        foreach (var (label, item) in refs)
        {
            var captured = item;
            var btn = new Button
            {
                Content = label,
                Style = Application.Current.Resources["NavButtonStyle"] as Style,
                Padding = new Thickness(8, 6, 8, 6),
                FontSize = 13,
            };
            btn.Click += (_, _) =>
            {
                var idx = ComposerBox.Text.LastIndexOf('@');
                if (idx >= 0)
                {
                    _suppressComposerChange = true;
                    ComposerBox.Text = ComposerBox.Text[..idx];
                    ComposerBox.SelectionStart = ComposerBox.Text.Length;
                    _suppressComposerChange = false;
                }

                if (!_pendingRefs.Any(r => r.Kind == captured.Kind && r.Id == captured.Id))
                {
                    _pendingRefs.Add(captured);
                    RefreshChips();
                }

                PopupHost.Visibility = Visibility.Collapsed;
                _popupMode = null;
                ComposerBox.Focus(FocusState.Programmatic);
            };
            PopupListPanel.Children.Add(btn);
        }

        PopupHost.Visibility = Visibility.Visible;
    }

    private void OnComposerKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape && PopupHost.Visibility == Visibility.Visible)
        {
            PopupHost.Visibility = Visibility.Collapsed;
            _popupMode = null;
            e.Handled = true;
            return;
        }

        if (e.Key == VirtualKey.Enter)
        {
            var shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            var ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            var sendMode = _host.Settings.Get(SettingKeys.SendKeyMode, "enter");
            var shouldSend = sendMode == "ctrlEnter" ? ctrl : !shift;
            if (shouldSend)
            {
                e.Handled = true;
                SendCurrent();
            }
        }
    }

    private async void OnComposerPaste(object sender, TextControlPasteEventArgs e)
    {
        if (_vm.Conversation is null)
        {
            return;
        }

        try
        {
            var data = Windows.ApplicationModel.DataTransfer.Clipboard.GetContent();
            if (!data.Contains(StandardDataFormats.Bitmap))
            {
                return;
            }

            e.Handled = true;
            var reference = await data.GetBitmapAsync();
            using var stream = await reference.OpenReadAsync();
            var decoder = await BitmapDecoder.CreateAsync(stream);
            using var pngStream = new InMemoryRandomAccessStream();
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, pngStream);
            var pixels = await decoder.GetPixelDataAsync();
            encoder.SetPixelData(
                decoder.BitmapPixelFormat,
                decoder.BitmapAlphaMode,
                decoder.PixelWidth,
                decoder.PixelHeight,
                decoder.DpiX,
                decoder.DpiY,
                pixels.DetachPixelData());
            await encoder.FlushAsync();

            var bytes = new byte[pngStream.Size];
            using var reader = new DataReader(pngStream.GetInputStreamAt(0));
            await reader.LoadAsync((uint)pngStream.Size);
            reader.ReadBytes(bytes);

            var saved = await _host.Attachments.SaveBytesAsync(
                _vm.Conversation.Id,
                $"paste-{DateTime.Now:HHmmss}.png",
                bytes,
                "image/png");
            _pendingAttachments.Add(saved);
            RefreshChips();
        }
        catch (Exception)
        {
        }
    }

    private async void OnAttachClicked(object sender, RoutedEventArgs e)
    {
        if (_vm.Conversation is null)
        {
            return;
        }

        var files = await _host.Dialogs.PickFilesAsync(_ownerWindow);
        foreach (var path in files)
        {
            try
            {
                var saved = await _host.Attachments.SaveFileAsync(_vm.Conversation.Id, path);
                _pendingAttachments.Add(saved);
            }
            catch (Exception ex)
            {
                _vm.StatusError = ex.Message;
            }
        }

        RefreshChips();
    }

    private void OnReferenceClicked(object sender, RoutedEventArgs e)
    {
        ShowReferencePopup("");
        ComposerBox.Focus(FocusState.Programmatic);
    }

    private void OnToolGroupsClicked(object sender, RoutedEventArgs e)
    {
        var flyout = new Flyout { Placement = FlyoutPlacementMode.TopEdgeAlignedLeft };
        var panel = new StackPanel
        {
            Spacing = 2,
            MinWidth = 188,
            RequestedTheme = _host.Theme.CurrentElementTheme,
        };
        panel.Children.Add(new TextBlock
        {
            Text = "本对话启用的工具组",
            FontSize = 12,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = _host.Theme.Brush("MochiTextSecondaryBrush"),
            Margin = new Thickness(2, 0, 2, 4),
        });
        panel.Children.Add(new Border
        {
            Height = 1,
            Background = _host.Theme.Brush("MochiBorderBrush"),
            Margin = new Thickness(0, 0, 0, 4),
        });

        var current = _vm.EnabledToolGroups;
        foreach (var (key, label, workOnly) in ToolGroups.All)
        {
            if (workOnly && _vm.Mode != AppMode.Work)
            {
                continue;
            }

            var toggle = new CheckBox
            {
                Content = new TextBlock
                {
                    Text = label,
                    FontSize = 13,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = _host.Theme.Brush("MochiTextBrush"),
                },
                IsChecked = current.Contains(key),
                MinHeight = 30,
                Padding = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            var capturedKey = key;
            toggle.Click += (_, _) =>
            {
                _vm.ToggleToolGroup(capturedKey, toggle.IsChecked == true);
                RefreshToolGroupsLabel();
            };
            panel.Children.Add(toggle);
        }

        flyout.Content = panel;
        flyout.ShowAt(ToolGroupsButton);
    }

    private void OnProviderSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressProviderChange || ProviderCombo.SelectedItem is not ProviderProfile profile)
        {
            return;
        }

        _vm.SetProvider(profile.Id);
    }

    private void OnSendClicked(object sender, RoutedEventArgs e) => SendCurrent();
    private async void OnStopClicked(object sender, RoutedEventArgs e) => await _vm.StopAsync();
    private void OnConfigureModelClicked(object sender, RoutedEventArgs e) => _host.Navigation.OpenSettings("models");
    private void OnDismissErrorClicked(object sender, RoutedEventArgs e) => _vm.StatusError = null;
    private void OnScrollToBottomClicked(object sender, RoutedEventArgs e)
    {
        _stickyBottom = true;
        ScrollToBottom();
    }

    private void OnScrollViewChanged(object sender, ScrollViewerViewChangedEventArgs e)
    {
        var remaining = MessageScroller.ScrollableHeight - MessageScroller.VerticalOffset;
        _stickyBottom = remaining <= 80;
        ScrollBottomButton.Visibility = _stickyBottom ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ScrollToBottom()
        => DispatcherQueue.TryEnqueue(() =>
            MessageScroller.ChangeView(null, MessageScroller.ScrollableHeight, null, disableAnimation: true));

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
        }
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (_vm.Conversation is null || !e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }

        try
        {
            var items = await e.DataView.GetStorageItemsAsync();
            foreach (var item in items)
            {
                if (File.Exists(item.Path))
                {
                    var saved = await _host.Attachments.SaveFileAsync(_vm.Conversation.Id, item.Path);
                    _pendingAttachments.Add(saved);
                }
            }

            RefreshChips();
        }
        catch (Exception ex)
        {
            _vm.StatusError = ex.Message;
        }
    }

    private async Task HandleApprovalAsync(string requestId, ApprovalDecision decision, ApprovalScope scope)
    {
        await _vm.ResolveApprovalAsync(requestId, decision, scope);
        RenderAllMessages();
    }

    private async Task HandleCardAnswerAsync(string requestId, string answerJson)
    {
        if (_vm.Conversation is null) return;
        try
        {
            await _host.Sessions.AnswerCardAsync(_vm.Conversation.Id, requestId, answerJson);
        }
        catch (Exception ex)
        {
            _vm.StatusError = ex.Message;
        }
    }

    private async Task HandleCardCancelAsync(string requestId)
    {
        if (_vm.Conversation is null) return;
        await _host.Sessions.CancelCardAsync(_vm.Conversation.Id, requestId);
    }

    private async Task HandleUndoAsync(int userSeq)
    {
        var text = await _vm.UndoAsync(userSeq);
        if (text is not null)
        {
            ComposerBox.Text = text;
            ComposerBox.SelectionStart = text.Length;
            RenderAllMessages();
        }
    }

    private async Task HandleForkAsync(int userSeq)
    {
        var fork = await _vm.ForkAsync(userSeq);
        if (fork is not null)
        {
            _host.Navigation.OpenConversation(fork.Id);
        }
    }

    private async Task HandleRegenerateAsync(int userSeq)
    {
        await _vm.RegenerateAsync(userSeq);
        RenderAllMessages();
    }

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (e.PropertyName is nameof(ChatViewModel.IsBusy) or nameof(ChatViewModel.StatusError))
            {
                RefreshBannerAndButtons();
            }
            else if (e.PropertyName is nameof(ChatViewModel.HarnessMode) or nameof(ChatViewModel.HarnessTodos))
            {
                RefreshHarnessBar();
            }
        });
    }

    private void OnAppEvent(AppEvent appEvent)
    {
        if (appEvent is DataChangedEvent { Kind: "providers" })
        {
            DispatcherQueue.TryEnqueue(RefreshProviders);
            return;
        }

        if (_vm.Conversation is null)
        {
            return;
        }

        switch (appEvent)
        {
            case MessageUpsertedEvent msg when msg.Message.ConversationId == _vm.Conversation.Id:
                DispatcherQueue.TryEnqueue(() => RenderAllMessages());
                break;

            case ConversationResetEvent reset when reset.ConversationId == _vm.Conversation.Id:
                DispatcherQueue.TryEnqueue(() => RenderAllMessages(forceFull: true));
                break;

            case ConversationChangedEvent changed when changed.Conversation.Id == _vm.Conversation.Id:
                DispatcherQueue.TryEnqueue(() =>
                {
                    _vm.RefreshConversationFromDb();
                    RefreshToolGroupsLabel();
                });
                break;

            case HarnessStateEvent harness when harness.ConversationId == _vm.Conversation.Id:
                DispatcherQueue.TryEnqueue(() => _vm.ApplyHarnessState(harness));
                break;
        }
    }

    private void OnThemeChanged() => DispatcherQueue.TryEnqueue(() => RenderAllMessages(forceFull: true));
}
