using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;
using Mochi.Core.Domain;
using Mochi.Core.Storage;

namespace Mochi.App.Features.Daily;

public sealed partial class CapturesView : UserControl
{
    private readonly AppHost _host;
    private readonly Window _ownerWindow;
    private readonly HashSet<string> _selectedIds = new(StringComparer.Ordinal);
    private bool _ready;

    public CapturesView(AppHost host, Window ownerWindow)
    {
        _host = host;
        _ownerWindow = ownerWindow;
        InitializeComponent();
        _ready = true;
        Refresh();
    }

    public void Refresh()
    {
        if (!_ready) return;

        ListPanel.Children.Clear();
        var items = QueryItems();
        _selectedIds.IntersectWith(items.Select(i => i.Id));
        UpdateDeliverButton();

        if (items.Count == 0)
        {
            ListPanel.Children.Add(new TextBlock
            {
                Text = "当前筛选条件下没有速记。",
                FontSize = 13,
                Foreground = _host.Theme.Brush("MochiTextMutedBrush"),
                Margin = new Thickness(4, 24, 0, 0),
            });
            return;
        }

        foreach (var item in items)
        {
            var captured = item;
            var check = new CheckBox
            {
                IsChecked = _selectedIds.Contains(captured.Id),
                MinWidth = 24,
                VerticalAlignment = VerticalAlignment.Top,
            };
            check.Click += (_, _) =>
            {
                if (check.IsChecked == true) _selectedIds.Add(captured.Id);
                else _selectedIds.Remove(captured.Id);
                UpdateDeliverButton();
            };

            var body = new StackPanel { Spacing = 6 };
            body.Children.Add(new TextBlock
            {
                Text = captured.Text,
                FontSize = 13.5,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
                Foreground = _host.Theme.Brush("MochiTextBrush"),
                LineHeight = 21,
            });

            var meta = new Grid();
            meta.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            meta.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var tagPart = string.IsNullOrWhiteSpace(captured.Tags) ? "" : $" · #{captured.Tags}";
            meta.Children.Add(new TextBlock
            {
                Text = $"{AppUtilities.CaptureSourceLabel(captured.Source)} · {AppUtilities.FormatRelativeTime(captured.CreatedAt)}{tagPart}",
                FontSize = 11.5,
                Foreground = _host.Theme.Brush("MochiTextMutedBrush"),
                VerticalAlignment = VerticalAlignment.Center,
            });

            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            var toTodoBtn = new Button
            {
                Content = "转待办",
                Style = Application.Current.Resources["GhostButtonStyle"] as Style,
                FontSize = 11.5,
                Padding = new Thickness(8, 2, 8, 2),
            };
            toTodoBtn.Click += (_, _) =>
            {
                var firstLine = captured.Text.Split('\n', 2)[0].Trim();
                _host.Todos.Add(firstLine.Length > 48 ? firstLine[..48] : firstLine, captured.Text);
                _host.Events.Publish(new DataChangedEvent("todos"));
            };
            actions.Children.Add(toTodoBtn);

            var delBtn = new Button
            {
                Content = "删除",
                Style = Application.Current.Resources["GhostButtonStyle"] as Style,
                Foreground = _host.Theme.Brush("MochiDangerBrush"),
                FontSize = 11.5,
                Padding = new Thickness(8, 2, 8, 2),
            };
            delBtn.Click += async (_, _) =>
            {
                if (XamlRoot is null) return;
                if (!await _host.Dialogs.ConfirmAsync(XamlRoot, "删除速记", "确定删除这条速记吗？", "删除", "取消", danger: true))
                {
                    return;
                }

                _host.Captures.Delete(captured.Id);
                _host.Events.Publish(new DataChangedEvent("captures"));
                Refresh();
            };
            actions.Children.Add(delBtn);

            Grid.SetColumn(actions, 1);
            meta.Children.Add(actions);
            body.Children.Add(meta);

            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.Children.Add(check);
            Grid.SetColumn(body, 1);
            row.Children.Add(body);

            ListPanel.Children.Add(new Border
            {
                Background = _host.Theme.Brush("MochiSurfaceBrush"),
                BorderBrush = _host.Theme.Brush("MochiBorderBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 12, 14, 10),
                MinWidth = 560,
                Child = row,
            });
        }
    }

    private List<CaptureItem> QueryItems()
    {
        var query = SearchBox.Text.Trim();
        var items = query.Length > 0 ? _host.Captures.Search(query) : _host.Captures.List();
        var tag = (RangeCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "all";
        if (tag == "today")
        {
            var today = DateTime.Today;
            items = items.Where(i => DateTimeOffset.FromUnixTimeMilliseconds(i.CreatedAt).ToLocalTime().Date == today).ToList();
        }
        else if (tag == "week")
        {
            var since = DateTimeOffset.Now.AddDays(-7).ToUnixTimeMilliseconds();
            items = items.Where(i => i.CreatedAt >= since).ToList();
        }

        return items;
    }

    private void UpdateDeliverButton()
    {
        DeliverSelectedButton.Visibility = _selectedIds.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        DeliverSelectedButton.Content = $"投递到对话总结 ({_selectedIds.Count})";
    }

    private void OnAddCaptureClicked(object sender, RoutedEventArgs e)
    {
        var text = NewCaptureBox.Text.Trim();
        if (text.Length == 0) return;
        _host.Captures.Add(text, CaptureSource.Manual, null, TagsBox.Text);
        _host.Events.Publish(new DataChangedEvent("captures"));
        NewCaptureBox.Text = "";
        TagsBox.Text = "";
        Refresh();
    }

    private void OnImportClipboardClicked(object sender, RoutedEventArgs e)
    {
        try
        {
            var text = _host.Clipboard.ReadText().Trim();
            if (text.Length == 0) return;
            _host.Captures.Add(text, CaptureSource.Clipboard);
            _host.Events.Publish(new DataChangedEvent("captures"));
            Refresh();
        }
        catch (Exception)
        {
        }
    }

    private void OnDeliverSelectedClicked(object sender, RoutedEventArgs e)
    {
        var selected = _selectedIds
            .Select(id => _host.Captures.Get(id))
            .Where(item => item is not null)
            .Select((item, idx) => $"{idx + 1}. {item!.Text}")
            .ToList();
        if (selected.Count == 0) return;
        var prompt = "请帮我归纳并总结以下速记内容，提炼核心要点和可执行的待办：\n\n" + string.Join("\n\n", selected);
        _selectedIds.Clear();
        UpdateDeliverButton();
        _host.Navigation.DeliverToConversation(prompt);
    }

    private void OnFilterChanged(object sender, SelectionChangedEventArgs e) => Refresh();
    private void OnSearchChanged(object sender, TextChangedEventArgs e) => Refresh();
}
