using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Mochi.App.Common;
using Mochi.App.Features.Chat;
using Mochi.Core.Domain;
using Mochi.Core.Storage;

namespace Mochi.App.Features.Daily;

public sealed partial class DailyShellView : UserControl
{
    private readonly AppHost _host;
    private readonly Window _ownerWindow;
    private readonly DailyShellViewModel _vm;
    private readonly ChatView _chatView;
    private readonly Debouncer _searchDebouncer;
    private bool _suppressPrimaryNav;
    private bool _suppressConvNav;
    private bool _disposed;
    private CapturesView? _capturesView;
    private NotesView? _notesView;
    private TodosView? _todosView;

    public DailyShellView(AppHost host, Window ownerWindow)
    {
        _host = host;
        _ownerWindow = ownerWindow;
        _searchDebouncer = new Debouncer(150, host.Dispatcher);
        _vm = new DailyShellViewModel(
            host.Conversations,
            host.Settings,
            host.Captures,
            host.Notes,
            host.Todos,
            host.Providers,
            host.Sessions,
            host.Events,
            host.Dispatcher);
        _chatView = new ChatView(host, ownerWindow, AppMode.Daily);

        InitializeComponent();

        _vm.PropertyChanged += OnViewModelPropertyChanged;
        _vm.ConversationsReloaded += OnConversationsReloaded;
        _vm.ModelStatusChanged += ApplyModelStatus;
        _host.Theme.ThemeChanged += OnThemeChanged;

        ApplyChrome();
        _vm.RefreshCounts();
        ApplyCounts();
        _vm.RefreshModelStatus();
        _vm.ReloadConversations();

        var initialSection = _host.Settings.Get(SettingKeys.DailySection, "chat");
        SelectSection(initialSection);
    }

    public DailyShellViewModel ViewModel => _vm;

    public void SelectSection(string section, string? itemId = null)
    {
        var previous = _vm.ActiveSection;
        _vm.ActiveSection = section;
        switch (section)
        {
            case "captures":
                _capturesView ??= new CapturesView(_host);
                _capturesView.Refresh();
                SectionHost.Content = _capturesView;
                if (!string.IsNullOrEmpty(itemId))
                {
                    _capturesView.SelectItem(itemId);
                }

                break;

            case "notes":
                _notesView ??= new NotesView(_host, _ownerWindow);
                _notesView.Refresh();
                SectionHost.Content = _notesView;
                if (!string.IsNullOrEmpty(itemId))
                {
                    _notesView.SelectItem(itemId);
                }

                break;

            case "todos":
                _todosView ??= new TodosView(_host);
                _todosView.Refresh();
                SectionHost.Content = _todosView;
                if (!string.IsNullOrEmpty(itemId))
                {
                    _todosView.SelectItem(itemId);
                }

                break;

            default:
                _vm.ActiveSection = "chat";
                var conv = _vm.EnsureActiveConversation();
                _chatView.LoadConversation(conv);
                SectionHost.Content = _chatView;
                if (previous != "chat" || _vm.ConversationsList.Count == 0)
                {
                    _vm.ReloadConversations();
                }

                break;
        }

        UpdateNavSelection();
        _vm.UpdateCanCreateNewChat();
    }

    public void CreateNewConversation()
    {
        if (_vm.IsActiveConversationEmpty())
        {
            _vm.ActiveSection = "chat";
            _chatView.LoadConversation(_host.Conversations.Get(_vm.ActiveConversationId!));
            SectionHost.Content = _chatView;
            UpdateNavSelection();
            _vm.UpdateCanCreateNewChat();
            _chatView.FocusInput();
            return;
        }

        var conv = _vm.CreateConversation();
        _vm.ActiveSection = "chat";
        _chatView.LoadConversation(conv);
        SectionHost.Content = _chatView;
        _vm.ReloadConversations();
        UpdateNavSelection();
        _vm.UpdateCanCreateNewChat();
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
        UpdateNavSelection();
        _vm.UpdateCanCreateNewChat();
    }

    public void OpenChatWithDraft(string text, IReadOnlyList<MessageReference>? references = null)
    {
        var conv = _vm.EnsureActiveConversation();
        _vm.ActiveConversationId = conv.Id;
        _vm.ActiveSection = "chat";
        _chatView.LoadConversation(conv);
        if (references is { Count: > 0 })
        {
            _chatView.AddPendingReferences(references);
        }

        _chatView.AppendDraftText(text);
        SectionHost.Content = _chatView;
        UpdateNavSelection();
        _vm.UpdateCanCreateNewChat();
    }

