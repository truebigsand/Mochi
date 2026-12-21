using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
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

        UpdateNavStyles();
        RefreshConversationList();
    }

    public void CreateNewConversation()
    {
        var conv = _vm.CreateConversation();
        _vm.ActiveSection = "chat";
        _chatView.LoadConversation(conv);
        SectionHost.Content = _chatView;
        UpdateNavStyles();
        RefreshConversationList();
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
        UpdateNavStyles();
        RefreshConversationList();
    }

    public void OpenChatWithDraft(string text)
    {
        var conv = _vm.EnsureActiveConversation();
        _vm.ActiveConversationId = conv.Id;
        _vm.ActiveSection = "chat";
        _chatView.LoadConversation(conv);
        _chatView.AppendDraftText(text);
        SectionHost.Content = _chatView;
        UpdateNavStyles();
        RefreshConversationList();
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

    private void RefreshConversationList()
    {
        ConversationListPanel.Children.Clear();
        var conversations = _vm.ListConversations();
        if (conversations.Count == 0)
        {
            ConversationListPanel.Children.Add(new TextBlock
            {
                Text = "暂无对话",
                FontSize = 12,
                Foreground = _host.Theme.Brush("MochiTextMutedBrush"),
                Margin = new Thickness(10, 12, 10, 0),
            });
            return;
        }

        foreach (var conv in conversations)
        {
            var isSelected = _vm.ActiveSection == "chat" && conv.Id == _vm.ActiveConversationId;
            var captured = conv;

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            if (captured.Pinned)
            {
                var pinIcon = new FontIcon
                {
                    Glyph = "\uE718",
                    FontSize = 11,
                    Margin = new Thickness(0, 0, 6, 0),
                    Foreground = _host.Theme.Brush("MochiTextMutedBrush"),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                row.Children.Add(pinIcon);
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

            var btn = new Button
            {
                Content = row,
                Style = Application.Current.Resources[isSelected ? "NavButtonActiveStyle" : "NavButtonStyle"] as Style,
                Padding = new Thickness(10, 6, 10, 6),
                ContextFlyout = BuildConversationMenu(captured),
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(btn, captured.Title);
            btn.Click += (_, _) => OpenConversation(captured.Id);
            ConversationListPanel.Children.Add(btn);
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

    private void UpdateNavStyles()
    {
        SetNavStyle(NavChatBtn, _vm.ActiveSection == "chat");
        SetNavStyle(NavCapturesBtn, _vm.ActiveSection == "captures");
        SetNavStyle(NavNotesBtn, _vm.ActiveSection == "notes");
        SetNavStyle(NavTodosBtn, _vm.ActiveSection == "todos");
    }

    private void SetNavStyle(Button btn, bool active)
    {
        btn.Style = Application.Current.Resources[active ? "NavButtonActiveStyle" : "NavButtonStyle"] as Style;
    }

    private void OnNavClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string section)
        {
            SelectSection(section);
        }
    }

    private void OnNewChatClicked(object sender, RoutedEventArgs e) => CreateNewConversation();
    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        _vm.SearchQuery = ConversationSearchBox.Text;
        RefreshConversationList();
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
                    break;

                case DataChangedEvent:
                    RefreshCounts();
                    break;
            }
        });
    }

    private void ApplyChrome()
    {
        var fluent = _host.Theme.Palette == ThemePalette.Fluent;
        SidebarPane.BorderThickness = fluent ? new Thickness(0) : new Thickness(0, 0, 1, 0);
        ContentFrame.CornerRadius = fluent ? new CornerRadius(8, 0, 0, 0) : new CornerRadius(0);
        ContentFrame.BorderThickness = fluent ? new Thickness(1, 1, 0, 0) : new Thickness(0);
    }

    private void OnThemeChanged() => DispatcherQueue.TryEnqueue(() =>
    {
        ApplyChrome();
        UpdateNavStyles();
        RefreshConversationList();
        RefreshModelStatus();
    });
}
