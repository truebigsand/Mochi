using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Mochi.Core;
using Mochi.Core.Data;
using Windows.UI.Text;
using FontWeights = Microsoft.UI.Text.FontWeights;

namespace Mochi.App.Controls;

public sealed class MessageView : ContentControl
{
    private static readonly JsonSerializerOptions PrettyOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly bool _collapseTools;
    private readonly bool _hideTools;
    private readonly Func<MessageRecord, MessageBlock, ApprovalDecision, ApprovalScope, Task> _onApproval;
    private readonly List<(int Index, TextBlock Block)> _plainTexts = [];
    private MessageRecord _record;
    private string _signature;
    private bool _dark;

    public MessageView(
        MessageRecord record,
        bool collapseTools,
        Func<MessageRecord, MessageBlock, ApprovalDecision, ApprovalScope, Task> onApproval,
        bool hideTools = false)
    {
        _record = record;
        _collapseTools = collapseTools;
        _hideTools = hideTools;
        _onApproval = onApproval;
        _signature = BuildSignature(record);
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        IsTabStop = false;
        Loaded += (_, _) => SyncTheme();
        ActualThemeChanged += (_, _) => SyncTheme();
        Rebuild();
    }

    public void Update(MessageRecord record)
    {
        _record = record;
        var signature = BuildSignature(record);
        if (signature != _signature)
        {
            _signature = signature;
            Rebuild();
            return;
        }

        foreach (var (index, block) in _plainTexts)
        {
            if (index < _record.Blocks.Count)
            {
                var text = _record.Blocks[index].Text ?? "";
                if (block.Text != text)
                {
                    block.Text = text;
                }
            }
        }
    }

    private void SyncTheme()
    {
        var dark = ActualTheme == ElementTheme.Dark;
        if (dark != _dark)
        {
            _dark = dark;
            Rebuild();
        }
    }

    private static string BuildSignature(MessageRecord record)
    {
        var builder = new StringBuilder();
        builder.Append(record.Role).Append('|').Append(record.Status).Append('|').Append(record.Blocks.Count);
        foreach (var block in record.Blocks)
        {
            builder.Append('|').Append(block.Kind).Append(':').Append(block.CallId).Append(':').Append(block.RequestId).Append(':')
                .Append(block.Decision).Append(':').Append(block.Scope).Append(':').Append(block.IsError).Append(':')
                .Append(block.ToolName).Append(':').Append(block.Status).Append(':').Append(block.Result).Append(':')
                .Append(block.ErrorMessage).Append(':').Append(block.CardJson).Append(':').Append(block.AttachmentId);
            if (record.Status != MessageStatus.Streaming)
            {
                builder.Append(':').Append(block.Text?.Length ?? 0);
            }
        }

        return builder.ToString();
    }

    private void Rebuild()
    {
        _plainTexts.Clear();
        Content = _record.Role == MessageRole.User ? BuildUser(_record, _dark) : BuildAssistant(_record, _dark);
    }

