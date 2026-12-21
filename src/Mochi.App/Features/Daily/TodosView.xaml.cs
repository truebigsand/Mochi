using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Mochi.App.Common;
using Windows.System;
using Windows.UI.Text;

namespace Mochi.App.Features.Daily;

public sealed partial class TodosView : UserControl
{
    private readonly AppHost _host;
    private readonly Debouncer _searchDebouncer;
    private readonly bool _ready;
    private bool _suppressFilters;

    public TodosView(AppHost host)
    {
        _host = host;
        _searchDebouncer = new Debouncer(150, host.Dispatcher);
        ViewModel = new TodosViewModel(
            host.Todos,
            host.Notes,
            host.Events,
            host.Clipboard,
            host.Dialogs,
            host.Navigation,
            host.Dispatcher,
            host.Services.GetService<ILogger<TodosViewModel>>());
        InitializeComponent();
        ViewModel.TagsRefreshed += SyncTagCombo;
        _ready = true;
        Refresh();
    }

    public TodosViewModel ViewModel { get; }

    public void Refresh()
    {
        if (!_ready) return;
        _suppressFilters = true;
        try
        {
            ViewModel.Refresh();
            SyncTagCombo();
        }
        finally
        {
            _suppressFilters = false;
        }
    }

    public void DisposeSubscriptions()
    {
        ViewModel.TagsRefreshed -= SyncTagCombo;
        _searchDebouncer.Dispose();
        ViewModel.Dispose();
    }

    public void SelectItem(string todoId)
    {
        var item = ViewModel.Items.FirstOrDefault(r => r.Id == todoId);
        if (item is not null)
        {
            TodoListView.ScrollIntoView(item);
        }
    }

    private void SyncTagCombo()
    {
        var previous = _suppressFilters;
        _suppressFilters = true;
        try
        {
            var target = ViewModel.SelectedTag;
            var resolved = ViewModel.AvailableTags.Contains(target)
                ? target
                : TodosViewModel.AllTagsOption;
            if (TagFilterCombo.SelectedItem as string != resolved)
            {
                TagFilterCombo.SelectedItem = resolved;
            }
        }
        finally
        {
            _suppressFilters = previous;
        }
    }

    private void SyncStatusCombo(string tag)
    {
        _suppressFilters = true;
        try
        {
            foreach (var obj in StatusFilterCombo.Items)
            {
                if (obj is ComboBoxItem item && item.Tag as string == tag)
                {
                    StatusFilterCombo.SelectedItem = item;
                    break;
                }
            }
        }
        finally
        {
            _suppressFilters = false;
        }
    }

    private void OnContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (args.InRecycleQueue || args.Item is not TodoRowViewModel row || args.ItemContainer.ContentTemplateRoot is not Border border)
        {
            return;
        }

        if (border.FindName("TitleText") is TextBlock titleText)
        {
            titleText.Foreground = _host.Theme.Brush(row.IsDone ? "MochiTextMutedBrush" : "MochiTextBrush");
            titleText.TextDecorations = row.IsDone ? TextDecorations.Strikethrough : TextDecorations.None;
        }

