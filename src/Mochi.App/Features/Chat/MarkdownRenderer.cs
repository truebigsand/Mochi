using System.Text.RegularExpressions;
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

    private static DispatcherTimer? _copyFeedbackTimer;
    private static WeakReference<Button>? _lastCopiedButton;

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
                var index = list.IsOrdered && int.TryParse(list.OrderedStart, out var startIndex) ? startIndex : 1;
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
            Style = Application.Current.Resources["OutlineButtonStyle"] as Style,
            FontSize = 11,
            Padding = new Thickness(8, 2, 8, 2),
        };
        copyButton.Click += (_, _) =>
        {
            try
            {
                var pkg = new DataPackage();
                pkg.SetText(code);
                Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(pkg);
                ResetPreviousCopyButton();
                copyButton.Content = "已复制";
                _lastCopiedButton = new WeakReference<Button>(copyButton);
                _copyFeedbackTimer ??= CreateCopyFeedbackTimer(copyButton.DispatcherQueue);
                _copyFeedbackTimer.Stop();
                _copyFeedbackTimer.Start();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Copy code failed: {ex.Message}");
            }
        };

        var header = new Grid
        {
            Background = theme.Brush("MochiSurfaceAltBrush"),
            Padding = new Thickness(12, 5, 8, 5),
            BorderBrush = theme.Brush("MochiBorderBrush"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            CornerRadius = new CornerRadius(7, 7, 0, 0),
        };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(language) ? "code" : language.Trim(),
            FontSize = 11,
            Foreground = theme.Brush("MochiTextMutedBrush"),
            VerticalAlignment = VerticalAlignment.Center,
        });
        Grid.SetColumn(copyButton, 1);
        header.Children.Add(copyButton);

        var codeView = BuildHighlightedCode(code, language, theme);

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

    private static DispatcherTimer CreateCopyFeedbackTimer(Microsoft.UI.Dispatching.DispatcherQueue _)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        timer.Tick += (_, _) =>
        {
            ResetPreviousCopyButton();
            timer.Stop();
        };
        return timer;
    }

    private static void ResetPreviousCopyButton()
    {
        if (_lastCopiedButton is not null && _lastCopiedButton.TryGetTarget(out var prev))
        {
            prev.Content = "复制";
        }

        _lastCopiedButton = null;
    }

    private static readonly Regex HighlightRegexSlash = new(
        @"(?<comment>//[^\n]*)|(?<string>""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|(?<keyword>\b(?:var|const|let|public|private|internal|protected|static|readonly|sealed|class|struct|record|enum|interface|namespace|using|return|if|else|switch|case|default|for|foreach|while|try|catch|finally|throw|new|async|await|void|bool|int|string|function|true|false|null|import|export|from)\b)",
        RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(500));

    private static readonly Regex HighlightRegexHash = new(
        @"(?<comment>#[^\n]*)|(?<string>""(?:\\.|[^""\\])*""|'(?:\\.|[^'\\])*')|(?<keyword>\b(?:def|class|return|if|elif|else|for|while|try|except|finally|raise|import|from|as|with|async|await|True|False|None|function|param|foreach|in|switch|echo|export|local|fi|done|then)\b)",
        RegexOptions.Compiled,
        TimeSpan.FromMilliseconds(500));

    private static bool UsesHashComments(string? language)
        => (language ?? "").Trim().ToLowerInvariant() is
            "py" or "python" or "sh" or "bash" or "zsh" or "shell" or "ps1" or "pwsh" or "powershell"
            or "yaml" or "yml" or "toml" or "ini" or "rb" or "ruby" or "r" or "perl" or "makefile" or "dockerfile";

    private static UIElement BuildHighlightedCode(string code, string? language, ThemeService theme)
    {
        var font = Application.Current.Resources["MochiMonoFontFamily"] as FontFamily ?? new FontFamily("Consolas");
        var block = new RichTextBlock
        {
            FontFamily = font,
            FontSize = 13,
            IsTextSelectionEnabled = true,
            Foreground = theme.Brush("MochiTextBrush"),
            LineHeight = 19,
        };
        var paragraph = new Paragraph();

        if (code.Length > 12_000)
        {
            paragraph.Inlines.Add(new Run { Text = code });
            block.Blocks.Add(paragraph);
            return block;
        }

        try
        {
            var regex = UsesHashComments(language) ? HighlightRegexHash : HighlightRegexSlash;
            var lastIndex = 0;
            foreach (Match match in regex.Matches(code))
            {
                if (match.Index > lastIndex)
                {
                    paragraph.Inlines.Add(new Run { Text = code[lastIndex..match.Index] });
                }

                var brushKey = match.Groups["comment"].Success
                    ? "MochiCodeCommentBrush"
                    : match.Groups["string"].Success
                        ? "MochiCodeStringBrush"
                        : "MochiCodeKeywordBrush";

                paragraph.Inlines.Add(new Run
                {
                    Text = match.Value,
                    Foreground = theme.Brush(brushKey),
                });
                lastIndex = match.Index + match.Length;
            }

            if (lastIndex < code.Length)
            {
                paragraph.Inlines.Add(new Run { Text = code[lastIndex..] });
            }
        }
        catch (RegexMatchTimeoutException)
        {
            paragraph.Inlines.Clear();
            paragraph.Inlines.Add(new Run { Text = code });
        }

        block.Blocks.Add(paragraph);
        return block;
    }

    private static UIElement RenderTable(Table table, ThemeService theme, double fontSize)
    {
        var grid = new Grid();
        var rows = table.OfType<TableRow>().ToList();
        var colCount = rows.Select(r => r.Count).DefaultIfEmpty(0).Max();
        if (colCount == 0)
        {
            return new Grid();
        }

        for (var c = 0; c < colCount; c++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }

        var rowIdx = 0;
        foreach (var row in rows)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var colIdx = 0;
            foreach (var cellObj in row)
            {
                if (cellObj is not TableCell cell)
                {
                    continue;
                }

                var cellText = CreateRichText(fontSize, theme);
                cellText.MaxWidth = 320;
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
                    BorderThickness = new Thickness(0, 0, colIdx < colCount - 1 ? 1 : 0, rowIdx < rows.Count - 1 ? 1 : 0),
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
            HorizontalAlignment = HorizontalAlignment.Left,
            BorderBrush = theme.Brush("MochiBorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Child = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = grid,
            },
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
                    if (link.IsImage)
                    {
                        var alt = string.Concat(link.Descendants().OfType<LiteralInline>().Select(l => l.Content.ToString())).Trim();
                        target.Add(new Run
                        {
                            Text = alt.Length > 0 ? $"[图片：{alt}]" : "[图片]",
                            Foreground = theme.Brush("MochiTextMutedBrush"),
                        });
                    }
                    else if (NetworkGuard.IsHttpOrHttps(link.Url, out var safeUri) && safeUri is not null)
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
