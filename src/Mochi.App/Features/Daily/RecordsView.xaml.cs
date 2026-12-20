using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Services;
using Mochi.App.Theme;
using Mochi.Core;
using Mochi.Core.Data;

namespace Mochi.App.Features.Daily;

public sealed partial class RecordsView : UserControl
{
    private readonly AppServices _services;
    private readonly DispatcherQueueTimer? _searchTimer;
    private volatile bool _subscribed;
    private string _rangeFilter = "all";

    public RecordsView(AppServices services)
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

        var savedRange = _services.Settings.Get(SettingKeys.RecordsRange, "all");
        _rangeFilter = savedRange is "today" or "week" ? savedRange : "all";
        UpdateRangeButtons();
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
        if (!_subscribed || kind != "fragments")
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
        var all = query.Length == 0 ? _services.Data.ListFragments() : _services.Data.SearchFragments(query);
        var today = DateTime.Today;
        var fragments = _rangeFilter switch
        {
            "today" => all.Where(fragment => DateTimeOffset.FromUnixTimeMilliseconds(fragment.CreatedAt).ToLocalTime().Date == today).ToList(),
            "week" => all.Where(fragment =>
            {
                var day = DateTimeOffset.FromUnixTimeMilliseconds(fragment.CreatedAt).ToLocalTime().Date;
                return day >= today.AddDays(-6) && day <= today;
            }).ToList(),
            _ => all,
        };
        var dark = ActualTheme == ElementTheme.Dark;
        ItemsPanel.Children.Clear();
        foreach (var fragment in fragments)
        {
            ItemsPanel.Children.Add(BuildCard(fragment, dark));
        }

        const string noRecords = "还没有记录。点「记一条」，或把文本拖到桌宠上。";
        if (query.Length > 0)
        {
            EmptyText.Text = "没有找到匹配的记录。";
        }
        else if (_rangeFilter == "today" && all.Count > 0)
        {
            EmptyText.Text = "今天还没有记录。";
        }
        else if (_rangeFilter == "week" && all.Count > 0)
        {
            EmptyText.Text = "近 7 天没有记录。";
        }
        else
        {
            EmptyText.Text = noRecords;
        }

