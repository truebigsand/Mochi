using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Mochi.App.Common;
using Mochi.App.Features.Chat;
using Mochi.Core.Domain;
using Mochi.Core.Storage;

namespace Mochi.App.Features.Work;

public sealed partial class WorkShellView : UserControl
{
    private readonly AppHost _host;
    private readonly Window _ownerWindow;
    private readonly WorkShellViewModel _vm;
    private readonly ChatView _chatView;
    private readonly FilesPanel _filesPanel;
    private readonly AuditPanel _auditPanel;
    private readonly Debouncer _searchDebouncer;
    private BrowserPanel? _browserPanel;
    private bool _suppressWorkspaceChange;
    private bool _suppressNavSelection;
    private bool _suppressTabSelection;
    private bool _disposed;

    public event Action<bool>? RightPanelVisibilityChanged;

    public WorkShellView(AppHost host, Window ownerWindow)
    {
        _host = host;
        _ownerWindow = ownerWindow;
        _searchDebouncer = new Debouncer(150, host.Dispatcher);
        _vm = new WorkShellViewModel(
            host.Conversations,
            host.Settings,
            host.Workspaces,
            host.Providers,
            host.Sessions,
            host.Events,
            host.Dispatcher);
        _vm.LoadPreferences();

        _chatView = new ChatView(host, ownerWindow, AppMode.Work);
        _filesPanel = new FilesPanel(host);
        _auditPanel = new AuditPanel(host);

        InitializeComponent();

        ChatHost.Content = _chatView;
        _vm.PropertyChanged += OnViewModelPropertyChanged;
        _vm.ConversationsReloaded += SyncNavItems;
        _vm.ModelStatusChanged += ApplyModelStatus;
        _host.Theme.ThemeChanged += OnThemeChanged;

        RefreshWorkspaces();
        _vm.RefreshModelStatus();
        _vm.ReloadConversations();

        var conv = _vm.EnsureActiveConversation();
        OpenConversation(conv.Id);
        ApplyRightPanelVisibility();
        SelectRightTab(_vm.RightTab);
        SizeChanged += OnShellSizeChanged;
    }

    public WorkShellViewModel ViewModel => _vm;
    public bool IsRightPanelOpen => _vm.RightPanelOpen;

    public void ToggleRightPanel()
    {
        _vm.RightPanelOpen = !_vm.RightPanelOpen;
        ApplyRightPanelVisibility();
    }

    public void CreateNewConversation()
    {
        if (_vm.IsActiveConversationEmptyInCurrentWorkspace())
        {
            _vm.UpdateCanCreateNewChat();
            _chatView.FocusInput();
            return;
        }

        var conv = _vm.CreateConversation();
        OpenConversation(conv.Id);
    }

    public void OpenConversation(string conversationId)
    {
        var conv = _host.Conversations.Get(conversationId);
        if (conv is null) return;
        if (_vm.ActiveWorkspaceId is not null && conv.WorkspaceId != _vm.ActiveWorkspaceId)
        {
            _vm.ActiveWorkspaceId = conv.WorkspaceId;
            RefreshWorkspaces();
            _vm.ReloadConversations();
        }

        _vm.ActiveConversationId = conv.Id;
        _chatView.LoadConversation(conv);
        _auditPanel.SetConversation(conv.Id);
        _filesPanel.SetRoot(_vm.GetWorkingRoot());
        if (!_vm.ConversationsList.Any(c => c.Id == conv.Id))
        {
            _vm.ReloadConversations();
        }
        else
        {
            UpdateNavSelection();
        }

        _vm.UpdateCanCreateNewChat();
    }

    public void SelectRightTab(string tab)
    {
        _vm.RightTab = tab;
        switch (tab)
        {
            case "browser":
                _browserPanel ??= new BrowserPanel(Path.Combine(_host.DataRoot, "webview2"));
                RightTabContent.Content = _browserPanel;
                break;

            case "audit":
                _auditPanel.SetConversation(_vm.ActiveConversationId);
                RightTabContent.Content = _auditPanel;
                break;

            default:
                _vm.RightTab = "files";
                _filesPanel.SetRoot(_vm.GetWorkingRoot());
                RightTabContent.Content = _filesPanel;
                break;
        }

        UpdateRightTabSelection();
    }

