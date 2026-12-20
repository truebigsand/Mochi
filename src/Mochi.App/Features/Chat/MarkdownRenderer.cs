using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Mochi.App.Theme;
using Mochi.Core.Security;
using Mochi.Core.Tools;
using Windows.ApplicationModel.DataTransfer;
using XamlInline = Microsoft.UI.Xaml.Documents.Inline;
using MdInline = Markdig.Syntax.Inlines.Inline;

namespace Mochi.App.Features.Chat;

public static class MarkdownRenderer
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseAdvancedExtensions()
        .Build();

    public static UIElement Render(string markdown, ThemeService theme, double fontSize = 14)
    {
        var panel = new StackPanel { Spacing = 8 };
        if (string.IsNullOrEmpty(markdown))
        {
            return panel;
        }

        var document = Markdown.Parse(markdown, Pipeline);
        foreach (var block in document)
        {
            var element = RenderBlock(block, theme, fontSize);
            if (element is not null)
            {
                panel.Children.Add(element);
            }
        }

        return panel;
    }

    private static UIElement? RenderBlock(Markdig.Syntax.Block block, ThemeService theme, double fontSize)
    {
        switch (block)
        {
            case HeadingBlock heading:
                var headingSize = heading.Level switch
                {
                    1 => fontSize + 6,
                    2 => fontSize + 3.5,
                    3 => fontSize + 1.5,
                    _ => fontSize,
                };
                var headingText = CreateRichText(fontSize: headingSize, theme);
                headingText.FontWeight = FontWeights.SemiBold;
                var hp = new Paragraph { LineHeight = headingSize * 1.38 };
                AppendInlines(hp.Inlines, heading.Inline, theme);
                headingText.Blocks.Add(hp);
                return headingText;

            case ParagraphBlock paragraph:
                var rtb = CreateRichText(fontSize, theme);
                var p = new Paragraph { LineHeight = fontSize * 1.6 };
                AppendInlines(p.Inlines, paragraph.Inline, theme);
                rtb.Blocks.Add(p);
                return rtb;

            case FencedCodeBlock fenced:
                return RenderCodeBlock(fenced.Lines.ToString().TrimEnd('\r', '\n'), fenced.Info, theme);

            case CodeBlock code:
                return RenderCodeBlock(code.Lines.ToString().TrimEnd('\r', '\n'), null, theme);

            case QuoteBlock quote:
                var inner = new StackPanel { Spacing = 6 };
                foreach (var child in quote)
                {
                    if (RenderBlock(child, theme, fontSize - 0.5) is { } childEl)
                    {
                        inner.Children.Add(childEl);
                    }
                }

                return new Border
                {
                    BorderBrush = theme.Brush("MochiBorderStrongBrush"),
                    BorderThickness = new Thickness(3, 0, 0, 0),
                    Padding = new Thickness(12, 2, 0, 2),
                    Child = inner,
                };

            case ListBlock list:
                var listStack = new StackPanel { Spacing = 4 };
                var index = 1;
                foreach (var item in list)
                {
                    if (item is not ListItemBlock listItem)
                    {
                        continue;
                    }

                    var row = new Grid { ColumnSpacing = 8 };
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                    var marker = list.IsOrdered ? $"{index++}." : "•";
                    row.Children.Add(new TextBlock
                    {
                        Text = marker,
                        FontSize = fontSize,
                        Foreground = theme.Brush("MochiTextMutedBrush"),
                        MinWidth = 14,
                    });

                    var contentStack = new StackPanel { Spacing = 4 };
                    foreach (var sub in listItem)
                    {
                        if (RenderBlock(sub, theme, fontSize) is { } subEl)
                        {
                            contentStack.Children.Add(subEl);
                        }
                    }

                    Grid.SetColumn(contentStack, 1);
                    row.Children.Add(contentStack);
                    listStack.Children.Add(row);
                }

                return listStack;

            case Table table:
                return RenderTable(table, theme, fontSize - 0.5);

            case ThematicBreakBlock:
                return new Border
                {
                    Height = 1,
                    Background = theme.Brush("MochiBorderBrush"),
                    Margin = new Thickness(0, 4, 0, 4),
                };

            default:
                return null;
        }
    }

    private static UIElement RenderCodeBlock(string code, string? language, ThemeService theme)
    {
        var copyButton = new Button
        {
            Content = "复制",
            FontSize = 11.5,
            Padding = new Thickness(8, 2, 8, 2),
            CornerRadius = new CornerRadius(5),
            Background = theme.Brush("MochiSurfaceBrush"),
            BorderBrush = theme.Brush("MochiBorderBrush"),
            BorderThickness = new Thickness(1),
            Foreground = theme.Brush("MochiTextSecondaryBrush"),
        };
        copyButton.Click += (_, _) =>
        {
            try
            {
                var pkg = new DataPackage();
                pkg.SetText(code);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(pkg);
                copyButton.Content = "已复制";
                var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
                timer.Tick += (_, _) =>
                {
                    copyButton.Content = "复制";
                    timer.Stop();
                };
                timer.Start();
            }
            catch (Exception)
            {
            }
        };

        var header = new Grid
        {
            Background = theme.Brush("MochiSurfaceAltBrush"),
            Padding = new Thickness(12, 5, 8, 5),
            BorderBrush = theme.Brush("MochiBorderBrush"),
            BorderThickness = new Thickness(0, 0, 0, 1),
        };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(language) ? "code" : language.Trim(),
            FontSize = 11.5,
            Foreground = theme.Brush("MochiTextMutedBrush"),
            VerticalAlignment = VerticalAlignment.Center,
        });
        Grid.SetColumn(copyButton, 1);
        header.Children.Add(copyButton);

        var codeView = new TextBlock
        {
            Text = code,
            FontFamily = Application.Current.Resources["MochiMonoFontFamily"] as FontFamily ?? new FontFamily("Consolas"),
            FontSize = 12.5,
            IsTextSelectionEnabled = true,
            Foreground = theme.Brush("MochiTextBrush"),
            LineHeight = 19,
        };

        var scroller = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(12, 10, 12, 10),
            Content = codeView,
        };

        var stack = new StackPanel();
        stack.Children.Add(header);
        stack.Children.Add(scroller);

        return new Border
        {
            Background = theme.Brush("MochiCodeBgBrush"),
            BorderBrush = theme.Brush("MochiBorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Child = stack,
        };
    }

    private static UIElement RenderTable(Table table, ThemeService theme, double fontSize)
    {
        var grid = new Grid();
        var colCount = table.OfType<TableRow>().Select(r => r.Count).DefaultIfEmpty(0).Max();
        if (colCount == 0)
        {
            return new Grid();
        }

        for (var c = 0; c < colCount; c++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        var rowIdx = 0;
        foreach (var obj in table)
        {
            if (obj is not TableRow row)
            {
                continue;
            }

            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var colIdx = 0;
            foreach (var cellObj in row)
            {
                if (cellObj is not TableCell cell)
                {
                    continue;
                }

                var cellText = CreateRichText(fontSize, theme);
                if (row.IsHeader)
                {
                    cellText.FontWeight = FontWeights.SemiBold;
                }

                var p = new Paragraph();
                foreach (var block in cell)
                {
                    if (block is ParagraphBlock pb)
                    {
                        AppendInlines(p.Inlines, pb.Inline, theme);
                    }
                }

                cellText.Blocks.Add(p);
                var border = new Border
                {
                    Background = row.IsHeader ? theme.Brush("MochiSurfaceAltBrush") : theme.Brush("MochiSurfaceBrush"),
                    BorderBrush = theme.Brush("MochiBorderBrush"),
                    BorderThickness = new Thickness(0, 0, colIdx < colCount - 1 ? 1 : 0, 1),
                    Padding = new Thickness(10, 6, 10, 6),
                    Child = cellText,
                };
                Grid.SetRow(border, rowIdx);
                Grid.SetColumn(border, colIdx);
                grid.Children.Add(border);
                colIdx++;
            }

            rowIdx++;
        }

        return new Border
        {
            BorderBrush = theme.Brush("MochiBorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Child = grid,
        };
    }

    private static RichTextBlock CreateRichText(double fontSize, ThemeService theme) => new()
    {
        FontSize = fontSize,
        Foreground = theme.Brush("MochiTextBrush"),
        IsTextSelectionEnabled = true,
        TextWrapping = TextWrapping.Wrap,
    };

    private static void AppendInlines(InlineCollection target, ContainerInline? container, ThemeService theme)
    {
        if (container is null)
        {
            return;
        }

        foreach (MdInline inline in container)
        {
            switch (inline)
            {
                case LiteralInline literal:
                    target.Add(new Run { Text = literal.Content.ToString() });
                    break;

                case CodeInline code:
                    target.Add(new Run
                    {
                        Text = code.Content,
                        FontFamily = Application.Current.Resources["MochiMonoFontFamily"] as FontFamily ?? new FontFamily("Consolas"),
                        Foreground = theme.Brush("MochiInfoBrush"),
                    });
                    break;

                case LineBreakInline:
                    target.Add(new LineBreak());
                    break;

                case EmphasisInline emphasis:
                    Span span = emphasis.DelimiterCount >= 2 ? new Bold() : new Italic();
                    AppendInlines(span.Inlines, emphasis, theme);
                    target.Add(span);
                    break;

                case LinkInline link:
                    if (NetworkGuard.IsHttpOrHttps(link.Url, out var safeUri) && safeUri is not null)
                    {
                        var hyperlink = new Hyperlink
                        {
                            NavigateUri = safeUri,
                            Foreground = theme.Brush("MochiInfoBrush"),
                        };
                        AppendInlines(hyperlink.Inlines, link, theme);
                        target.Add(hyperlink);
                    }
                    else
                    {
                        AppendInlines(target, link, theme);
                    }

                    break;

                case ContainerInline nested:
                    AppendInlines(target, nested, theme);
                    break;
            }
        }
    }
}
