using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Mochi.App.Features.Chat;
using Mochi.App.Services;
using Mochi.Core.AI;
using Mochi.Core.Domain;

namespace Mochi.App.Features.Work;

public sealed partial class WorkShellView : UserControl
{
    private readonly AppHost _host;
    private readonly Window _ownerWindow;
    private readonly WorkShellViewModel _vm;
    private readonly ChatView _chatView;
    private readonly FilesPanel _filesPanel;
    private readonly AuditPanel _auditPanel;
    private BrowserPanel? _browserPanel;
    private bool _suppressWorkspaceChange;

    public event Action<bool>? RightPanelVisibilityChanged;

    public bool IsRightPanelOpen => _vm.RightPanelOpen;

    public void ToggleRightPanel()
    {
        _vm.RightPanelOpen = !_vm.RightPanelOpen;
        ApplyRightPanelVisibility();
    }

    public WorkShellView(AppHost host, Window ownerWindow)
    {
        _host = host;
        _ownerWindow = ownerWindow;
        _vm = new WorkShellViewModel(host);
        _vm.LoadPreferences();

        _chatView = new ChatView(host, ownerWindow, AppMode.Work);
        _filesPanel = new FilesPanel(host);
        _auditPanel = new AuditPanel(host);

        InitializeComponent();

        ChatHost.Content = _chatView;
        _host.Events.Published += OnAppEvent;
        _host.Theme.ThemeChanged += OnThemeChanged;

        ApplyChrome();
        RefreshWorkspaces();
        RefreshModelStatus();
        RefreshConversationList();

        var conv = _vm.EnsureActiveConversation();
        OpenConversation(conv.Id);
        ApplyRightPanelVisibility();
        SelectRightTab(_vm.RightTab);
    }

    public void CreateNewConversation()
    {
        var conv = _vm.CreateConversation();
        OpenConversation(conv.Id);
    }

    public void OpenConversation(string conversationId)
    {
        var conv = _host.Conversations.Get(conversationId);
        if (conv is null) return;
        _vm.ActiveConversationId = conv.Id;
        _chatView.LoadConversation(conv);
        _auditPanel.SetConversation(conv.Id);
        _filesPanel.SetRoot(_vm.GetWorkingRoot());
        RefreshConversationList();
    }

    public void SelectRightTab(string tab)
    {
        _vm.RightTab = tab;
        switch (tab)
        {
            case "browser":
                _browserPanel ??= new BrowserPanel();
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

        UpdateRightTabStyles();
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
        var list = _vm.ListConversations();
        if (list.Count == 0)
        {
            ConversationListPanel.Children.Add(new TextBlock
            {
                Text = "暂无工作对话",
                FontSize = 12,
                Foreground = _host.Theme.Brush("MochiTextMutedBrush"),
                Margin = new Thickness(10, 12, 10, 0),
            });
            return;
        }

        foreach (var conv in list)
        {
            var captured = conv;
            var isSelected = captured.Id == _vm.ActiveConversationId;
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
            if (!await _host.Dialogs.ConfirmAsync(XamlRoot, "删除对话", $"确定删除「{conv.Title}」吗？", "删除", "取消", danger: true))
            {
                return;
            }

            _host.Sessions.ForgetConversation(conv.Id);
            _host.Conversations.Delete(conv.Id);
            _host.Events.Publish(new ConversationDeletedEvent(conv.Id));
            if (_vm.ActiveConversationId == conv.Id)
            {
                _vm.ActiveConversationId = null;
                OpenConversation(_vm.EnsureActiveConversation().Id);
            }
        };
        menu.Items.Add(deleteItem);
        return menu;
    }

    private void UpdateRightTabStyles()
    {
        TabFilesBtn.Style = Application.Current.Resources[_vm.RightTab == "files" ? "SegmentButtonActiveStyle" : "SegmentButtonStyle"] as Style;
        TabBrowserBtn.Style = Application.Current.Resources[_vm.RightTab == "browser" ? "SegmentButtonActiveStyle" : "SegmentButtonStyle"] as Style;
        TabAuditBtn.Style = Application.Current.Resources[_vm.RightTab == "audit" ? "SegmentButtonActiveStyle" : "SegmentButtonStyle"] as Style;
    }

    private void OnWorkspaceSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressWorkspaceChange || WorkspaceCombo.SelectedItem is not Workspace ws) return;
        _vm.ActiveWorkspaceId = string.IsNullOrEmpty(ws.Id) ? null : ws.Id;
        _filesPanel.SetRoot(_vm.GetWorkingRoot());
        RefreshConversationList();
    }

    private async void OnAddWorkspaceClicked(object sender, RoutedEventArgs e)
    {
        var folder = await _host.Dialogs.PickFolderAsync(_ownerWindow);
        if (string.IsNullOrWhiteSpace(folder)) return;
        var created = _host.Workspaces.Add(Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar)), folder);
        _vm.ActiveWorkspaceId = created.Id;
        RefreshWorkspaces();
        _filesPanel.SetRoot(created.RootPath);
        RefreshConversationList();
    }

    private void OnSplitterDragDelta(double horizontalChange)
    {
        var next = Math.Clamp(RightPanelCol.ActualWidth - horizontalChange, 280, 620);
        RightPanelCol.Width = new GridLength(next);
    }

    private void OnSplitterDragCompleted()
    {
        _vm.RightPanelWidth = RightPanelCol.ActualWidth;
    }

    private void OnSplitterDoubleTapped(object sender, Microsoft.UI.Xaml.Input.DoubleTappedRoutedEventArgs e)
    {
        RightPanelCol.Width = new GridLength(360);
        _vm.RightPanelWidth = 360;
    }

    private void OnRightTabClicked(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string tab)
        {
            SelectRightTab(tab);
        }
    }

    private void OnNewChatClicked(object sender, RoutedEventArgs e) => CreateNewConversation();
    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        _vm.SearchQuery = SearchBox.Text;
        RefreshConversationList();
    }

    private void OnModelStatusClicked(object sender, RoutedEventArgs e) => _host.Navigation.OpenSettings("models");

    private void OnAppEvent(AppEvent appEvent)
    {
        if (appEvent is ConversationChangedEvent or ConversationDeletedEvent)
        {
            DispatcherQueue.TryEnqueue(RefreshConversationList);
        }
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
        UpdateRightTabStyles();
        PanelSplitter.RefreshVisual();
        RefreshConversationList();
        RefreshModelStatus();
        _auditPanel.Refresh();
    });
}
