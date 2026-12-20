using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Controls;
using Mochi.App.Services;
using Mochi.Core;
using Mochi.Core.Data;
using Windows.UI.Text;
using FontWeights = Microsoft.UI.Text.FontWeights;

namespace Mochi.App.Views;

public sealed partial class TodosView : UserControl
{
    private readonly AppServices _services;
    private bool _subscribed;
    private string _todoFilter = "all";

    public TodosView(AppServices services)
    {
        _services = services;
        InitializeComponent();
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

        var savedFilter = _services.Settings.Get("todosFilter", "all");
        _todoFilter = savedFilter is "open" or "done" or "overdue" ? savedFilter : "all";
        UpdateFilterButtons();
        Reload();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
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

        DispatcherQueue.TryEnqueue(Reload);
    }

    private void Reload()
    {
        var query = SearchBox.Text.Trim();
        var all = query.Length == 0 ? _services.Data.ListTodos() : _services.Data.SearchTodos(query);
        var now = DateTimeOffset.Now.ToUnixTimeMilliseconds();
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
            ItemsPanel.Children.Add(BuildCard(todo, dark));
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

        EmptyText.Visibility = todos.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Filter_Click(object sender, RoutedEventArgs e)
    {
        _todoFilter = ReferenceEquals(sender, FilterOpenButton) ? "open" : ReferenceEquals(sender, FilterDoneButton) ? "done" : ReferenceEquals(sender, FilterOverdueButton) ? "overdue" : "all";
        _services.Settings.Set("todosFilter", _todoFilter);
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

    private Border BuildCard(TodoRecord todo, bool dark)
    {
        var done = todo.Status == TodoStatuses.Done;
        var grid = new Grid { ColumnSpacing = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var check = new CheckBox { IsChecked = done, VerticalAlignment = VerticalAlignment.Top, MinWidth = 0 };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(check, "待办：" + todo.Title);
        check.Click += (_, _) =>
        {
            var done = check.IsChecked == true;
            _services.Data.SetTodoStatus(todo.Id, done ? TodoStatuses.Done : TodoStatuses.Open);
            ShowStatus(done ? "已完成待办。" : "已恢复为未完成。");
        };
        Grid.SetColumn(check, 0);
        grid.Children.Add(check);

        var content = new StackPanel { Spacing = 4 };
        content.Children.Add(new TextBlock
        {
            Text = todo.Title,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            TextDecorations = done ? TextDecorations.Strikethrough : TextDecorations.None,
            Opacity = done ? 0.6 : 1.0,
        });
        if (!string.IsNullOrWhiteSpace(todo.Notes))
        {
            content.Children.Add(new TextBlock { Text = todo.Notes, FontSize = 12, TextWrapping = TextWrapping.Wrap, Opacity = 0.75, IsTextSelectionEnabled = true });
        }

        var time = DateTimeOffset.FromUnixTimeMilliseconds(done ? todo.CompletedAt ?? todo.CreatedAt : todo.CreatedAt).ToLocalTime().ToString("MM-dd HH:mm");
        var meta = (done ? "完成于 " : "") + time;
        if (todo.DueDate is long due)
        {
            meta += $" · 截止 {DateTimeOffset.FromUnixTimeMilliseconds(due).ToLocalTime():yyyy-MM-dd}";
            if (!done && due < DateTimeOffset.Now.ToUnixTimeMilliseconds())
            {
                meta += "（已逾期）";
            }
        }

        if (!string.IsNullOrWhiteSpace(todo.Tags))
        {
            meta += $" · {todo.Tags}";
        }

        content.Children.Add(new TextBlock { Text = meta, FontSize = 11, Opacity = 0.55 });
        Grid.SetColumn(content, 1);
        grid.Children.Add(content);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Top };
        var subtle = (Style)Application.Current.Resources["MochiSubtleButtonStyle"];
        var edit = new Button { Content = "编辑", FontSize = 11, Padding = new Thickness(8, 3, 8, 3), MinHeight = 0, Style = subtle };
        var delete = new Button { Content = "删除", FontSize = 11, Padding = new Thickness(8, 3, 8, 3), MinHeight = 0, Style = subtle };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(edit, "编辑待办：" + todo.Title);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(delete, "删除待办：" + todo.Title);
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
            Padding = new Thickness(12, 10, 14, 10),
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
            XamlRoot = XamlRoot,
        };
        void UpdateDialogState()
        {
            var dueText = dueBox.Text.Trim();
            var dueValid = dueText.Length == 0 || DateTime.TryParseExact(dueText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
            dueError.Visibility = dueValid ? Visibility.Collapsed : Visibility.Visible;
            dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(titleBox.Text) && dueValid;
        }

        titleBox.TextChanged += (_, _) => UpdateDialogState();
        dueBox.TextChanged += (_, _) => UpdateDialogState();
        UpdateDialogState();
        DialogTheme.Apply(dialog);
        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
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
            if (!DateTime.TryParseExact(dueText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                ShowStatus("到期日格式应为 yyyy-MM-dd。", InfoBarSeverity.Warning);
                return;
            }

            var localDue = new DateTime(date.Year, date.Month, date.Day, 23, 59, 59, DateTimeKind.Local);
            due = new DateTimeOffset(localDue).ToUnixTimeMilliseconds();
        }

        var notes = notesBox.Text.Trim();
        var tags = tagsBox.Text.Trim();
        if (todo is null)
        {
            _services.Data.AddTodo(title, notes.Length == 0 ? null : notes, tags.Length == 0 ? null : tags, dueDate: due);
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

        if (todo is null)
        {
            var resetFilter = _todoFilter is "done" or "overdue";
            if (resetFilter)
            {
                _todoFilter = "all";
                _services.Settings.Set("todosFilter", _todoFilter);
                UpdateFilterButtons();
            }

            if (SearchBox.Text.Length > 0)
            {
                SearchBox.Text = "";
            }

            if (resetFilter)
            {
                Reload();
            }
        }

        ShowStatus(todo is null ? "已新建。" : "已保存。");
    }

    private async Task DeleteAsync(TodoRecord todo)
    {
        var dialog = new ContentDialog
        {
            Title = "删除待办",
            Content = $"确定删除「{todo.Title}」吗？",
            PrimaryButtonText = "删除",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot,
        };
        DialogTheme.Apply(dialog);
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            _services.Data.DeleteTodo(todo.Id);
            ShowStatus("已删除。");
        }
    }

    private void ShowStatus(string message, InfoBarSeverity severity = InfoBarSeverity.Success)
    {
        StatusBar.Severity = severity;
        StatusBar.Title = "";
        StatusBar.Message = message;
        StatusBar.IsOpen = true;
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs e) => Reload();
}
