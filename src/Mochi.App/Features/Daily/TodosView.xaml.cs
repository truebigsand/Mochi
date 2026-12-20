using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Mochi.App.Services;
using Mochi.Core.Domain;
using Mochi.Core.Storage;
using Windows.System;

namespace Mochi.App.Features.Daily;

public sealed partial class TodosView : UserControl
{
    private readonly AppHost _host;
    private bool _ready;

    public TodosView(AppHost host)
    {
        _host = host;
        InitializeComponent();
        _ready = true;
        Refresh();
    }

    public void Refresh()
    {
        if (!_ready) return;

        TodoListPanel.Children.Clear();
        var items = QueryItems();
        if (items.Count == 0)
        {
            TodoListPanel.Children.Add(new TextBlock
            {
                Text = "当前筛选条件下没有待办。",
                FontSize = 13,
                Foreground = _host.Theme.Brush("MochiTextMutedBrush"),
                Margin = new Thickness(4, 24, 0, 0),
            });
            return;
        }

        foreach (var item in items)
        {
            var captured = item;
            var isDone = captured.Status == TodoStatuses.Done;

            var row = new Grid { ColumnSpacing = 10 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var cb = new CheckBox
            {
                IsChecked = isDone,
                MinWidth = 24,
                VerticalAlignment = VerticalAlignment.Center,
            };
            cb.Click += (_, _) =>
            {
                _host.Todos.SetStatus(captured.Id, cb.IsChecked == true ? TodoStatuses.Done : TodoStatuses.Open);
                _host.Events.Publish(new DataChangedEvent("todos"));
                Refresh();
            };
            row.Children.Add(cb);

            var titleStack = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            titleStack.Children.Add(new TextBlock
            {
                Text = captured.Title,
                FontSize = 13.5,
                Foreground = _host.Theme.Brush(isDone ? "MochiTextMutedBrush" : "MochiTextBrush"),
                TextDecorations = isDone ? Windows.UI.Text.TextDecorations.Strikethrough : Windows.UI.Text.TextDecorations.None,
                TextWrapping = TextWrapping.Wrap,
            });
            if (!string.IsNullOrWhiteSpace(captured.Details))
            {
                titleStack.Children.Add(new TextBlock
                {
                    Text = captured.Details,
                    FontSize = 12,
                    MaxLines = 2,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = _host.Theme.Brush("MochiTextMutedBrush"),
                });
            }

            Grid.SetColumn(titleStack, 1);
            row.Children.Add(titleStack);

            if (captured.DueAt is { } dueMs)
            {
                var dueDate = DateTimeOffset.FromUnixTimeMilliseconds(dueMs).ToLocalTime().Date;
                var overdue = !isDone && dueDate < DateTime.Today;
                var isToday = !isDone && dueDate == DateTime.Today;
                var bgKey = isDone ? "MochiSurfaceAltBrush" : overdue ? "MochiDangerSoftBrush" : isToday ? "MochiWarningSoftBrush" : "MochiInfoSoftBrush";
                var fgKey = isDone ? "MochiTextMutedBrush" : overdue ? "MochiDangerBrush" : isToday ? "MochiWarningBrush" : "MochiInfoBrush";
                var label = overdue ? $"逾期 {dueDate:MM-dd}" : isToday ? "今天截止" : dueDate.ToString("yyyy-MM-dd");

                var badge = new Border
                {
                    Background = _host.Theme.Brush(bgKey),
                    CornerRadius = new CornerRadius(5),
                    Padding = new Thickness(7, 2, 7, 2),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = label, FontSize = 11.5, Foreground = _host.Theme.Brush(fgKey) },
                };
                Grid.SetColumn(badge, 2);
                row.Children.Add(badge);
            }

            var delBtn = new Button
            {
                Content = "删除",
                Style = Application.Current.Resources["GhostButtonStyle"] as Style,
                Foreground = _host.Theme.Brush("MochiDangerBrush"),
                FontSize = 11.5,
                Padding = new Thickness(8, 2, 8, 2),
                VerticalAlignment = VerticalAlignment.Center,
            };
            delBtn.Click += async (_, _) =>
            {
                if (XamlRoot is null) return;
                if (!await _host.Dialogs.ConfirmAsync(XamlRoot, "删除待办", $"确定删除「{captured.Title}」吗？", "删除", "取消", danger: true))
                {
                    return;
                }

                _host.Todos.Delete(captured.Id);
                _host.Events.Publish(new DataChangedEvent("todos"));
                Refresh();
            };
            Grid.SetColumn(delBtn, 3);
            row.Children.Add(delBtn);

            TodoListPanel.Children.Add(new Border
            {
                Background = _host.Theme.Brush("MochiSurfaceBrush"),
                BorderBrush = _host.Theme.Brush("MochiBorderBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 10, 12, 10),
                MinWidth = 560,
                Child = row,
            });
        }
    }

    private List<TodoItemRecord> QueryItems()
    {
        var filterTag = (StatusFilterCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "open";
        var query = SearchBox.Text.Trim();
        var items = query.Length > 0 ? _host.Todos.Search(query) : _host.Todos.List(filterTag == "all" ? null : filterTag);
        if (query.Length > 0 && filterTag != "all")
        {
            items = items.Where(i => i.Status == filterTag).ToList();
        }

        return items;
    }

    private void AddCurrent()
    {
        ValidationText.Text = "";
        var title = NewTitleBox.Text.Trim();
        if (title.Length == 0)
        {
            ValidationText.Text = "请输入待办标题。";
            return;
        }

        long? dueAt = null;
        var dueRaw = DueDateBox.Text.Trim();
        if (dueRaw.Length > 0)
        {
            if (!SqliteUtil.TryParseLocalDay(dueRaw, out var parsed))
            {
                ValidationText.Text = "日期格式需为 yyyy-MM-dd。";
                return;
            }

            dueAt = SqliteUtil.EndOfLocalDayMs(parsed);
        }

        _host.Todos.Add(title, null, dueAt);
        _host.Events.Publish(new DataChangedEvent("todos"));
        NewTitleBox.Text = "";
        DueDateBox.Text = "";
        Refresh();
    }

    private void OnAddClicked(object sender, RoutedEventArgs e) => AddCurrent();
    private void OnNewTitleKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            AddCurrent();
        }
    }

    private void OnSetTodayClicked(object sender, RoutedEventArgs e) => DueDateBox.Text = DateTime.Today.ToString("yyyy-MM-dd");
    private void OnSetTomorrowClicked(object sender, RoutedEventArgs e) => DueDateBox.Text = DateTime.Today.AddDays(1).ToString("yyyy-MM-dd");
    private void OnClearDateClicked(object sender, RoutedEventArgs e) => DueDateBox.Text = "";
    private void OnFilterChanged(object sender, SelectionChangedEventArgs e) => Refresh();
    private void OnSearchChanged(object sender, TextChangedEventArgs e) => Refresh();
}
