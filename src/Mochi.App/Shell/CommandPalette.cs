using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Mochi.App.Services;
using Mochi.Core.Domain;
using Windows.System;

namespace Mochi.App.Shell;

public sealed class CommandPalette
{
    private readonly AppHost _host;
    private readonly XamlRoot _xamlRoot;

    public CommandPalette(AppHost host, XamlRoot xamlRoot)
    {
        _host = host;
        _xamlRoot = xamlRoot;
    }

    public async Task ShowAsync()
    {
        var searchBox = new TextBox
        {
            PlaceholderText = "搜索对话、速记、笔记、待办或快捷操作…",
            FontSize = 14,
            Padding = new Thickness(12, 9, 12, 9),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
        };

        var resultsPanel = new StackPanel { Spacing = 2 };
        var scroller = new ScrollViewer
        {
            Content = resultsPanel,
            MaxHeight = 360,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        var layout = new StackPanel { Spacing = 10, MinWidth = 480, MaxWidth = 540 };
        layout.Children.Add(searchBox);
        layout.Children.Add(scroller);

        var dialog = new ContentDialog
        {
            Title = "命令与全局搜索",
            Content = layout,
            CloseButtonText = "关闭",
        };

        var items = new List<PaletteItem>();

        void ExecuteAndClose(PaletteItem item)
        {
            dialog.Hide();
            item.Action();
        }

        void Refresh(string query)
        {
            resultsPanel.Children.Clear();
            items = BuildItems(query);
            if (items.Count == 0)
            {
                resultsPanel.Children.Add(new TextBlock
                {
                    Text = "没有找到匹配项。",
                    Margin = new Thickness(10, 18, 10, 18),
                    Foreground = _host.Theme.Brush("MochiTextMutedBrush"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                });
                return;
            }

            string? lastGroup = null;
            foreach (var item in items)
            {
                if (item.Group != lastGroup)
                {
                    lastGroup = item.Group;
                    resultsPanel.Children.Add(new TextBlock
                    {
                        Text = item.Group,
                        FontSize = 11.5,
                        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                        Foreground = _host.Theme.Brush("MochiTextMutedBrush"),
                        Margin = new Thickness(8, 8, 8, 2),
                    });
                }

                var row = new Grid { ColumnSpacing = 10 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var icon = new FontIcon
                {
                    Glyph = item.Glyph,
                    FontSize = 13,
                    Foreground = _host.Theme.Brush("MochiTextSecondaryBrush"),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                row.Children.Add(icon);

                var textStack = new StackPanel { Spacing = 1 };
                textStack.Children.Add(new TextBlock
                {
                    Text = item.Title,
                    FontSize = 13,
                    Foreground = _host.Theme.Brush("MochiTextBrush"),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                });
                if (!string.IsNullOrWhiteSpace(item.Subtitle))
                {
                    textStack.Children.Add(new TextBlock
                    {
                        Text = item.Subtitle,
                        FontSize = 11.5,
                        Foreground = _host.Theme.Brush("MochiTextMutedBrush"),
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    });
                }

                Grid.SetColumn(textStack, 1);
                row.Children.Add(textStack);

                var button = new Button
                {
                    Content = row,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                    BorderThickness = new Thickness(0),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(10, 7, 10, 7),
                };
                var captured = item;
                button.Click += (_, _) => ExecuteAndClose(captured);
                resultsPanel.Children.Add(button);
            }
        }

        searchBox.TextChanged += (_, _) => Refresh(searchBox.Text);
        searchBox.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter && items.Count > 0)
            {
                e.Handled = true;
                ExecuteAndClose(items[0]);
            }
        };

        dialog.Opened += (_, _) => searchBox.Focus(FocusState.Programmatic);
        Refresh("");
        await _host.Dialogs.ShowDialogAsync(_xamlRoot, dialog);
    }

    private List<PaletteItem> BuildItems(string rawQuery)
    {
        var query = rawQuery.Trim();
        var list = new List<PaletteItem>();

        var quickActions = new List<PaletteItem>
        {
            new("快捷操作", "\uE710", "新建日常对话", "切到日常模式并创建对话", () =>
            {
                _host.Navigation.SwitchMode(AppMode.Daily);
                _host.Navigation.RequestNewConversation();
            }),
            new("快捷操作", "\uE821", "新建工作对话", "切到工作模式并创建对话", () =>
            {
                _host.Navigation.SwitchMode(AppMode.Work);
                _host.Navigation.RequestNewConversation();
            }),
            new("快捷操作", "\uE790", _host.Theme.Palette == ThemePalette.Neutral ? "切换为「麻薯粉」主题" : "切换为「中性石墨」主题", "立即生效并保存偏好", () => _host.Theme.TogglePalette()),
            new("快捷操作", "\uE8A7", "显示 / 隐藏悬浮窗", "右上角亦可点击切换", () => _host.Navigation.RequestOverlayToggle()),
            new("快捷操作", "\uE713", "打开设置", "模型、工具策略、外观与数据", () => _host.Navigation.OpenSettings()),
        };

        foreach (var action in quickActions)
        {
            if (query.Length == 0
                || action.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                || action.Subtitle.Contains(query, StringComparison.OrdinalIgnoreCase))
            {
                list.Add(action);
            }
        }

        foreach (var conv in _host.Conversations.Search(query, 8))
        {
            var modeText = conv.Mode == AppMode.Work ? "工作" : "日常";
            var captured = conv;
            list.Add(new("对话", "\uE8BD", captured.Title, $"{modeText} · {AppUtilities.FormatRelativeTime(captured.UpdatedAt)}", () => _host.Navigation.OpenConversation(captured.Id)));
        }

        foreach (var note in _host.Notes.Search(query, 5))
        {
            var captured = note;
            list.Add(new("笔记", "\uE70B", captured.Title, AppUtilities.FormatRelativeTime(captured.UpdatedAt), () => _host.Navigation.OpenDailySection("notes")));
        }

        foreach (var capture in _host.Captures.Search(query, 5))
        {
            var preview = capture.Text.ReplaceLineEndings(" ").Trim();
            if (preview.Length > 48)
            {
                preview = preview[..48] + "…";
            }

            list.Add(new("速记", "\uE8A5", preview, AppUtilities.FormatRelativeTime(capture.CreatedAt), () => _host.Navigation.OpenDailySection("captures")));
        }

        foreach (var todo in _host.Todos.Search(query, 5))
        {
            var statusLabel = todo.Status == TodoStatuses.Done ? "已完成" : "待办";
            list.Add(new("待办", "\uE73E", todo.Title, statusLabel, () => _host.Navigation.OpenDailySection("todos")));
        }

        return list;
    }

    private sealed record PaletteItem(string Group, string Glyph, string Title, string Subtitle, Action Action);
}