        EmptyText.Visibility = fragments.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        CountText.Text = fragments.Count == 0 ? "" : $"{fragments.Count} 条";
    }

    private void Range_Click(object sender, RoutedEventArgs e)
    {
        _rangeFilter = ReferenceEquals(sender, RangeTodayButton) ? "today" : ReferenceEquals(sender, RangeWeekButton) ? "week" : "all";
        _services.Settings.Set(SettingKeys.RecordsRange, _rangeFilter);
        UpdateRangeButtons();
        Reload();
    }

    private void UpdateRangeButtons()
    {
        RangeAllButton.IsChecked = _rangeFilter == "all";
        RangeTodayButton.IsChecked = _rangeFilter == "today";
        RangeWeekButton.IsChecked = _rangeFilter == "week";
    }

    private Border BuildCard(FragmentRecord fragment, bool dark)
    {
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(new TextBlock
        {
            Text = fragment.Text,
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            FontSize = 14,
            LineHeight = 22,
        });

        var time = AppHelpers.FormatShortTime(fragment.CreatedAt);
        var (sourceLabel, sourceTone) = fragment.Source switch
        {
            FragmentSource.Drop => ("拖放", BadgeTone.Warning),
            FragmentSource.Clipboard => ("剪贴板", BadgeTone.Neutral),
            FragmentSource.Agent => ("助手", BadgeTone.Brand),
            _ => ("手动", BadgeTone.Neutral),
        };

        var footer = new Grid { ColumnSpacing = 8 };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var meta = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        meta.Children.Add(AppHelpers.BuildBadge(sourceLabel, dark, sourceTone));
        meta.Children.Add(new TextBlock { Text = time, FontSize = 11.5, Opacity = 0.55, VerticalAlignment = VerticalAlignment.Center });
        if (!string.IsNullOrWhiteSpace(fragment.Tags))
        {
            foreach (var tag in fragment.Tags.Split([',', '，', ';', '；'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(4))
            {
                meta.Children.Add(AppHelpers.BuildBadge("# " + tag, dark, BadgeTone.Neutral));
            }
        }

        Grid.SetColumn(meta, 0);
        footer.Children.Add(meta);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        var snippet = AppHelpers.TruncateSnippet(fragment.Text, 18);
        var copy = AppHelpers.BuildCompactIconButton("\uE8C8", "复制记录：" + snippet, "复制");
        var edit = AppHelpers.BuildCompactIconButton("\uE70F", "编辑记录：" + snippet, "编辑");
        var delete = AppHelpers.BuildCompactIconButton("\uE74D", "删除记录：" + snippet, "删除");
        copy.Click += (_, _) =>
        {
            try
            {
                _services.Clipboard.WriteText(fragment.Text);
                StatusBar.ShowMessage("已复制记录。", InfoBarSeverity.Success);
            }
            catch (Exception exception)
            {
                StatusBar.ShowMessage("复制失败：" + exception.Message, InfoBarSeverity.Error);
            }
        };
        edit.Click += async (_, _) => await EditAsync(fragment);
        delete.Click += async (_, _) => await DeleteAsync(fragment);
        actions.Children.Add(copy);
        actions.Children.Add(edit);
        actions.Children.Add(delete);
        Grid.SetColumn(actions, 1);
        footer.Children.Add(actions);
        panel.Children.Add(footer);

        return new Border
        {
            Background = MochiPalette.Card(dark),
            BorderBrush = MochiPalette.CardStroke(dark),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(16, 13, 12, 11),
            Child = panel,
        };
    }

    private async void Add_Click(object sender, RoutedEventArgs e) => await EditAsync(null);

    private async Task EditAsync(FragmentRecord? fragment)
    {
        var textBox = new TextBox
        {
            Text = fragment?.Text ?? "",
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 140,
            MaxHeight = 360,
            PlaceholderText = "写点什么…",
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(textBox, "记录内容");
        var tagsBox = new TextBox { Text = fragment?.Tags ?? "", PlaceholderText = "标签（可选）" };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(tagsBox, "记录标签");
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(textBox);
        panel.Children.Add(tagsBox);
        var dialog = new ContentDialog
        {
            Title = fragment is null ? "记一条" : "编辑记录",
            Content = panel,
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(textBox.Text),
        };
        textBox.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(textBox.Text);
        if (await AppHelpers.SafeShowDialogAsync(dialog, XamlRoot) != ContentDialogResult.Primary)
        {
            return;
        }

        var text = textBox.Text.Trim();
        if (text.Length == 0)
        {
            return;
        }

        var tags = tagsBox.Text.Trim();
        try
        {
            if (fragment is null)
            {
                _services.Data.AddFragment(FragmentSource.Manual, text, tags: tags.Length == 0 ? null : tags);
            }
            else
            {
                _services.Data.UpdateFragment(fragment with { Text = text, Tags = tags.Length == 0 ? null : tags });
            }

            if (fragment is null && SearchBox.Text.Length > 0)
            {
                SearchBox.Text = "";
            }

            StatusBar.ShowMessage(fragment is null ? "已记下。" : "已保存。", InfoBarSeverity.Success);
        }
        catch (Exception exception)
        {
            StatusBar.ShowMessage(exception.Message, InfoBarSeverity.Error);
        }
    }

    private async Task DeleteAsync(FragmentRecord fragment)
    {
        var excerpt = AppHelpers.TruncateSnippet(fragment.Text, 24);
        var message = excerpt.Length == 0 ? "确定删除这条记录吗？" : $"确定删除这条记录吗？\n「{excerpt}」";
        if (!await AppHelpers.ConfirmAsync(XamlRoot, "删除记录", message, "删除"))
        {
            return;
        }

        try
        {
            var deleted = _services.Data.DeleteFragment(fragment.Id);
            StatusBar.ShowMessage(deleted ? "已删除。" : "这条记录已经不存在。", deleted ? InfoBarSeverity.Success : InfoBarSeverity.Warning);
        }
        catch (Exception exception)
        {
            StatusBar.ShowMessage(exception.Message, InfoBarSeverity.Error);
        }
    }

    private void Clipboard_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var text = _services.Clipboard.ReadText();
            if (string.IsNullOrWhiteSpace(text))
            {
                StatusBar.ShowMessage("剪贴板里没有文本。", InfoBarSeverity.Warning);
                return;
            }

            _services.Data.AddFragment(FragmentSource.Clipboard, text);
            if (SearchBox.Text.Length > 0)
            {
                SearchBox.Text = "";
            }

            StatusBar.ShowMessage("已从剪贴板记下一条。", InfoBarSeverity.Success);
        }
        catch (Exception exception)
        {
            StatusBar.ShowMessage(exception.Message, InfoBarSeverity.Error);
        }
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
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