    public void DisposeSubscriptions()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        SizeChanged -= OnShellSizeChanged;
        _searchDebouncer.Dispose();
        _vm.PropertyChanged -= OnViewModelPropertyChanged;
        _vm.ConversationsReloaded -= SyncNavItems;
        _vm.ModelStatusChanged -= ApplyModelStatus;
        _host.Theme.ThemeChanged -= OnThemeChanged;
        ClearNavItems();
        _chatView.DisposeSubscriptions();
        _filesPanel.DisposeSubscriptions();
        _auditPanel.DisposeSubscriptions();
        _browserPanel?.DisposeSubscriptions();
        _vm.Dispose();
    }

    private void ApplyRightPanelVisibility()
    {
        var open = _vm.RightPanelOpen;
        RightPanelHost.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        PanelSplitter.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        SplitterCol.Width = open ? new GridLength(6) : new GridLength(0);
        RightPanelCol.Width = open ? new GridLength(_vm.RightPanelWidth) : new GridLength(0);
        RightPanelVisibilityChanged?.Invoke(open);
    }

    private void RefreshWorkspaces()
    {
        _suppressWorkspaceChange = true;
        try
        {
            var items = new List<Workspace>
            {
                new("", "默认工作区", _host.Settings.GetDefaultWorkingDirectory(), 0),
            };
            items.AddRange(_vm.ListWorkspaces());
            WorkspaceCombo.ItemsSource = items;
            var target = items.FirstOrDefault(w => w.Id == (_vm.ActiveWorkspaceId ?? "")) ?? items[0];
            WorkspaceCombo.SelectedItem = target;
        }
        finally
        {
            _suppressWorkspaceChange = false;
        }
    }

    private void ApplyModelStatus()
    {
        ModelStatusLabel.Text = _vm.ModelStatusLabel;
        ModelStatusDot.Background = _host.Theme.Brush(_vm.HasProvider ? "MochiSuccessBrush" : "MochiWarningBrush");
    }

    private void ApplyNewChatEnabled()
    {
        NewChatButton.IsEnabled = _vm.CanCreateNewChat;
        ToolTipService.SetToolTip(NewChatButton, _vm.CanCreateNewChat ? "新建工作对话" : "当前已是新对话");
    }

    private void ClearNavItems()
    {
        foreach (var obj in NavView.MenuItems)
        {
            if (obj is NavigationViewItem navItem)
            {
                navItem.RightTapped -= OnNavItemRightTapped;
            }
        }

        NavView.MenuItems.Clear();
    }

    private void RemoveNavItemAt(int index)
    {
        if (NavView.MenuItems[index] is NavigationViewItem navItem)
        {
            navItem.RightTapped -= OnNavItemRightTapped;
        }

        NavView.MenuItems.RemoveAt(index);
    }

    private void SyncNavItems()
    {
        _suppressNavSelection = true;
        try
        {
            var items = _vm.ConversationsList;
            if (items.Count == 0)
            {
                ClearNavItems();
                return;
            }

            while (NavView.MenuItems.Count > items.Count)
            {
                RemoveNavItemAt(NavView.MenuItems.Count - 1);
            }

            for (var i = 0; i < items.Count; i++)
            {
                var conv = items[i];
                if (i < NavView.MenuItems.Count && NavView.MenuItems[i] is NavigationViewItem existing)
                {
                    existing.Tag = conv;
                    existing.Content = conv.Title;
                    existing.Icon = conv.Pinned ? new FontIcon { Glyph = "\uE718", FontSize = 12 } : null;
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(existing, conv.Title);
                }
                else
                {
                    var navItem = new NavigationViewItem
                    {
                        Tag = conv,
                        Content = conv.Title,
                        Icon = conv.Pinned ? new FontIcon { Glyph = "\uE718", FontSize = 12 } : null,
                    };
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(navItem, conv.Title);
                    navItem.RightTapped += OnNavItemRightTapped;
                    NavView.MenuItems.Add(navItem);
                }
            }
        }
        finally
        {
            _suppressNavSelection = false;
        }

        UpdateNavSelection();
    }

    private void UpdateNavSelection()
    {
        NavigationViewItem? target = null;
        if (_vm.ActiveConversationId is { } id)
        {
            foreach (var obj in NavView.MenuItems)
            {
                if (obj is NavigationViewItem item && item.Tag is Conversation c && c.Id == id)
                {
                    target = item;
                    break;
                }
            }
        }

        if (ReferenceEquals(NavView.SelectedItem, target))
        {
            return;
        }

        _suppressNavSelection = true;
        try
        {
            NavView.SelectedItem = target;
        }
        finally
        {
            _suppressNavSelection = false;
        }
    }

    private void OnNavItemRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not NavigationViewItem { Tag: Conversation conv } item)
        {
            return;
        }

        var menu = BuildConversationMenu(conv);
        menu.ShowAt(item, e.GetPosition(item));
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
            if (!await _host.Dialogs.ConfirmAsync(XamlRoot, "删除对话", $"确定删除「{conv.Title}」吗？", "删除", "取消", danger: true))
            {
                return;
            }

            var wasActive = _vm.ActiveConversationId == conv.Id;
            _vm.DeleteConversation(conv.Id);
            if (wasActive)
            {
                OpenConversation(_vm.EnsureActiveConversation().Id);
            }
        };
        menu.Items.Add(deleteItem);
        return menu;
    }

    private void UpdateRightTabSelection()
    {
        var target = _vm.RightTab switch
        {
            "browser" => TabBrowserItem,
            "audit" => TabAuditItem,
            _ => TabFilesItem,
        };
        if (ReferenceEquals(RightTabBar.SelectedItem, target))
        {
            return;
        }

        _suppressTabSelection = true;
        try
        {
            RightTabBar.SelectedItem = target;
        }
        finally
        {
            _suppressTabSelection = false;
        }
    }

    private void OnNavLoaded(object sender, RoutedEventArgs e)
    {
        _host.Theme.ApplyNavigationChrome(NavView);
        UpdateNavSelection();
    }

    private void OnNavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_suppressNavSelection || args.SelectedItemContainer?.Tag is not Conversation conv)
        {
            return;
        }

        OpenConversation(conv.Id);
    }

    private void OnRightTabSelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (_suppressTabSelection || sender.SelectedItem?.Tag is not string tab)
        {
            return;
        }

        SelectRightTab(tab);
    }

    private void OnWorkspaceSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressWorkspaceChange || WorkspaceCombo.SelectedItem is not Workspace ws) return;
        var conv = _vm.SwitchWorkspaceAndEnsureConversation(string.IsNullOrEmpty(ws.Id) ? null : ws.Id);
        OpenConversation(conv.Id);
    }

    private async void OnAddWorkspaceClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var folder = await _host.Dialogs.PickFolderAsync(_ownerWindow);
            if (string.IsNullOrWhiteSpace(folder)) return;
            var created = _vm.AddWorkspace(folder);
            RefreshWorkspaces();
            var conv = _vm.SwitchWorkspaceAndEnsureConversation(created.Id);
            OpenConversation(conv.Id);
        }
        catch (Exception ex)
        {
            if (XamlRoot is not null)
            {
                await _host.Dialogs.AlertAsync(XamlRoot, "添加工作区失败", ex.Message);
            }
        }
    }

    private double MaxRightPanelWidth()
        => ActualWidth > 0 ? Math.Max(280, Math.Min(620, ActualWidth - 240 - 400)) : 620;

    private void OnShellSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_vm.RightPanelOpen && RightPanelCol.ActualWidth > MaxRightPanelWidth())
        {
            var clamped = MaxRightPanelWidth();
            RightPanelCol.Width = new GridLength(clamped);
        }
    }

    private void OnSplitterDragDelta(double horizontalChange)
    {
        var next = Math.Clamp(RightPanelCol.ActualWidth - horizontalChange, 280, MaxRightPanelWidth());
        RightPanelCol.Width = new GridLength(next);
    }

    private void OnSplitterDragCompleted() => _vm.RightPanelWidth = RightPanelCol.ActualWidth;

    private void OnSplitterDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        RightPanelCol.Width = new GridLength(360);
        _vm.RightPanelWidth = 360;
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
        if (e.PropertyName == nameof(WorkShellViewModel.CanCreateNewChat))
        {
            ApplyNewChatEnabled();
        }
    }

    private void OnThemeChanged() => _host.Dispatcher.TryEnqueue(() =>
    {
        _host.Theme.ApplyNavigationChrome(NavView);
        PanelSplitter.RefreshVisual();
        ApplyModelStatus();
    });
}
