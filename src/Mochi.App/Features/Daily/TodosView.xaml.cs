using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;
using Mochi.App.Theme;
using Mochi.Core;
using Mochi.Core.Data;
using Windows.UI.Text;
using FontWeights = Microsoft.UI.Text.FontWeights;

namespace Mochi.App.Features.Daily;

public sealed partial class TodosView : UserControl
{
    private readonly AppServices _services;
    private readonly DispatcherQueueTimer? _searchTimer;
    private volatile bool _subscribed;
    private bool _suppressSearchReload;
    private string _todoFilter = "all";

    public TodosView(AppServices services)
    {
        _services = services;
        InitializeComponent();
        _searchTimer = DispatcherQueue?.CreateTimer();
        if (_searchTimer is not null)
        {
            _searchTimer.Interval = TimeSpan.FromMilliseconds(150);
            _searchTimer.IsRepeating = false;
            _searchTimer.Tick += (_, _) => Reload();
        }

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_subscribed)
        {
            _services.Data.Changed += OnDataChanged;
            _subscribed = true;
        }

        var savedFilter = _services.Settings.Get(SettingKeys.TodosFilter, "all");
        _todoFilter = savedFilter is "open" or "done" or "overdue" ? savedFilter : "all";
        UpdateFilterButtons();
        Reload();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _searchTimer?.Stop();
        if (_subscribed)
        {
            _services.Data.Changed -= OnDataChanged;
            _subscribed = false;
        }
    }

    private void OnDataChanged(string kind)
    {
        if (!_subscribed || kind != "todos")
        {
            return;
        }

        DispatcherQueue?.TryEnqueue(() =>
        {
            if (_subscribed)
            {
                Reload();
            }
        });
    }

    private void Reload()
    {
        var query = SearchBox.Text.Trim();
        var all = query.Length == 0 ? _services.Data.ListTodos() : _services.Data.SearchTodos(query);
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var todos = _todoFilter switch
        {
            "open" => all.Where(todo => todo.Status == TodoStatuses.Open).ToList(),
            "done" => all.Where(todo => todo.Status == TodoStatuses.Done).ToList(),
            "overdue" => all.Where(todo => todo.Status == TodoStatuses.Open && todo.DueDate is long due && due < now).ToList(),
            _ => all,
        };
        if (_todoFilter == "done")
        {
            todos = todos.OrderByDescending(todo => todo.CompletedAt ?? 0).ToList();
        }
        else
        {
            var open = todos.Where(todo => todo.Status == TodoStatuses.Open)
                .OrderBy(todo => todo.DueDate ?? long.MaxValue)
                .ThenByDescending(todo => todo.CreatedAt)
                .ToList();
            todos = _todoFilter == "all"
                ? open.Concat(todos.Where(todo => todo.Status == TodoStatuses.Done).OrderByDescending(todo => todo.CompletedAt ?? 0)).ToList()
                : open;
        }

        var dark = ActualTheme == ElementTheme.Dark;
        ItemsPanel.Children.Clear();
        foreach (var todo in todos)
        {
            ItemsPanel.Children.Add(BuildCard(todo, dark, now));
        }

        const string noTodos = "还没有待办。点「新建待办」，或让助手从记录里整理。";
        if (query.Length > 0)
        {
            EmptyText.Text = "没有找到匹配的待办。";
        }
        else if (_todoFilter == "open" && all.Count > 0)
        {
            EmptyText.Text = "没有未完成的待办。";
        }
        else if (_todoFilter == "done" && all.Count > 0)
        {
            EmptyText.Text = "还没有已完成的待办。";
        }
        else if (_todoFilter == "overdue" && all.Count > 0)
        {
            EmptyText.Text = "没有逾期的待办。";
        }
        else
        {
            EmptyText.Text = noTodos;
        }

        var openCount = all.Count(todo => todo.Status == TodoStatuses.Open);
        var overdueCount = all.Count(todo => todo.Status == TodoStatuses.Open && todo.DueDate is long due && due < now);
        SummaryText.Text = all.Count == 0
            ? ""
            : overdueCount > 0 ? $"未完成 {openCount} · 已逾期 {overdueCount}" : $"未完成 {openCount}";
        EmptyText.Visibility = todos.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Filter_Click(object sender, RoutedEventArgs e)
    {
        _todoFilter = ReferenceEquals(sender, FilterOpenButton) ? "open" : ReferenceEquals(sender, FilterDoneButton) ? "done" : ReferenceEquals(sender, FilterOverdueButton) ? "overdue" : "all";
        _services.Settings.Set(SettingKeys.TodosFilter, _todoFilter);
        UpdateFilterButtons();
        Reload();
    }

    private void UpdateFilterButtons()
    {
        FilterAllButton.IsChecked = _todoFilter == "all";
        FilterOpenButton.IsChecked = _todoFilter == "open";
        FilterDoneButton.IsChecked = _todoFilter == "done";
        FilterOverdueButton.IsChecked = _todoFilter == "overdue";
    }

    private Border BuildCard(TodoRecord todo, bool dark, long nowMs)
    {
        var isDone = todo.Status == TodoStatuses.Done;
        var grid = new Grid { ColumnSpacing = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var check = new CheckBox { IsChecked = isDone, VerticalAlignment = VerticalAlignment.Top, MinWidth = 0 };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(check, "待办：" + todo.Title);
        check.Click += (_, _) =>
        {
            try
            {
                var checkedDone = check.IsChecked == true;
                _services.Data.SetTodoStatus(todo.Id, checkedDone ? TodoStatuses.Done : TodoStatuses.Open);
                StatusBar.ShowMessage(checkedDone ? "已完成待办。" : "已恢复为未完成。", InfoBarSeverity.Success);
            }
            catch (Exception exception)
            {
                StatusBar.ShowMessage(exception.Message, InfoBarSeverity.Error);
            }
        };
        Grid.SetColumn(check, 0);
        grid.Children.Add(check);

        var content = new StackPanel { Spacing = 6 };
        content.Children.Add(new TextBlock
        {
            Text = todo.Title,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            TextDecorations = isDone ? TextDecorations.Strikethrough : TextDecorations.None,
            Opacity = isDone ? 0.55 : 1.0,
        });
        if (!string.IsNullOrWhiteSpace(todo.Notes))
        {
            content.Children.Add(new TextBlock { Text = todo.Notes, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Opacity = isDone ? 0.5 : 0.72, IsTextSelectionEnabled = true });
        }

        var metaRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        if (isDone)
        {
            metaRow.Children.Add(AppHelpers.BuildBadge("完成于 " + AppHelpers.FormatShortTime(todo.CompletedAt ?? todo.CreatedAt), dark, BadgeTone.Success));
        }
        else if (todo.DueDate is long due)
        {
            var localDue = DateTimeOffset.FromUnixTimeMilliseconds(due).ToLocalTime();
            if (due < nowMs)
            {
                metaRow.Children.Add(AppHelpers.BuildBadge($"已逾期 · {localDue:yyyy-MM-dd}", dark, BadgeTone.Danger));
            }
            else if (localDue.Date == DateTime.Today)
            {
                metaRow.Children.Add(AppHelpers.BuildBadge("今天截止", dark, BadgeTone.Warning));
            }
            else
            {
                metaRow.Children.Add(AppHelpers.BuildBadge($"截止 {localDue:yyyy-MM-dd}", dark, BadgeTone.Neutral));
            }
        }
        else
        {
            metaRow.Children.Add(new TextBlock { Text = AppHelpers.FormatShortTime(todo.CreatedAt), FontSize = 11.5, Opacity = 0.5, VerticalAlignment = VerticalAlignment.Center });
        }

        if (!string.IsNullOrWhiteSpace(todo.Tags))
        {
            foreach (var tag in todo.Tags.Split([',', '，', ';', '；'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(4))
            {
                metaRow.Children.Add(AppHelpers.BuildBadge("# " + tag, dark, BadgeTone.Neutral));
            }
        }

        content.Children.Add(metaRow);
        Grid.SetColumn(content, 1);
        grid.Children.Add(content);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Top };
        var edit = AppHelpers.BuildCompactIconButton("\uE70F", "编辑待办：" + todo.Title, "编辑");
        var delete = AppHelpers.BuildCompactIconButton("\uE74D", "删除待办：" + todo.Title, "删除");
        edit.Click += async (_, _) => await EditAsync(todo);
        delete.Click += async (_, _) => await DeleteAsync(todo);
        actions.Children.Add(edit);
        actions.Children.Add(delete);
        Grid.SetColumn(actions, 2);
        grid.Children.Add(actions);

        return new Border
        {
            Background = MochiPalette.Card(dark),
            BorderBrush = MochiPalette.CardStroke(dark),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(14, 12, 12, 12),
            Child = grid,
        };
    }

    private async void Add_Click(object sender, RoutedEventArgs e) => await EditAsync(null);

    private async Task EditAsync(TodoRecord? todo)
    {
        var titleBox = new TextBox { Text = todo?.Title ?? "", PlaceholderText = "要做什么" };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(titleBox, "待办标题");
        var notesBox = new TextBox { Text = todo?.Notes ?? "", PlaceholderText = "备注（可选）", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 80, MaxHeight = 200 };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(notesBox, "待办备注");
        var dueBox = new TextBox
        {
            Text = todo?.DueDate is long existingDue ? DateTimeOffset.FromUnixTimeMilliseconds(existingDue).ToLocalTime().ToString("yyyy-MM-dd") : "",
            PlaceholderText = "到期日（yyyy-MM-dd，可选）",
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(dueBox, "待办到期日");
        var dueStyles = (Style)Application.Current.Resources["MochiSubtleButtonStyle"];
        Button QuickDue(string label, string name, string value)
        {
            var button = new Button { Content = label, FontSize = 11, Padding = new Thickness(8, 3, 8, 3), MinHeight = 0, Style = dueStyles };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, name);
            button.Click += (_, _) => dueBox.Text = value;
            return button;
        }

        var dueRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        dueRow.Children.Add(QuickDue("今天", "到期日设为今天", DateTime.Today.ToString("yyyy-MM-dd")));
        dueRow.Children.Add(QuickDue("明天", "到期日设为明天", DateTime.Today.AddDays(1).ToString("yyyy-MM-dd")));
        dueRow.Children.Add(QuickDue("清除", "清除到期日", ""));
        var dueField = new StackPanel { Spacing = 4 };
        dueField.Children.Add(dueBox);
        dueField.Children.Add(dueRow);
        var dueError = new TextBlock
        {
            Text = "到期日格式应为 yyyy-MM-dd，例如 2026-01-31。",
            FontSize = 11,
            Foreground = MochiPalette.Error(ActualTheme == ElementTheme.Dark),
            Visibility = Visibility.Collapsed,
            TextWrapping = TextWrapping.Wrap,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetLiveSetting(dueError, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        dueField.Children.Add(dueError);
        var tagsBox = new TextBox { Text = todo?.Tags ?? "", PlaceholderText = "标签（可选）" };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(tagsBox, "待办标签");
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(titleBox);
        panel.Children.Add(dueField);
        panel.Children.Add(notesBox);
        panel.Children.Add(tagsBox);
        var dialog = new ContentDialog
        {
            Title = todo is null ? "新建待办" : "编辑待办",
            Content = panel,
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        };
        void UpdateDialogState()
        {
            var dueText = dueBox.Text.Trim();
            var dueValid = dueText.Length == 0 || MochiDataStore.TryParseLocalDay(dueText, out _);
            dueError.Visibility = dueValid ? Visibility.Collapsed : Visibility.Visible;
            dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(titleBox.Text) && dueValid;
        }

        titleBox.TextChanged += (_, _) => UpdateDialogState();
        dueBox.TextChanged += (_, _) => UpdateDialogState();
        UpdateDialogState();
        if (await AppHelpers.SafeShowDialogAsync(dialog, XamlRoot) != ContentDialogResult.Primary)
        {
            return;
        }

        var title = titleBox.Text.Trim();
        if (title.Length == 0)
        {
            return;
        }

        long? due = null;
        var dueText = dueBox.Text.Trim();
        if (dueText.Length > 0)
        {
            if (!MochiDataStore.TryParseLocalDay(dueText, out var date))
            {
                StatusBar.ShowMessage("到期日格式应为 yyyy-MM-dd。", InfoBarSeverity.Warning);
                return;
            }

            due = MochiDataStore.EndOfLocalDayMs(date);
        }

        var notes = notesBox.Text.Trim();
        var tags = tagsBox.Text.Trim();
        try
        {
            if (todo is null)
            {
                _services.Data.AddTodo(title, notes.Length == 0 ? null : notes, tags.Length == 0 ? null : tags, dueDate: due);
                var needReload = false;
                if (_todoFilter is "done" or "overdue")
                {
                    _todoFilter = "all";
                    _services.Settings.Set(SettingKeys.TodosFilter, _todoFilter);
                    UpdateFilterButtons();
                    needReload = true;
                }

                if (SearchBox.Text.Length > 0)
                {
                    _suppressSearchReload = true;
                    SearchBox.Text = "";
                    _suppressSearchReload = false;
                    needReload = true;
                }

                if (needReload)
                {
                    Reload();
                }
            }
            else
            {
                _services.Data.UpdateTodo(todo with
                {
                    Title = title,
                    Notes = notes.Length == 0 ? null : notes,
                    Tags = tags.Length == 0 ? null : tags,
                    DueDate = due,
                });
            }

            StatusBar.ShowMessage(todo is null ? "已新建。" : "已保存。", InfoBarSeverity.Success);
        }
        catch (Exception exception)
        {
            StatusBar.ShowMessage(exception.Message, InfoBarSeverity.Error);
        }
    }

    private async Task DeleteAsync(TodoRecord todo)
    {
        if (!await AppHelpers.ConfirmAsync(XamlRoot, "删除待办", $"确定删除「{todo.Title}」吗？", "删除"))
        {
            return;
        }

        try
        {
            var deleted = _services.Data.DeleteTodo(todo.Id);
            StatusBar.ShowMessage(deleted ? "已删除。" : "这条待办已经不存在。", deleted ? InfoBarSeverity.Success : InfoBarSeverity.Warning);
        }
        catch (Exception exception)
        {
            StatusBar.ShowMessage(exception.Message, InfoBarSeverity.Error);
        }
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressSearchReload)
        {
            return;
        }

        if (_searchTimer is null)
        {
            Reload();
        }
        else
        {
            _searchTimer.Stop();
            _searchTimer.Start();
        }
    }
}