        if (border.FindName("DueBadge") is Border dueBadge && border.FindName("DueText") is TextBlock dueText)
        {
            var (bgKey, fgKey) = row.DueKind switch
            {
                "danger" => ("MochiDangerSoftBrush", "MochiDangerBrush"),
                "warning" => ("MochiWarningSoftBrush", "MochiWarningBrush"),
                "info" => ("MochiInfoSoftBrush", "MochiInfoBrush"),
                _ => ("MochiSurfaceAltBrush", "MochiTextMutedBrush"),
            };
            dueBadge.Background = _host.Theme.Brush(bgKey);
            dueText.Foreground = _host.Theme.Brush(fgKey);
        }
    }

    private void AddCurrent()
    {
        if (ViewModel.TryAdd(NewTitleBox.Text, NewDueDatePicker.Date, NewTagsBox.Text, NewDetailsBox.Text))
        {
            NewTitleBox.Text = "";
            NewDueDatePicker.Date = null;
            NewTagsBox.Text = "";
            NewDetailsBox.Text = "";
            SyncTagCombo();
        }
    }

    private async Task ShowEditDialogAsync(TodoRowViewModel row)
    {
        if (XamlRoot is null) return;
        var titleBox = new TextBox
        {
            Text = row.Title,
            PlaceholderText = "待办标题（必填）",
            MinWidth = 420,
        };
        var detailsBox = new TextBox
        {
            Text = row.Details,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 88,
            MaxHeight = 200,
            PlaceholderText = "备注或子步骤（可选）",
        };
        ScrollViewer.SetVerticalScrollBarVisibility(detailsBox, ScrollBarVisibility.Auto);
        var datePicker = new CalendarDatePicker
        {
            Header = "截止日期",
            PlaceholderText = "无截止日期",
            Date = row.Item.DueAt is { } ms ? DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime().Date : null,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var quickDateRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        quickDateRow.Children.Add(MakeQuickButton("今天", () => datePicker.Date = DateTime.Today));
        quickDateRow.Children.Add(MakeQuickButton("明天", () => datePicker.Date = DateTime.Today.AddDays(1)));
        quickDateRow.Children.Add(MakeQuickButton("下周", () => datePicker.Date = DateTime.Today.AddDays(7)));
        quickDateRow.Children.Add(MakeQuickButton("清除", () => datePicker.Date = null));

        var tagsBox = new TextBox
        {
            Text = row.Item.Tags ?? "",
            PlaceholderText = "标签（逗号分隔，可选）",
        };
        var doneBox = new CheckBox
        {
            Content = "标记为已完成",
            IsChecked = row.IsDone,
        };
        var errorText = new TextBlock
        {
            FontSize = 12,
            Foreground = _host.Theme.Brush("MochiDangerBrush"),
            Visibility = Visibility.Collapsed,
        };

        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(titleBox);
        panel.Children.Add(detailsBox);
        panel.Children.Add(datePicker);
        panel.Children.Add(quickDateRow);
        panel.Children.Add(tagsBox);
        panel.Children.Add(doneBox);
        panel.Children.Add(errorText);

        var dialog = new ContentDialog
        {
            Title = "编辑待办",
            Content = panel,
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        };
        dialog.PrimaryButtonClick += (_, args) =>
        {
            if (string.IsNullOrWhiteSpace(titleBox.Text))
            {
                args.Cancel = true;
                errorText.Text = "待办标题不能为空。";
                errorText.Visibility = Visibility.Visible;
            }
        };

        if (await _host.Dialogs.ShowDialogAsync(XamlRoot, dialog) == ContentDialogResult.Primary)
        {
            ViewModel.TryUpdate(row.Item, titleBox.Text, detailsBox.Text, datePicker.Date, tagsBox.Text, doneBox.IsChecked == true);
            SyncTagCombo();
        }
    }

    private static Button MakeQuickButton(string label, Action action)
    {
        var btn = new Button
        {
            Content = label,
            Style = Application.Current.Resources["GhostButtonStyle"] as Style,
            FontSize = 12,
            Padding = new Thickness(8, 2, 8, 2),
        };
        btn.Click += (_, _) => action();
        return btn;
    }

    private MenuFlyout BuildRowMenu(TodoRowViewModel row)
    {
        var menu = new MenuFlyout();
        menu.Items.Add(MakeItem("编辑", "\uE70F", async () => await ShowEditDialogAsync(row)));
        menu.Items.Add(MakeItem(row.IsDone ? "重新打开" : "标记已完成", "\uE73E", () => ViewModel.SetStatus(row, !row.IsDone)));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(MakeItem("设为今天", "\uE787", () => ViewModel.SetDueDate(row, DateTime.Today)));
        menu.Items.Add(MakeItem("推迟到明天", "\uE787", () => ViewModel.SetDueDate(row, DateTime.Today.AddDays(1))));
        menu.Items.Add(MakeItem("推迟到下周", "\uE787", () => ViewModel.SetDueDate(row, DateTime.Today.AddDays(7))));
        if (row.HasDue)
        {
            menu.Items.Add(MakeItem("清除截止日期", "\uE711", () => ViewModel.SetDueDate(row, null)));
        }

        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(MakeItem("交给助手拆解", "\uE8BD", () => ViewModel.AskAssistantBreakdown(row)));
        menu.Items.Add(MakeItem("交给助手执行", "\uE8BD", () => ViewModel.AskAssistantExecute(row)));
        if (row.HasAttachment && row.AttachmentPath is { } attach)
        {
            menu.Items.Add(new MenuFlyoutSeparator());
            menu.Items.Add(MakeItem("预览附件", "\uE723", async () =>
            {
                if (XamlRoot is not null)
                {
                    await AttachmentUiHelper.ShowPreviewDialogAsync(_host, XamlRoot, attach, row.AttachmentName, row.MediaType, () => ViewModel.AskAssistantExecute(row));
                }
            }));
            menu.Items.Add(MakeItem("打开所在文件夹", "\uE838", () =>
            {
                if (!AttachmentUiHelper.TryOpen(attach, revealFolder: true, out var err) && err is not null)
                {
                    ViewModel.ReportError(err);
                }
            }));
        }

        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(MakeItem("复制", "\uE8C8", () => ViewModel.CopyItem(row)));
        menu.Items.Add(MakeItem("转为笔记", "\uE70B", () => ViewModel.ConvertToNote(row)));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(MakeItem("删除", "\uE74D", async () => await ViewModel.DeleteAsync(row)));
        return menu;
    }

    private static MenuFlyoutItem MakeItem(string text, string glyph, Action action)
    {
        var item = new MenuFlyoutItem { Text = text, Icon = new FontIcon { Glyph = glyph } };
        item.Click += (_, _) => action();
        return item;
    }

    private void OnCheckClicked(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: TodoRowViewModel row } cb)
        {
            ViewModel.SetStatus(row, cb.IsChecked == true);
        }
    }

    private async void OnEditClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TodoRowViewModel row })
        {
            await ShowEditDialogAsync(row);
        }
    }

    private async void OnRowDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TodoRowViewModel row })
        {
            await ShowEditDialogAsync(row);
        }
    }

    private async void OnPreviewAttachmentClicked(object sender, RoutedEventArgs e)
    {
        if (XamlRoot is not null && sender is FrameworkElement { DataContext: TodoRowViewModel row })
        {
            await AttachmentUiHelper.ShowPreviewDialogAsync(_host, XamlRoot, row.AttachmentPath, row.AttachmentName, row.MediaType, () => ViewModel.AskAssistantExecute(row));
        }
    }

    private void OnOpenAttachmentFolderClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TodoRowViewModel { AttachmentPath: { } path } })
        {
            if (!AttachmentUiHelper.TryOpen(path, revealFolder: true, out var err) && err is not null)
            {
                ViewModel.ReportError(err);
            }
        }
    }

    private void OnMoreClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TodoRowViewModel row } fe)
        {
            BuildRowMenu(row).ShowAt(fe);
        }
    }

    private void OnRowRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TodoRowViewModel row } fe)
        {
            e.Handled = true;
            BuildRowMenu(row).ShowAt(fe, e.GetPosition(fe));
        }
    }

    private async void OnDeleteClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TodoRowViewModel row })
        {
            await ViewModel.DeleteAsync(row);
        }
    }

    private async void OnClearCompletedClicked(object sender, RoutedEventArgs e)
        => await ViewModel.ClearCompletedAsync();

    private void OnAiPlanClicked(object sender, RoutedEventArgs e) => ViewModel.AskAssistantPlan();
    private void OnUndoToggleClicked(object sender, RoutedEventArgs e) => ViewModel.UndoLastToggle();
    private void OnAddClicked(object sender, RoutedEventArgs e) => AddCurrent();

    private void OnNewTitleTextChanged(object sender, TextChangedEventArgs e)
        => ViewModel.UpdateParsePreview(NewTitleBox.Text);

    private void OnNewTitleKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            AddCurrent();
        }
    }

    private void OnSetTodayClicked(object sender, RoutedEventArgs e) => NewDueDatePicker.Date = DateTime.Today;
    private void OnSetTomorrowClicked(object sender, RoutedEventArgs e) => NewDueDatePicker.Date = DateTime.Today.AddDays(1);
    private void OnSetNextWeekClicked(object sender, RoutedEventArgs e) => NewDueDatePicker.Date = DateTime.Today.AddDays(7);
    private void OnClearDateClicked(object sender, RoutedEventArgs e) => NewDueDatePicker.Date = null;

    private void OnStatFilterClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag })
        {
            ViewModel.FilterTag = tag;
            SyncStatusCombo(tag);
            Refresh();
        }
    }

    private void OnTagChipClicked(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: string tag })
        {
            ViewModel.SelectedTag = tag;
            Refresh();
        }
    }

    private void OnFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _suppressFilters) return;
        ViewModel.FilterTag = (StatusFilterCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "open";
        Refresh();
    }

    private void OnTagFilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _suppressFilters) return;
        ViewModel.SelectedTag = TagFilterCombo.SelectedItem as string ?? TodosViewModel.AllTagsOption;
        ViewModel.Refresh();
    }

    private void OnSortChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _suppressFilters) return;
        ViewModel.SortMode = (SortCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "due";
        ViewModel.Refresh();
    }

    private void OnClearFiltersClicked(object sender, RoutedEventArgs e)
    {
        _suppressFilters = true;
        try
        {
            SearchBox.Text = "";
            StatusFilterCombo.SelectedIndex = 0;
            SortCombo.SelectedIndex = 0;
            ViewModel.ClearFilters();
            SyncTagCombo();
        }
        finally
        {
            _suppressFilters = false;
        }
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        var query = SearchBox.Text;
        _searchDebouncer.Schedule(() =>
        {
            ViewModel.SearchQuery = query;
            Refresh();
        });
    }
}
