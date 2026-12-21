using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Mochi.App.Common;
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
    private readonly ILogger<ChatView>? _logger;
    private readonly Debouncer _popupDebouncer;
    private readonly List<MessageReference> _pendingRefs = [];
    private readonly List<AttachmentInput> _pendingAttachments = [];
    private Action? _firstPopupAction;
    private bool _stickyBottom = true;
    private bool _suppressProviderChange;
    private bool _suppressComposerChange;
    private bool _disposed;

    public ChatView(AppHost host, Window ownerWindow, AppMode mode)
    {
        _host = host;
        _ownerWindow = ownerWindow;
        _logger = host.Services.GetService<ILogger<ChatView>>();
        _popupDebouncer = new Debouncer(150, host.Dispatcher);
        _vm = new ChatViewModel(
            mode,
            host.Conversations,
            host.Providers,
            host.Sessions,
            host.Events,
            host.Dispatcher);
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
        MessagesRepeater.MaxWidth = maxWidth;
        ComposerOuter.MaxWidth = maxWidth;
        MessagesRepeater.ItemsSource = _vm.Messages;
        MessagesRepeater.ElementPrepared += OnMessageElementPrepared;
        MessagesRepeater.ElementClearing += OnMessageElementClearing;

        _vm.PropertyChanged += OnViewModelPropertyChanged;
        _vm.ProvidersChanged += RefreshProviders;
        _vm.MessageUpdatedInPlace += OnMessageUpdatedInPlace;
        Unloaded += (_, _) => SaveCurrentDraft();

        BuildEmptyState();
        RefreshProviders();
        RefreshBannerAndButtons();
        UpdateEmptyStateVisibility();
    }

    public ChatViewModel ViewModel => _vm;

    public void LoadConversation(Conversation? conversation)
    {
        SaveCurrentDraft();
        _renderer.ResetTransientState();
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

        _stickyBottom = true;
        RefreshChips();
        RefreshProviders();
        RefreshToolGroupsLabel();
        RefreshHarnessBar();
        RefreshBannerAndButtons();
        UpdateEmptyStateVisibility();
        if (!_vm.IsEmpty)
        {
            ScrollToBottom();
        }
    }

    public void FocusInput() => ComposerBox.Focus(FocusState.Programmatic);

    public void AddPendingReferences(IReadOnlyList<MessageReference> references)
    {
        var added = false;
        foreach (var reference in references)
        {
            if (!_pendingRefs.Any(r => string.Equals(r.Kind, reference.Kind, StringComparison.OrdinalIgnoreCase) && r.Id == reference.Id))
            {
                _pendingRefs.Add(reference);
                added = true;
            }
        }

        if (added)
        {
            RefreshChips();
            SaveCurrentDraft();
        }
    }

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
            var targetId = _vm.SelectedProviderId ?? _vm.GetDefaultProviderId();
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
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        MessagesRepeater.ElementPrepared -= OnMessageElementPrepared;
        MessagesRepeater.ElementClearing -= OnMessageElementClearing;
        _vm.PropertyChanged -= OnViewModelPropertyChanged;
        _vm.ProvidersChanged -= RefreshProviders;
        _vm.MessageUpdatedInPlace -= OnMessageUpdatedInPlace;
        _popupDebouncer.Dispose();
        _vm.Dispose();
    }

    private void OnMessageElementPrepared(ItemsRepeater sender, ItemsRepeaterElementPreparedEventArgs args)
    {
        if (args.Element is not Border host || args.Index < 0 || args.Index >= _vm.Messages.Count)
        {
            return;
        }

        var maxWidth = _vm.Mode == AppMode.Work ? 1040.0 : 820.0;
        host.Child = _renderer.Render(_vm.Messages[args.Index], maxWidth);
    }

    private void OnMessageElementClearing(ItemsRepeater sender, ItemsRepeaterElementClearingEventArgs args)
    {
        if (args.Element is Border host)
        {
            host.Child = null;
        }
    }

    private void OnMessageUpdatedInPlace()
    {
        if (_stickyBottom)
        {
            ScrollToBottom();
        }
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

    private void BuildEmptyState()
    {
        EmptyStatePanel.Children.Clear();
        var isWork = _vm.Mode == AppMode.Work;

        EmptyStatePanel.Children.Add(new TextBlock
        {
            Text = isWork ? "工作区已就绪" : "今天想处理什么？",
            FontSize = 22,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = _host.Theme.Brush("MochiTextBrush"),
            HorizontalAlignment = HorizontalAlignment.Center,
        });

        EmptyStatePanel.Children.Add(new TextBlock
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

        EmptyStatePanel.Children.Add(grid);
    }

    private void UpdateEmptyStateVisibility()
    {
        EmptyStatePanel.Visibility = _vm.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        MessagesRepeater.Visibility = _vm.IsEmpty ? Visibility.Collapsed : Visibility.Visible;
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
        ToolGroupsLabel.Text = $"工具 ({_vm.EnabledToolGroups.Count})";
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

        ChipScroll.Visibility = ChipRow.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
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
        _popupDebouncer.Cancel();
        PopupHost.Visibility = Visibility.Collapsed;
        _firstPopupAction = null;
        _vm.Drafts.Clear(_vm.Conversation.Id);
        RefreshChips();

        _stickyBottom = true;
        await _vm.SendAsync(text, refs, atts);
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
            var q = text[1..].Trim();
            _popupDebouncer.Schedule(() => ShowSlashPopup(q));
        }
        else if (TryFindActiveAtToken(text, ComposerBox.SelectionStart, out _, out _, out var query))
        {
            _popupDebouncer.Schedule(() => ShowReferencePopup(query));
        }
        else
        {
            _popupDebouncer.Cancel();
            PopupHost.Visibility = Visibility.Collapsed;
            _firstPopupAction = null;
        }
    }

    private static bool TryFindActiveAtToken(string text, int caret, out int start, out int end, out string query)
    {
        start = -1;
        end = caret;
        query = "";
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var pos = Math.Clamp(caret, 0, text.Length);
        var scan = pos - 1;
        while (scan >= 0 && !char.IsWhiteSpace(text[scan]))
        {
            if (text[scan] == '@')
            {
                if (scan == 0 || char.IsWhiteSpace(text[scan - 1]))
                {
                    start = scan;
                    end = pos;
                    query = text[(scan + 1)..pos];
                    return true;
                }

                return false;
            }

            scan--;
        }

        return false;
    }

    private void ShowSlashPopup(string query)
    {
        PopupListPanel.Children.Clear();
        _firstPopupAction = null;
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
            void ApplySlash()
            {
                _suppressComposerChange = true;
                ComposerBox.Text = captured.Prompt;
                ComposerBox.SelectionStart = ComposerBox.Text.Length;
                _suppressComposerChange = false;
                PopupHost.Visibility = Visibility.Collapsed;
                _firstPopupAction = null;
                ComposerBox.Focus(FocusState.Programmatic);
            }

            _firstPopupAction ??= ApplySlash;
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
            btn.Click += (_, _) => ApplySlash();
            PopupListPanel.Children.Add(btn);
        }

        PopupHost.Visibility = Visibility.Visible;
    }

    private void ShowReferencePopup(string query)
    {
        PopupListPanel.Children.Clear();
        _firstPopupAction = null;
        var refs = new List<(string Label, MessageReference Ref)>();

        foreach (var c in _host.Captures.Search(query, 4))
        {
            var rawTitle = !string.IsNullOrWhiteSpace(c.Text)
                ? c.Text
                : (!string.IsNullOrWhiteSpace(c.AttachmentName)
                    ? c.AttachmentName!
                    : (string.IsNullOrWhiteSpace(c.AttachmentPath) ? "未命名速记" : Path.GetFileName(c.AttachmentPath)));
            var title = rawTitle.ReplaceLineEndings(" ").Trim();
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
            void ApplyRef()
            {
                var currentText = ComposerBox.Text;
                if (TryFindActiveAtToken(currentText, ComposerBox.SelectionStart, out var start, out var end, out _))
                {
                    _suppressComposerChange = true;
                    ComposerBox.Text = currentText[..start] + currentText[end..];
                    ComposerBox.SelectionStart = Math.Clamp(start, 0, ComposerBox.Text.Length);
                    _suppressComposerChange = false;
                }

                if (!_pendingRefs.Any(r => r.Kind == captured.Kind && r.Id == captured.Id))
                {
                    _pendingRefs.Add(captured);
                    RefreshChips();
                }

                SaveCurrentDraft();
                PopupHost.Visibility = Visibility.Collapsed;
                _firstPopupAction = null;
                ComposerBox.Focus(FocusState.Programmatic);
            }

            _firstPopupAction ??= ApplyRef;
            var btn = new Button
            {
                Content = label,
                Style = Application.Current.Resources["NavButtonStyle"] as Style,
                Padding = new Thickness(8, 6, 8, 6),
                FontSize = 13,
            };
            btn.Click += (_, _) => ApplyRef();
            PopupListPanel.Children.Add(btn);
        }

        PopupHost.Visibility = Visibility.Visible;
    }

    private void OnComposerKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape && PopupHost.Visibility == Visibility.Visible)
        {
            _popupDebouncer.Cancel();
            PopupHost.Visibility = Visibility.Collapsed;
            _firstPopupAction = null;
            e.Handled = true;
            return;
        }

        if (e.Key == VirtualKey.Enter)
        {
            if (PopupHost.Visibility == Visibility.Visible && _firstPopupAction is { } accept)
            {
                e.Handled = true;
                _popupDebouncer.Cancel();
                accept();
                return;
            }

            var shift = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            var ctrl = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            var sendMode = _host.Settings.Get(SettingKeys.SendKeyMode, "enter");
            var shouldSend = sendMode == "ctrlEnter" ? ctrl : !shift && !ctrl;
            if (shouldSend)
            {
                e.Handled = true;
                SendCurrent();
            }
        }
    }

    private async void OnComposerPaste(object sender, TextControlPasteEventArgs e)
    {
        if (_vm.Conversation?.Id is not { } targetConvId)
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
                targetConvId,
                $"paste-{DateTime.Now:HHmmss}.png",
                bytes,
                "image/png");
            AddSavedAttachment(targetConvId, saved);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "粘贴剪贴板图片失败。");
        }
    }

    private async void OnAttachClicked(object sender, RoutedEventArgs e)
    {
        if (_vm.Conversation?.Id is not { } targetConvId)
        {
            return;
        }

        var files = await _host.Dialogs.PickFilesAsync(_ownerWindow);
        foreach (var path in files)
        {
            try
            {
                var saved = await _host.Attachments.SaveFileAsync(targetConvId, path);
                AddSavedAttachment(targetConvId, saved);
            }
            catch (Exception ex)
            {
                if (_vm.Conversation?.Id == targetConvId)
                {
                    _vm.StatusError = ex.Message;
                }
            }
        }
    }

    private void AddSavedAttachment(string targetConvId, AttachmentInput saved)
    {
        if (_vm.Conversation?.Id == targetConvId)
        {
            _pendingAttachments.Add(saved);
            RefreshChips();
        }
        else
        {
            _vm.Drafts.Get(targetConvId).Attachments.Add(saved);
        }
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
        if (_vm.Conversation?.Id is not { } targetConvId || !e.DataView.Contains(StandardDataFormats.StorageItems))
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
                    var saved = await _host.Attachments.SaveFileAsync(targetConvId, item.Path);
                    AddSavedAttachment(targetConvId, saved);
                }
            }
        }
        catch (Exception ex)
        {
            if (_vm.Conversation?.Id == targetConvId)
            {
                _vm.StatusError = ex.Message;
            }
        }
    }

    private Task HandleApprovalAsync(string requestId, ApprovalDecision decision, ApprovalScope scope)
        => _vm.ResolveApprovalAsync(requestId, decision, scope);

    private Task HandleCardAnswerAsync(string requestId, string answerJson)
        => _vm.AnswerCardAsync(requestId, answerJson);

    private Task HandleCardCancelAsync(string requestId)
        => _vm.CancelCardAsync(requestId);

    private async Task HandleUndoAsync(int userSeq)
    {
        var text = await _vm.UndoAsync(userSeq);
        if (text is not null)
        {
            ComposerBox.Text = text;
            ComposerBox.SelectionStart = text.Length;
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

    private Task HandleRegenerateAsync(int userSeq)
        => _vm.RegenerateAsync(userSeq);

    private void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        _host.Dispatcher.TryEnqueue(() =>
        {
            switch (e.PropertyName)
            {
                case nameof(ChatViewModel.IsBusy) or nameof(ChatViewModel.StatusError):
                    RefreshBannerAndButtons();
                    break;
                case nameof(ChatViewModel.HarnessMode) or nameof(ChatViewModel.HarnessTodos):
                    RefreshHarnessBar();
                    break;
                case nameof(ChatViewModel.IsEmpty):
                    UpdateEmptyStateVisibility();
                    break;
                case nameof(ChatViewModel.Conversation):
                    RefreshToolGroupsLabel();
                    break;
            }
        });
    }
}
