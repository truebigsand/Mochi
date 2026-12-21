using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Features.Chat;
using Mochi.App.Services;
using Mochi.Core.AI;
using Mochi.Core.Domain;
using Mochi.Core.Storage;

namespace Mochi.App.Features.Daily;

public sealed partial class DailyShellView : UserControl
{
    private readonly AppHost _host;
    private readonly Window _ownerWindow;
    private readonly DailyShellViewModel _vm;
    private readonly ChatView _chatView;
    private readonly Dictionary<string, ListViewItem> _convItems = new(StringComparer.Ordinal);
    private string _renderedListKey = "";
    private bool _suppressPrimaryNav;
    private bool _suppressConvNav;
    private CapturesView? _capturesView;
    private NotesView? _notesView;
    private TodosView? _todosView;

    public DailyShellView(AppHost host, Window ownerWindow)
    {
        _host = host;
        _ownerWindow = ownerWindow;
        _vm = new DailyShellViewModel(host);
        _chatView = new ChatView(host, ownerWindow, AppMode.Daily);

        InitializeComponent();

        _host.Events.Published += OnAppEvent;
        _host.Theme.ThemeChanged += OnThemeChanged;

        ApplyChrome();
        RefreshCounts();
        RefreshModelStatus();
        RefreshConversationList();

        var initialSection = _host.Settings.Get(SettingKeys.DailySection, "chat");
        SelectSection(initialSection);
    }

    public void SelectSection(string section)
    {
        _vm.ActiveSection = section;
        switch (section)
        {
            case "captures":
                _capturesView ??= new CapturesView(_host, _ownerWindow);
                _capturesView.Refresh();
                SectionHost.Content = _capturesView;
                break;

            case "notes":
                _notesView ??= new NotesView(_host, _ownerWindow);
                _notesView.Refresh();
                SectionHost.Content = _notesView;
                break;

            case "todos":
                _todosView ??= new TodosView(_host);
                _todosView.Refresh();
                SectionHost.Content = _todosView;
                break;

            default:
                _vm.ActiveSection = "chat";
                var conv = _vm.EnsureActiveConversation();
                _chatView.LoadConversation(conv);
                SectionHost.Content = _chatView;
                break;
        }

        RefreshConversationList();
        UpdateNavSelection();
        UpdateNewChatEnabled();
    }

    public void CreateNewConversation()
    {
        if (IsActiveConversationEmpty())
        {
            _vm.ActiveSection = "chat";
            _chatView.LoadConversation(_host.Conversations.Get(_vm.ActiveConversationId!));
            SectionHost.Content = _chatView;
            RefreshConversationList();
            UpdateNavSelection();
            UpdateNewChatEnabled();
            _chatView.FocusInput();
            return;
        }

        var conv = _vm.CreateConversation();
        _vm.ActiveSection = "chat";
        _chatView.LoadConversation(conv);
        SectionHost.Content = _chatView;
        RefreshConversationList();
        UpdateNavSelection();
        UpdateNewChatEnabled();
    }

    private bool IsActiveConversationEmpty()
        => _vm.ActiveConversationId is { } activeId
           && _host.Conversations.Get(activeId) is not null
           && _host.Conversations.GetMessages(activeId).Count == 0;

    private void UpdateNewChatEnabled()
    {
        var disable = _vm.ActiveSection == "chat" && IsActiveConversationEmpty();
        NewChatButton.IsEnabled = !disable;
        ToolTipService.SetToolTip(NewChatButton, disable ? "当前已是新对话" : "新建日常对话");
    }

    public void OpenConversation(string conversationId)
    {
        var conv = _host.Conversations.Get(conversationId);
        if (conv is null)
        {
            return;
        }

        _vm.ActiveConversationId = conv.Id;
        _vm.ActiveSection = "chat";
        _chatView.LoadConversation(conv);
        SectionHost.Content = _chatView;
        RefreshConversationList();
        UpdateNavSelection();
        UpdateNewChatEnabled();
    }