    public void DisposeSubscriptions()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _searchDebouncer.Dispose();
        _vm.PropertyChanged -= OnViewModelPropertyChanged;
        _vm.ConversationsReloaded -= OnConversationsReloaded;
        _vm.ModelStatusChanged -= ApplyModelStatus;
        _host.Theme.ThemeChanged -= OnThemeChanged;
        _chatView.DisposeSubscriptions();
        _capturesView?.DisposeSubscriptions();
        _notesView?.DisposeSubscriptions();
        _todosView?.DisposeSubscriptions();
        _vm.Dispose();
    }

    private void ApplyCounts()
    {
        CapturesCountText.Text = _vm.CapturesCount > 0 ? _vm.CapturesCount.ToString() : "";
        NotesCountText.Text = _vm.NotesCount > 0 ? _vm.NotesCount.ToString() : "";
        TodosCountText.Text = _vm.OpenTodosCount > 0 ? _vm.OpenTodosCount.ToString() : "";
    }

    private void ApplyModelStatus()
    {
        ModelStatusLabel.Text = _vm.ModelStatusLabel;
        ModelStatusDot.Background = _host.Theme.Brush(_vm.HasProvider ? "MochiSuccessBrush" : "MochiWarningBrush");
    }

    private void ApplyNewChatEnabled()
    {
        NewChatButton.IsEnabled = _vm.CanCreateNewChat;
        ToolTipService.SetToolTip(NewChatButton, _vm.CanCreateNewChat ? "新建日常对话" : "当前已是新对话");
    }

    private void OnConversationsReloaded()
    {
        EmptyConversationsText.Visibility = _vm.ConversationsList.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateNavSelection();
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

        Conversation? convTarget = _vm.ActiveSection == "chat" && _vm.ActiveConversationId is { } id
            ? _vm.ConversationsList.FirstOrDefault(c => c.Id == id)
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

    private void OnConversationRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (e.OriginalSource is not FrameworkElement { DataContext: Conversation conv } fe)
        {
            return;
        }

        var menu = BuildConversationMenu(conv);
        menu.ShowAt(fe, e.GetPosition(fe));
        e.Handled = true;
    }

    private MenuFlyout BuildConversationMenu(Conversation conv)
    {
        var menu = new MenuFlyout();

        var pinItem = new MenuFlyoutItem { Text = conv.Pinned ? "取消置顶" : "置顶对话" };
        pinItem.Click += (_, _) => _vm.TogglePinAndPublish(conv);
        menu.Items.Add(pinItem);

        var renameItem = new MenuFlyoutItem { Text = "重命名" };
        renameItem.Click += async (_, _) =>
        {
            if (XamlRoot is null) return;
            var next = await _host.Dialogs.ShowRenameAsync(XamlRoot, "重命名对话", conv.Title);
            if (next is not null)
            {
                _vm.RenameAndPublish(conv, next);
            }
        };
        menu.Items.Add(renameItem);

        var exportItem = new MenuFlyoutItem { Text = "导出 Markdown" };
        exportItem.Click += async (_, _) =>
        {
            try
            {
                var path = await _host.Dialogs.PickSaveFileAsync(_ownerWindow, AppUtilities.SanitizeFileName(conv.Title, "conversation") + ".md", "Markdown 文件", ".md");
                if (path is null) return;
                await File.WriteAllTextAsync(path, _vm.ExportMarkdown(conv));
            }
            catch (Exception ex)
            {
                if (XamlRoot is not null)
                {
                    await _host.Dialogs.AlertAsync(XamlRoot, "导出失败", ex.Message);
                }
            }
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

            var wasActive = _vm.ActiveConversationId == conv.Id;
            _vm.DeleteConversation(conv.Id);
            if (wasActive)
            {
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
        if (_suppressConvNav || ConversationListView.SelectedItem is not Conversation conv)
        {
            return;
        }

        OpenConversation(conv.Id);
    }

    private void OnNewChatClicked(object sender, RoutedEventArgs e) => CreateNewConversation();

    private void OnSearchChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        var query = sender.Text;
        _searchDebouncer.Schedule(() =>
        {
            _vm.SearchQuery = query;
            _vm.ReloadConversations();
        });
    }

    private void OnModelStatusClicked(object sender, RoutedEventArgs e) => _host.Navigation.OpenSettings("models");

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(DailyShellViewModel.CapturesCount)
                or nameof(DailyShellViewModel.NotesCount)
                or nameof(DailyShellViewModel.OpenTodosCount):
                ApplyCounts();
                break;
            case nameof(DailyShellViewModel.CanCreateNewChat):
                ApplyNewChatEnabled();
                break;
        }
    }

    private void ApplyChrome()
    {
        var isFluent = _host.Theme.Palette == ThemePalette.Fluent;
        ContentFrame.BorderThickness = isFluent ? new Thickness(1, 1, 0, 0) : new Thickness(0);
        ContentFrame.CornerRadius = isFluent ? new CornerRadius(8, 0, 0, 0) : new CornerRadius(0);
    }

    private void OnThemeChanged() => _host.Dispatcher.TryEnqueue(() =>
    {
        ApplyChrome();
        ApplyModelStatus();
    });
}