    private static Border BuildUser(MessageRecord record, bool dark)
    {
        var text = string.Join("\n", record.Blocks.Where(block => block.Kind == BlockKind.Text).Select(block => block.Text));
        var references = record.Blocks.Where(block => block.Kind == BlockKind.Reference).Select(block => block.Text ?? "引用").ToList();
        var attachments = record.Blocks.Where(block => block.Kind == BlockKind.Attachment).Select(block => block.FileName ?? "附件").ToList();
        var panel = new StackPanel { Spacing = 6 };
        if (references.Count > 0)
        {
            panel.Children.Add(new TextBlock
            {
                Text = "引用：" + string.Join("、", references.Select(title => $"「{title}」")),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Foreground = MochiPalette.UserText(dark),
                Opacity = 0.7,
            });
        }

        if (attachments.Count > 0)
        {
            panel.Children.Add(new TextBlock
            {
                Text = "附件：" + string.Join("、", attachments),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Foreground = MochiPalette.UserText(dark),
                Opacity = 0.7,
            });
        }

        panel.Children.Add(new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            FontSize = 14,
            Foreground = MochiPalette.UserText(dark),
        });
        return new Border
        {
            Background = MochiPalette.UserBubble(dark),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(12, 9, 12, 9),
            HorizontalAlignment = HorizontalAlignment.Right,
            MaxWidth = 720,
            Child = panel,
        };
    }

    private StackPanel BuildAssistant(MessageRecord record, bool dark)
    {
        var root = new StackPanel { Spacing = 8 };
        var trace = new List<(int Index, MessageBlock Block)>();

        void FlushTrace()
        {
            if (trace.Count == 0)
            {
                return;
            }

            root.Children.Add(BuildToolTrace(trace, record, dark));
            trace.Clear();
        }

        for (var index = 0; index < record.Blocks.Count; index++)
        {
            var block = record.Blocks[index];
            if (block.Kind is BlockKind.ToolCall or BlockKind.ToolResult)
            {
                if (!_hideTools)
                {
                    trace.Add((index, block));
                }

                continue;
            }

            FlushTrace();
            switch (block.Kind)
            {
                case BlockKind.Text:
                    if (string.IsNullOrEmpty(block.Text))
                    {
                        break;
                    }

                    if (record.Status == MessageStatus.Streaming)
                    {
                        var streamingText = new TextBlock
                        {
                            Text = block.Text,
                            TextWrapping = TextWrapping.Wrap,
                            IsTextSelectionEnabled = true,
                            FontSize = 14,
                        };
                        _plainTexts.Add((index, streamingText));
                        root.Children.Add(streamingText);
                    }
                    else
                    {
                        var markdown = new MarkdownView();
                        markdown.SetMarkdown(block.Text);
                        root.Children.Add(markdown);
                    }

                    break;
                case BlockKind.ApprovalRequest:
                    root.Children.Add(BuildApproval(block, record, dark));
                    break;
                case BlockKind.Error:
                    root.Children.Add(new TextBlock
                    {
                        Text = "错误：" + (block.ErrorMessage ?? "未知错误"),
                        TextWrapping = TextWrapping.Wrap,
                        IsTextSelectionEnabled = true,
                        FontSize = 13,
                        Foreground = MochiPalette.Error(dark),
                    });
                    break;
                case BlockKind.Attachment:
                    root.Children.Add(new TextBlock
                    {
                        Text = "附件：" + (block.FileName ?? block.AttachmentId ?? ""),
                        FontSize = 12,
                        Foreground = MochiPalette.SecondaryText(dark),
                    });
                    break;
                case BlockKind.Card:
                    root.Children.Add(new Border
                    {
                        Background = MochiPalette.Card(dark),
                        BorderBrush = MochiPalette.CardStroke(dark),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(10),
                        Child = new TextBlock { Text = block.Text ?? "卡片", TextWrapping = TextWrapping.Wrap },
                    });
                    break;
            }
        }

        FlushTrace();
        if (root.Children.Count == 0 && record.Status == MessageStatus.Streaming)
        {
            root.Children.Add(new TextBlock
            {
                Text = "正在思考…",
                FontSize = 13,
                Foreground = MochiPalette.SecondaryText(dark),
            });
        }

        if (record.Status == MessageStatus.Interrupted)
        {
            root.Children.Add(new TextBlock
            {
                Text = "已停止生成",
                FontSize = 12,
                Foreground = MochiPalette.SecondaryText(dark),
            });
        }

        return root;
    }

    private Expander BuildToolTrace(List<(int Index, MessageBlock Block)> trace, MessageRecord record, bool dark)
    {
        var calls = trace.Count(item => item.Block.Kind == BlockKind.ToolCall);
        var results = trace.Where(item => item.Block.Kind == BlockKind.ToolResult).ToList();
        var header = new TextBlock
        {
            Text = calls > 0 ? $"工具调用 · {calls}" : $"工具结果 · {results.Count}",
            FontSize = 12,
            Foreground = MochiPalette.SecondaryText(dark),
        };
        var content = new StackPanel { Spacing = 8 };
        foreach (var (_, block) in trace)
        {
            if (block.Kind == BlockKind.ToolCall)
            {
                var item = new StackPanel { Spacing = 2 };
                item.Children.Add(new TextBlock
                {
                    Text = block.ToolName ?? "工具",
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 12,
                });
                item.Children.Add(new TextBlock
                {
                    Text = FormatArgs(block.ArgsJson),
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 11.5,
                    TextWrapping = TextWrapping.Wrap,
                    IsTextSelectionEnabled = true,
                    Foreground = MochiPalette.SecondaryText(dark),
                });
                foreach (var result in results.Where(result => result.Block.CallId == block.CallId))
                {
                    item.Children.Add(new TextBlock
                    {
                        Text = Truncate(result.Block.Result ?? "", 1500),
                        FontFamily = new FontFamily("Consolas"),
                        FontSize = 11.5,
                        TextWrapping = TextWrapping.Wrap,
                        IsTextSelectionEnabled = true,
                        Foreground = result.Block.IsError == true ? MochiPalette.Error(dark) : MochiPalette.SecondaryText(dark),
                    });
                }

                content.Children.Add(item);
            }
            else if (!trace.Any(call => call.Block.Kind == BlockKind.ToolCall && call.Block.CallId == block.CallId))
            {
                content.Children.Add(new TextBlock
                {
                    Text = Truncate(block.Result ?? "", 1500),
                    FontFamily = new FontFamily("Consolas"),
                    FontSize = 11.5,
                    TextWrapping = TextWrapping.Wrap,
                    IsTextSelectionEnabled = true,
                    Foreground = MochiPalette.SecondaryText(dark),
                });
            }
        }

        return new Expander
        {
            Header = header,
            IsExpanded = !_collapseTools,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = content,
        };
    }

    private Border BuildApproval(MessageBlock block, MessageRecord record, bool dark)
    {
        var compact = _hideTools;
        var panel = new StackPanel { Spacing = compact ? 4 : 6 };
        panel.Children.Add(new TextBlock
        {
            Text = "需要授权 · " + (block.ToolName ?? "工具"),
            FontWeight = FontWeights.SemiBold,
            FontSize = compact ? 12.5 : 13,
        });
        if (compact)
        {
            panel.Children.Add(new TextBlock
            {
                Text = FormatArgsCompact(block.ArgsJson),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                MaxLines = 3,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = MochiPalette.SecondaryText(dark),
            });
        }
        else
        {
            panel.Children.Add(new TextBlock
            {
                Text = FormatArgs(block.ArgsJson),
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
                Foreground = MochiPalette.SecondaryText(dark),
            });
        }

        if (block.Decision == "pending")
        {
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = compact ? 4 : 6 };
            var buttonFont = compact ? 11 : 12;
            var buttonPadding = compact ? new Thickness(7, 3, 7, 3) : new Thickness(10, 4, 10, 4);
            var allowOnce = new Button { Content = "允许一次", FontSize = buttonFont, Padding = buttonPadding };
            if (Application.Current.Resources.TryGetValue("AccentButtonStyle", out var style) && style is Style accentStyle)
            {
                allowOnce.Style = accentStyle;
            }

            var allowSession = new Button { Content = "本会话允许", FontSize = buttonFont, Padding = buttonPadding };
            var allowAlways = new Button { Content = "始终允许", FontSize = buttonFont, Padding = buttonPadding };
            var deny = new Button { Content = "拒绝", FontSize = buttonFont, Padding = buttonPadding };
            var all = new[] { allowOnce, allowSession, allowAlways, deny };
            void Decide(ApprovalDecision decision, ApprovalScope scope)
            {
                foreach (var button in all)
                {
                    button.IsEnabled = false;
                }

                _ = _onApproval(record, block, decision, scope);
            }

            allowOnce.Click += (_, _) => Decide(ApprovalDecision.Approved, ApprovalScope.Once);
            allowSession.Click += (_, _) => Decide(ApprovalDecision.Approved, ApprovalScope.Session);
            allowAlways.Click += (_, _) => Decide(ApprovalDecision.Approved, ApprovalScope.Always);
            deny.Click += (_, _) => Decide(ApprovalDecision.Denied, ApprovalScope.Once);
            buttons.Children.Add(allowOnce);
            buttons.Children.Add(allowSession);
            buttons.Children.Add(allowAlways);
            buttons.Children.Add(deny);
            panel.Children.Add(buttons);
        }
        else
        {
            var label = block.Decision switch
            {
                "approved" => "已允许（" + ScopeLabel(block.Scope) + "）",
                "denied" => "已拒绝（" + ScopeLabel(block.Scope) + "）",
                _ => "已取消",
            };
            panel.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 12,
                Foreground = MochiPalette.SecondaryText(dark),
            });
        }

        return new Border
        {
            Background = MochiPalette.Card(dark),
            BorderBrush = MochiPalette.CardStroke(dark),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(compact ? 8 : 10),
            Padding = compact ? new Thickness(9, 7, 9, 7) : new Thickness(12, 10, 12, 10),
            Child = panel,
        };
    }

    private static string ScopeLabel(string? scope) => scope switch
    {
        "session" => "本会话",
        "always" => "始终",
        _ => "本次",
    };

    private static string FormatArgs(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return "（无参数）";
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            return Truncate(JsonSerializer.Serialize(document.RootElement, PrettyOptions), 700);
        }
        catch (JsonException)
        {
            return Truncate(json, 700);
        }
    }

    private static string FormatArgsCompact(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return "（无参数）";
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in document.RootElement.EnumerateObject())
                {
                    var raw = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() : property.Value.GetRawText();
                    if (!string.IsNullOrWhiteSpace(raw))
                    {
                        var flat = raw.Replace("\r", " ").Replace("\n", " ").Trim();
                        return Truncate(property.Name + "：" + flat, 140);
                    }
                }
            }

            return Truncate(document.RootElement.GetRawText().Replace("\r", " ").Replace("\n", " "), 140);
        }
        catch (JsonException)
        {
            return Truncate(json, 140);
        }
    }

    private static string Truncate(string text, int maxLength)
        => text.Length <= maxLength ? text : text[..maxLength] + "…";
}