    public void OpenChatWithDraft(string text)
    {
        var conv = _vm.EnsureActiveConversation();
        _vm.ActiveConversationId = conv.Id;
        _vm.ActiveSection = "chat";
        _chatView.LoadConversation(conv);
        _chatView.AppendDraftText(text);
        SectionHost.Content = _chatView;
        RefreshConversationList();
        UpdateNavSelection();
        UpdateNewChatEnabled();
    }

    private void RefreshCounts()
    {
        _vm.RefreshCounts();
        CapturesCountText.Text = _vm.CapturesCount > 0 ? _vm.CapturesCount.ToString() : "";
        NotesCountText.Text = _vm.NotesCount > 0 ? _vm.NotesCount.ToString() : "";
        TodosCountText.Text = _vm.OpenTodosCount > 0 ? _vm.OpenTodosCount.ToString() : "";
    }

    private void RefreshModelStatus()
    {
        var label = _host.GetDefaultProviderLabel();
        ModelStatusLabel.Text = label ?? "未配置模型（点击设置）";
        ModelStatusDot.Background = _host.Theme.Brush(label is null ? "MochiWarningBrush" : "MochiSuccessBrush");
        _chatView.RefreshProviders();
    }

    private void RefreshConversationList(bool force = false)
    {
        var conversations = _vm.ListConversations();
        var listKey = string.Join("\n", conversations.Select(c => $"{c.Id}|{c.Pinned}|{c.Title}"));
        if (!force && listKey == _renderedListKey)
        {
            return;
        }

        _suppressConvNav = true;
        try
        {
            _renderedListKey = listKey;
            ConversationListView.Items.Clear();
            _convItems.Clear();

            if (conversations.Count == 0)
            {
                ConversationListView.Items.Add(new ListViewItem
                {
                    Content = new TextBlock
                    {
                        Text = "暂无对话",
                        FontSize = 12,
                        Foreground = _host.Theme.Brush("MochiTextMutedBrush"),
                    },
                    IsEnabled = false,
                });
                return;
            }

            foreach (var conv in conversations)
            {
                var captured = conv;
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                if (captured.Pinned)
                {
                    row.Children.Add(new FontIcon
                    {
                        Glyph = "\uE718",
                        FontSize = 11,
                        Margin = new Thickness(0, 0, 6, 0),
                        Foreground = _host.Theme.Brush("MochiTextMutedBrush"),
                        VerticalAlignment = VerticalAlignment.Center,
                    });
                }

                var titleText = new TextBlock
                {
                    Text = captured.Title,
                    FontSize = 13,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                Grid.SetColumn(titleText, 1);
                row.Children.Add(titleText);

                var item = new ListViewItem
                {
                    Tag = captured.Id,
                    Content = row,
                    MinHeight = 36,
                    Padding = new Thickness(12, 6, 12, 6),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    ContextFlyout = BuildConversationMenu(captured),
                };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(item, captured.Title);
                _convItems[captured.Id] = item;
                ConversationListView.Items.Add(item);
            }
        }
        finally
        {
            _suppressConvNav = false;
        }
    }

    private void UpdateNavSelection()
    {
        var primaryTarget = _vm.ActiveSection switch
        {
            "captures" => NavCapturesItem,
            "notes" => NavNotesItem,
            "todos" => NavTodosItem,
            _ => NavChatItem,
        };

        if (!ReferenceEquals(PrimaryNavView.SelectedItem, primaryTarget))
        {
            _suppressPrimaryNav = true;
            try
            {
                PrimaryNavView.SelectedItem = primaryTarget;
            }
            finally
            {
                _suppressPrimaryNav = false;
            }
        }

        ListViewItem? convTarget = _vm.ActiveSection == "chat"
                                   && _vm.ActiveConversationId is { } id
                                   && _convItems.TryGetValue(id, out var found)
            ? found
            : null;

        if (!ReferenceEquals(ConversationListView.SelectedItem, convTarget))
        {
            _suppressConvNav = true;
            try
            {
                ConversationListView.SelectedItem = convTarget;
            }
            finally
            {
                _suppressConvNav = false;
            }
        }
    }

    private MenuFlyout BuildConversationMenu(Conversation conv)
    {
        var menu = new MenuFlyout();

        var pinItem = new MenuFlyoutItem { Text = conv.Pinned ? "取消置顶" : "置顶对话" };
        pinItem.Click += (_, _) =>
        {
            var updated = conv with { Pinned = !conv.Pinned };
            _host.Conversations.Update(updated);
            _host.Events.Publish(new ConversationChangedEvent(updated));
        };
        menu.Items.Add(pinItem);

        var renameItem = new MenuFlyoutItem { Text = "重命名" };
        renameItem.Click += async (_, _) =>
        {
            if (XamlRoot is null) return;
            var next = await _host.Dialogs.ShowRenameAsync(XamlRoot, "重命名对话", conv.Title);
            if (next is not null)
            {
                var updated = conv with { Title = next };
                _host.Conversations.Update(updated);
                _host.Events.Publish(new ConversationChangedEvent(updated));
            }
        };
        menu.Items.Add(renameItem);

        var exportItem = new MenuFlyoutItem { Text = "导出 Markdown" };
        exportItem.Click += async (_, _) =>
        {
            var path = await _host.Dialogs.PickSaveFileAsync(_ownerWindow, conv.Title + ".md", "Markdown 文件", ".md");
            if (path is null) return;
            var md = SessionExporter.ToMarkdown(conv, _host.Conversations.GetMessages(conv.Id));
            await File.WriteAllTextAsync(path, md);
        };
        menu.Items.Add(exportItem);

        menu.Items.Add(new MenuFlyoutSeparator());

        var deleteItem = new MenuFlyoutItem { Text = "删除对话" };
        deleteItem.Click += async (_, _) =>
        {
            if (XamlRoot is null) return;
            if (!await _host.Dialogs.ConfirmAsync(XamlRoot, "删除对话", $"确定删除「{conv.Title}」及其全部消息吗？", "删除", "取消", danger: true))
            {
                return;
            }

            _host.Sessions.ForgetConversation(conv.Id);
            _host.Conversations.Delete(conv.Id);
            _host.Events.Publish(new ConversationDeletedEvent(conv.Id));
            if (_vm.ActiveConversationId == conv.Id)
            {
                _vm.ActiveConversationId = null;
                SelectSection("chat");
            }
        };
        menu.Items.Add(deleteItem);
        return menu;
    }

    private void OnPrimaryNavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_suppressPrimaryNav || args.SelectedItemContainer?.Tag is not string section)
        {
            return;
        }

