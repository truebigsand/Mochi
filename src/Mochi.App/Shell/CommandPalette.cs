using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Mochi.App.Common;
using Mochi.App.Theme;
using Windows.System;

namespace Mochi.App.Shell;

public sealed class CommandPalette
{
    private readonly AppHost _host;
    private readonly XamlRoot _xamlRoot;
    private readonly CommandPaletteViewModel _vm;

    public CommandPalette(AppHost host, XamlRoot xamlRoot)
    {
        _host = host;
        _xamlRoot = xamlRoot;
        _vm = new CommandPaletteViewModel(
            host.Conversations,
            host.Notes,
            host.Captures,
            host.Todos,
            host.Navigation,
            () => ThemeService.PaletteLabel(ThemeService.NextPalette(host.Theme.Palette)),
            host.Theme.TogglePalette);
    }

    public async Task ShowAsync()
    {
        using var debouncer = new Debouncer(150, _host.Dispatcher);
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

        var items = new List<CommandPaletteItem>();

        void ExecuteAndClose(CommandPaletteItem item)
        {
            dialog.Hide();
            item.Action();
        }

        void Refresh(string query)
        {
            resultsPanel.Children.Clear();
            items = _vm.Search(query);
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
                        FontSize = 11,
                        FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                        Foreground = _host.Theme.Brush("MochiTextMutedBrush"),
                        Margin = new Thickness(8, 8, 8, 2),
                    });
                }

                var row = new Grid { ColumnSpacing = 10 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                row.Children.Add(new FontIcon
                {
                    Glyph = item.Glyph,
                    FontSize = 13,
                    Foreground = _host.Theme.Brush("MochiTextSecondaryBrush"),
                    VerticalAlignment = VerticalAlignment.Center,
                });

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
                        FontSize = 12,
                        Foreground = _host.Theme.Brush("MochiTextMutedBrush"),
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    });
                }

                Grid.SetColumn(textStack, 1);
                row.Children.Add(textStack);

                var button = new Button
                {
                    Content = row,
                    Style = Application.Current.Resources["NavButtonStyle"] as Style,
                    Padding = new Thickness(10, 7, 10, 7),
                };
                var captured = item;
                button.Click += (_, _) => ExecuteAndClose(captured);
                resultsPanel.Children.Add(button);
            }
        }

        searchBox.TextChanged += (_, _) =>
        {
            var q = searchBox.Text;
            debouncer.Schedule(() => Refresh(q));
        };
        searchBox.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter)
            {
                debouncer.Cancel();
                Refresh(searchBox.Text);
                if (items.Count > 0)
                {
                    e.Handled = true;
                    ExecuteAndClose(items[0]);
                }
            }
        };

        dialog.Opened += (_, _) => searchBox.Focus(FocusState.Programmatic);
        Refresh("");
        await _host.Dialogs.ShowDialogAsync(_xamlRoot, dialog);
        _vm.Dispose();
    }
}
