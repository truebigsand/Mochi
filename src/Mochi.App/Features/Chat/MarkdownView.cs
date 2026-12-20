using System.Text;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Extensions.TaskLists;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Mochi.App.Theme;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI.Text;
using MdBlock = Markdig.Syntax.Block;
using FontWeights = Microsoft.UI.Text.FontWeights;

namespace Mochi.App.Features.Chat;

public sealed class MarkdownView : ContentControl
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables()
        .UseEmphasisExtras()
        .UseAutoLinks()
        .UseTaskLists()
        .Build();

    private static readonly FontFamily MonoFont = new("Consolas");
    private string _markdown = "";
    private bool _dark;

    public MarkdownView()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        IsTabStop = false;
        _dark = ResolveInitialDark();
        ActualThemeChanged += (_, _) => SyncThemeAndRender();
        Loaded += (_, _) => SyncThemeAndRender();
    }

    public void SetMarkdown(string? markdown)
    {
        markdown ??= "";
        if (_markdown == markdown)
        {
            return;
        }

        _markdown = markdown;
        _dark = ResolveCurrentDark();
        Render();
    }

    private bool ResolveInitialDark()
    {
        if (ActualTheme is ElementTheme.Dark)
        {
            return true;
        }

        if (ActualTheme is ElementTheme.Light)
        {
            return false;
        }

        return Application.Current?.RequestedTheme == ApplicationTheme.Dark;
    }

    private bool ResolveCurrentDark()
    {
        if (ActualTheme is ElementTheme.Dark)
        {
            return true;
        }

        if (ActualTheme is ElementTheme.Light)
        {
            return false;
        }

        return _dark;
    }

    private void SyncThemeAndRender()
    {
        var dark = ActualTheme == ElementTheme.Dark;
        if (dark != _dark)
        {
            _dark = dark;
            Render();
        }
    }

    private void Render()
    {
        if (string.IsNullOrEmpty(_markdown))
        {
            Content = null;
            return;
        }

        var document = Markdown.Parse(_markdown, Pipeline);
        Content = BuildBlocks(document, _dark);
    }

    private static StackPanel BuildBlocks(IEnumerable<MdBlock> blocks, bool dark)
    {
        var panel = new StackPanel { Spacing = 6 };
        foreach (var block in blocks)
        {
            AddBlock(panel, block, dark);
        }

        return panel;
    }

    private static void AddBlock(StackPanel panel, MdBlock block, bool dark)
    {
        switch (block)
        {
            case HeadingBlock heading:
            {
                var sizes = new[] { 22.0, 19.0, 16.0, 14.5, 14.0, 13.5 };
                var headingText = new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap,
                    IsTextSelectionEnabled = true,
                    FontSize = sizes[Math.Clamp(heading.Level - 1, 0, sizes.Length - 1)],
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0, 6, 0, 0),
                };
                AddInlines(headingText.Inlines, heading.Inline, dark);
                panel.Children.Add(headingText);
                break;
            }
            case ParagraphBlock paragraph:
            {
                var paragraphText = new TextBlock
                {
                    TextWrapping = TextWrapping.Wrap,
                    IsTextSelectionEnabled = true,
                    FontSize = 14,
                };
                AddInlines(paragraphText.Inlines, paragraph.Inline, dark);
                panel.Children.Add(paragraphText);
                break;
            }
            case ListBlock list:
                panel.Children.Add(BuildList(list, dark));
                break;
            case QuoteBlock quote:
            {
                var content = BuildBlocks(quote, dark);
                content.Padding = new Thickness(12, 2, 0, 2);
                panel.Children.Add(new Border
                {
                    BorderBrush = MochiPalette.Accent(dark),
                    BorderThickness = new Thickness(3, 0, 0, 0),
                    Padding = new Thickness(8, 2, 0, 2),
                    Child = content,
                });
                break;
            }
            case FencedCodeBlock fenced:
                panel.Children.Add(BuildCodeBlock(fenced.Info ?? "", fenced.Lines.ToString(), dark));
                break;
            case CodeBlock code:
                panel.Children.Add(BuildCodeBlock("", code.Lines.ToString(), dark));
                break;
            case ThematicBreakBlock:
                panel.Children.Add(new Border { Height = 1, Background = MochiPalette.CardStroke(dark), Margin = new Thickness(0, 6, 0, 6) });
                break;
            case Table table:
                panel.Children.Add(BuildTable(table, dark));
                break;
            case HtmlBlock html:
                panel.Children.Add(new TextBlock { Text = html.Lines.ToString(), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, Opacity = 0.85 });
                break;
            case ContainerBlock container:
                panel.Children.Add(BuildBlocks(container, dark));
                break;
        }
    }

    private static StackPanel BuildList(ListBlock list, bool dark)
    {
        var panel = new StackPanel { Spacing = 4, Margin = new Thickness(6, 0, 0, 0) };
        var index = int.TryParse(list.OrderedStart, out var start) ? start : 1;
        foreach (var item in list.OfType<ListItemBlock>())
        {
            var isTaskItem = item.FirstOrDefault() is ParagraphBlock { Inline.FirstChild: TaskList };
            var row = new Grid { ColumnSpacing = 6 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var marker = new TextBlock
            {
                Text = isTaskItem ? "" : (list.IsOrdered ? $"{index}." : "•"),
                FontSize = 14,
                Foreground = MochiPalette.SecondaryText(dark),
                MinWidth = isTaskItem ? 0 : 16,
            };
            Grid.SetColumn(marker, 0);
            var content = BuildBlocks(item, dark);
            Grid.SetColumn(content, 1);
            row.Children.Add(marker);
            row.Children.Add(content);
            panel.Children.Add(row);
            index++;
        }

        return panel;
    }

    private static Border BuildCodeBlock(string info, string code, bool dark)
    {
        var language = info.Trim().Split([' ', '\t'], 2, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        var header = new Grid { Padding = new Thickness(12, 6, 8, 4) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var languageText = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(language) ? "code" : language,
            FontSize = 11,
            Foreground = MochiPalette.SecondaryText(dark),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var copy = new Button { Content = "复制", FontSize = 11, Padding = new Thickness(8, 2, 8, 2), MinHeight = 0 };
        var firstLine = code.Trim().Split('\n')[0].Trim();
        if (firstLine.Length > 24)
        {
            firstLine = firstLine[..24] + "…";
        }

        var languageLabel = string.IsNullOrWhiteSpace(language) ? "代码" : " " + language + " 代码";
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(copy, firstLine.Length == 0 ? "复制" + languageLabel : $"复制{languageLabel}：{firstLine}");
        ToolTipService.SetToolTip(copy, "复制代码");
        var resetTimer = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread()?.CreateTimer();
        if (resetTimer is not null)
        {
            resetTimer.Interval = TimeSpan.FromSeconds(2);
            resetTimer.IsRepeating = false;
            resetTimer.Tick += (_, _) => copy.Content = "复制";
            copy.Unloaded += (_, _) => resetTimer.Stop();
        }

        copy.Click += (_, _) =>
        {
            try
            {
                var package = new DataPackage();
                package.SetText(code);
                Clipboard.SetContent(package);
                copy.Content = "已复制";
            }
            catch (Exception)
            {
                copy.Content = "复制失败";
            }

            if (resetTimer is not null)
            {
                resetTimer.Stop();
                resetTimer.Start();
            }
        };
        Grid.SetColumn(copy, 1);
        header.Children.Add(languageText);
        header.Children.Add(copy);

        var codeText = new TextBlock
        {
            FontFamily = MonoFont,
            FontSize = 12.5,
            Foreground = MochiPalette.CodeText(dark),
            IsTextSelectionEnabled = true,
            TextWrapping = TextWrapping.NoWrap,
        };
        AddCodeRuns(codeText, code, language, dark);
        var scroll = new ScrollViewer
        {
            Content = codeText,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(12, 2, 12, 10),
        };
        var stack = new StackPanel();
        stack.Children.Add(header);
        stack.Children.Add(scroll);
        return new Border
        {
            Background = MochiPalette.CodeBackground(dark),
            BorderBrush = MochiPalette.CodeStroke(dark),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Child = stack,
            Margin = new Thickness(0, 2, 0, 2),
        };
    }

    private static ScrollViewer BuildTable(Table table, bool dark)
    {
        var rows = table.OfType<TableRow>().ToList();
        var columns = rows.Count == 0 ? 0 : rows.Max(row => row.OfType<TableCell>().Sum(cell => Math.Max(1, cell.ColumnSpan)));
        var grid = new Grid();
        for (var c = 0; c < columns; c++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Auto) });
        }

        for (var r = 0; r < rows.Count; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var row = rows[r];
            var column = 0;
            foreach (var cell in row.OfType<TableCell>())
            {
                var content = BuildBlocks(cell, dark);
                if (column < table.ColumnDefinitions.Count)
                {
                    content.HorizontalAlignment = table.ColumnDefinitions[column].Alignment switch
                    {
                        TableColumnAlign.Center => HorizontalAlignment.Center,
                        TableColumnAlign.Right => HorizontalAlignment.Right,
                        _ => HorizontalAlignment.Left,
                    };
                }

                var border = new Border
                {
                    Child = content,
                    Padding = new Thickness(8, 4, 8, 4),
                    BorderBrush = MochiPalette.CardStroke(dark),
                    BorderThickness = new Thickness(column == 0 ? 1 : 0, r == 0 ? 1 : 0, 1, 1),
                    Background = row.IsHeader ? MochiPalette.CodeBackground(dark) : MochiPalette.Card(dark),
                };
                Grid.SetRow(border, r);
                Grid.SetColumn(border, column);
                if (cell.ColumnSpan > 1)
                {
                    Grid.SetColumnSpan(border, cell.ColumnSpan);
                }

                grid.Children.Add(border);
                column += Math.Max(1, cell.ColumnSpan);
            }
        }

        return new ScrollViewer { Content = grid, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }

    private static void AddInlines(InlineCollection target, ContainerInline? container, bool dark)
    {
        if (container is null)
        {
            return;
        }

        for (var inline = container.FirstChild; inline is not null; inline = inline.NextSibling)
        {
            switch (inline)
            {
                case LiteralInline literal:
                    target.Add(new Run { Text = literal.Content.ToString() });
                    break;
                case EmphasisInline emphasis:
                {
                    var span = new Span();
                    if (emphasis.DelimiterChar == '~')
                    {
                        span.TextDecorations = TextDecorations.Strikethrough;
                    }
                    else if (emphasis.DelimiterCount >= 2)
                    {
                        span.FontWeight = FontWeights.Bold;
                    }
                    else
                    {
                        span.FontStyle = FontStyle.Italic;
                    }

                    AddInlines(span.Inlines, emphasis, dark);
                    target.Add(span);
                    break;
                }
                case CodeInline code:
                    target.Add(new Run { Text = code.Content ?? "", FontFamily = MonoFont, Foreground = MochiPalette.Accent(dark) });
                    break;
                case LinkInline link:
                {
                    if (link.IsImage)
                    {
                        var alt = ExtractPlainText(link);
                        target.Add(new Run { Text = string.IsNullOrWhiteSpace(alt) ? "[图片]" : $"[图片：{alt}]", Foreground = MochiPalette.SecondaryText(dark) });
                        break;
                    }

                    target.Add(CreateHyperlink(link, link.Url ?? "", dark));
                    break;
                }
                case AutolinkInline autolink:
                {
                    var text = autolink.Url;
                    if (TryParseSafeUri(text, out var uri))
                    {
                        var link = new Hyperlink { Foreground = MochiPalette.Accent(dark), NavigateUri = uri };
                        link.Inlines.Add(new Run { Text = text });
                        target.Add(link);
                    }
                    else
                    {
                        target.Add(new Run { Text = text });
                    }

                    break;
                }
                case LineBreakInline:
                    target.Add(new LineBreak());
                    break;
                case TaskList task:
                    target.Add(new Run { Text = task.Checked ? "☑ " : "☐ " });
                    break;
                case HtmlEntityInline entity:
                    target.Add(new Run { Text = entity.Transcoded.ToString() });
                    break;
                case ContainerInline nested:
                    AddInlines(target, nested, dark);
                    break;
            }
        }
    }

    private static string ExtractPlainText(ContainerInline container)
    {
        var builder = new StringBuilder();
        for (var child = container.FirstChild; child is not null; child = child.NextSibling)
        {
            if (child is LiteralInline lit)
            {
                builder.Append(lit.Content);
            }
            else if (child is ContainerInline nested)
            {
                builder.Append(ExtractPlainText(nested));
            }
        }

        return builder.ToString().Trim();
    }

    private static bool TryParseSafeUri(string? url, out Uri? uri)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var parsed)
            && parsed.Scheme is "http" or "https" or "mailto")
        {
            uri = parsed;
            return true;
        }

        uri = null;
        return false;
    }

    private static Microsoft.UI.Xaml.Documents.Inline CreateHyperlink(LinkInline link, string url, bool dark)
    {
        if (!TryParseSafeUri(url, out var uri))
        {
            var span = new Span();
            if (link.FirstChild is null)
            {
                span.Inlines.Add(new Run { Text = url });
            }
            else
            {
                AddInlines(span.Inlines, link, dark);
            }

            return span;
        }

        var hyperlink = new Hyperlink { Foreground = MochiPalette.Accent(dark), NavigateUri = uri };
        if (link.FirstChild is null)
        {
            hyperlink.Inlines.Add(new Run { Text = url });
        }
        else
        {
            AddInlines(hyperlink.Inlines, link, dark);
        }

        return hyperlink;
    }

    private static void AddCodeRuns(TextBlock target, string code, string language, bool dark)
    {
        var lang = NormalizeLanguage(language);
        if (lang is null)
        {
            target.Inlines.Add(new Run { Text = code });
            return;
        }

        var keywords = KeywordSets[lang];
        var slashComments = lang is "csharp" or "javascript";
        var hashComments = lang is "python" or "bash" or "powershell";
        var plain = new StringBuilder();
        var index = 0;

        void FlushPlain()
        {
            if (plain.Length > 0)
            {
                target.Inlines.Add(new Run { Text = plain.ToString() });
                plain.Clear();
            }
        }

        while (index < code.Length)
        {
            var ch = code[index];
            if (slashComments && ch == '/' && index + 1 < code.Length && code[index + 1] == '/')
            {
                FlushPlain();
                var end = code.IndexOf('\n', index);
                if (end < 0) end = code.Length;
                AddRun(target, code[index..end], MochiPalette.Comment(dark));
                index = end;
                continue;
            }

            if (slashComments && ch == '/' && index + 1 < code.Length && code[index + 1] == '*')
            {
                FlushPlain();
                var end = code.IndexOf("*/", index + 2, StringComparison.Ordinal);
                end = end < 0 ? code.Length : end + 2;
                AddRun(target, code[index..end], MochiPalette.Comment(dark));
                index = end;
                continue;
            }

            if (hashComments && ch == '#' && !(index > 0 && code[index - 1] is '{' or '$'))
            {
                FlushPlain();
                var end = code.IndexOf('\n', index);
                if (end < 0) end = code.Length;
                AddRun(target, code[index..end], MochiPalette.Comment(dark));
                index = end;
                continue;
            }

            if (lang == "csharp" && ch == '@' && index + 1 < code.Length && code[index + 1] == '"')
            {
                FlushPlain();
                var end = index + 2;
                while (end < code.Length)
                {
                    if (code[end] == '"')
                    {
                        if (end + 1 < code.Length && code[end + 1] == '"')
                        {
                            end += 2;
                            continue;
                        }

                        end++;
                        break;
                    }

                    end++;
                }

                AddRun(target, code[index..Math.Min(end, code.Length)], MochiPalette.String(dark));
                index = end;
                continue;
            }

            if (ch is '\"' or '\'' or '`')
            {
                FlushPlain();
                var quote = ch;
                var end = index + 1;
                while (end < code.Length)
                {
                    if (code[end] == '\\' && lang != "powershell")
                    {
                        end += 2;
                        continue;
                    }

                    if (code[end] == quote)
                    {
                        end++;
                        break;
                    }

                    end++;
                }

                end = Math.Min(end, code.Length);
                AddRun(target, code[index..end], MochiPalette.String(dark));
                index = end;
                continue;
            }

            if (char.IsDigit(ch))
            {
                FlushPlain();
                var end = index + 1;
                while (end < code.Length && IsNumberChar(code[end]))
                {
                    end++;
                }

                AddRun(target, code[index..end], MochiPalette.Number(dark));
                index = end;
                continue;
            }

            if (char.IsLetter(ch) || ch == '_' || ch == '$')
            {
                var end = index + 1;
                while (end < code.Length && (char.IsLetterOrDigit(code[end]) || code[end] is '_' or '-'))
                {
                    if (code[end] == '-' && lang != "powershell")
                    {
                        break;
                    }

                    end++;
                }

                var word = code[index..end];
                if (keywords.Contains(word))
                {
                    FlushPlain();
                    AddRun(target, word, MochiPalette.Keyword(dark));
                }
                else
                {
                    plain.Append(word);
                }

                index = end;
                continue;
            }

            plain.Append(ch);
            index++;
        }

        FlushPlain();
    }

    private static bool IsNumberChar(char ch)
        => char.IsAsciiHexDigit(ch) || ch is '.' or '_' or 'x' or 'X' or 'b' or 'B' or 'L' or 'l' or 'f' or 'F' or 'm' or 'M';

    private static void AddRun(TextBlock target, string text, Brush brush)
    {
        target.Inlines.Add(new Run { Text = text, Foreground = brush });
    }

    private static string? NormalizeLanguage(string language)
    {
        var lang = language.Trim().ToLowerInvariant();
        return lang switch
        {
            "c#" or "csharp" or "cs" => "csharp",
            "json" => "json",
            "js" or "javascript" or "ts" or "typescript" or "jsx" or "tsx" => "javascript",
            "py" or "python" => "python",
            "powershell" or "ps1" or "pwsh" => "powershell",
            "sh" or "bash" or "shell" or "zsh" => "bash",
            _ => null,
        };
    }

    private static readonly Dictionary<string, HashSet<string>> KeywordSets = new(StringComparer.OrdinalIgnoreCase)
    {
        ["csharp"] = new([
            "using", "namespace", "class", "struct", "record", "public", "private", "protected", "internal", "static", "void", "var",
            "new", "return", "if", "else", "for", "foreach", "while", "switch", "case", "break", "continue", "async", "await", "try",
            "catch", "finally", "throw", "true", "false", "null", "int", "string", "bool", "double", "decimal", "long", "float", "char",
            "object", "interface", "enum", "get", "set", "readonly", "const", "override", "virtual", "sealed", "partial", "this", "base",
            "in", "out", "ref", "is", "as",
        ]),
        ["json"] = new(["true", "false", "null"]),
        ["javascript"] = new([
            "const", "let", "var", "function", "return", "if", "else", "for", "while", "new", "class", "extends", "import", "export",
            "from", "default", "async", "await", "try", "catch", "finally", "throw", "true", "false", "null", "undefined", "this",
            "typeof", "instanceof", "of", "in", "switch", "case", "break", "continue",
        ]),
        ["python"] = new([
            "def", "class", "return", "if", "elif", "else", "for", "while", "import", "from", "as", "with", "try", "except", "finally",
            "raise", "lambda", "yield", "async", "await", "pass", "break", "continue", "True", "False", "None", "and", "or", "not", "in", "is",
        ]),
        ["bash"] = new([
            "if", "then", "else", "fi", "for", "do", "done", "while", "case", "esac", "function", "echo", "export", "local", "return",
            "exit", "set", "source", "cd",
        ]),
        ["powershell"] = new(StringComparer.OrdinalIgnoreCase)
        {
            "if", "elseif", "else", "for", "foreach", "while", "switch", "function", "param", "return", "try", "catch", "finally",
            "throw", "Write-Output", "Write-Host", "Get-Item", "Get-ChildItem", "Set-Content", "Get-Content", "$true", "$false", "$null",
        },
    };
}