        SelectSection(section);
    }

    private void OnConversationSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressConvNav || ConversationListView.SelectedItem is not ListViewItem item || item.Tag is not string convId)
        {
            return;
        }

        OpenConversation(convId);
    }

    private void OnNewChatClicked(object sender, RoutedEventArgs e) => CreateNewConversation();

    private void OnSearchChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        _vm.SearchQuery = sender.Text;
        RefreshConversationList();
        UpdateNavSelection();
    }

    private void OnModelStatusClicked(object sender, RoutedEventArgs e) => _host.Navigation.OpenSettings("models");

    private void OnAppEvent(AppEvent appEvent)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            switch (appEvent)
            {
                case ConversationChangedEvent or ConversationDeletedEvent:
                    RefreshConversationList();
                    UpdateNavSelection();
                    UpdateNewChatEnabled();
                    break;

                case MessageUpsertedEvent msg when msg.Message.ConversationId == _vm.ActiveConversationId:
                    UpdateNewChatEnabled();
                    break;

                case DataChangedEvent { Kind: "providers" }:
                    RefreshModelStatus();
                    break;

                case DataChangedEvent:
                    RefreshCounts();
                    break;
            }
        });
    }

    private void ApplyChrome()
    {
        var isFluent = _host.Theme.Palette == ThemePalette.Fluent;
        ContentFrame.BorderThickness = isFluent ? new Thickness(1, 1, 0, 0) : new Thickness(1, 0, 0, 0);
        ContentFrame.CornerRadius = isFluent ? new CornerRadius(8, 0, 0, 0) : new CornerRadius(0);
    }

    private void OnThemeChanged() => DispatcherQueue.TryEnqueue(() =>
    {
        ApplyChrome();
        RefreshConversationList(force: true);
        UpdateNavSelection();
        RefreshModelStatus();
    });
}
