using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Mochi.App.Theme;
using Mochi.Core.Domain;
using Windows.ApplicationModel.DataTransfer;
using Mochi.App.Common;

namespace Mochi.App.Features.Chat;

public sealed class MessageRenderer(
    AppHost host,
    Func<string, ApprovalDecision, ApprovalScope, Task> onApproval,
    Func<string, string, Task> onCardAnswer,
    Func<string, Task> onCardCancel,
    Func<int, Task> onUndo,
    Func<int, Task> onFork,
    Func<int, Task> onRegenerate)
{
    private readonly HashSet<string> _expandedCallIds = new(StringComparer.Ordinal);

    public void ResetTransientState() => _expandedCallIds.Clear();

    public UIElement Render(MessageEntry message, double maxWidth)
        => message.Role == MessageRole.User
            ? RenderUserMessage(message, maxWidth)
            : RenderAssistantMessage(message, maxWidth);

    private UIElement RenderUserMessage(MessageEntry message, double maxWidth)
    {
        var theme = host.Theme;
        var body = new StackPanel { Spacing = 6 };
        var mainText = string.Join("\n", message.Blocks.Where(b => b.Kind == BlockKind.Text && !string.IsNullOrWhiteSpace(b.Text)).Select(b => b.Text));
        TextBlock? textBlock = null;
        if (!string.IsNullOrWhiteSpace(mainText))
        {
            textBlock = new TextBlock
            {
                Text = mainText,
                FontSize = 14,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
                Foreground = theme.Brush("MochiTextBrush"),
                LineHeight = 22,
            };
            body.Children.Add(textBlock);
        }

        var refs = message.Blocks.Where(b => b.Kind == BlockKind.Reference).ToList();
        var atts = message.Blocks.Where(b => b.Kind == BlockKind.Attachment).ToList();
        if (refs.Count > 0 || atts.Count > 0)
        {
            var chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            foreach (var r in refs)
            {
                chips.Children.Add(MakePill($"@{r.Text ?? r.RefKind}", theme));
            }

            foreach (var a in atts)
            {
                chips.Children.Add(MakePill(a.FileName ?? "附件", theme));
            }

            body.Children.Add(new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = chips,
            });
        }

        (string Label, string Glyph, Action Handler)[] userActions =
        [
            ("复制", "\uE8C8", () => CopyText(!string.IsNullOrEmpty(textBlock?.SelectedText) ? textBlock.SelectedText : mainText)),
            ("撤销到此", "\uE7A7", () => _ = onUndo(message.Seq)),
            ("分叉", "\uF003", () => _ = onFork(message.Seq)),
            ("重新生成", "\uE72C", () => _ = onRegenerate(message.Seq)),
        ];

        var bubble = new Border
        {
            Background = theme.Brush("MochiUserBubbleBrush"),
            BorderBrush = theme.Brush("MochiBorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 10, 14, 10),
            MaxWidth = Math.Min(640, maxWidth * 0.82),
            HorizontalAlignment = HorizontalAlignment.Right,
            Child = body,
            ContextFlyout = BuildUserMessageMenu(userActions, theme),
        };
        if (textBlock is not null)
        {
            textBlock.ContextFlyout = BuildUserMessageMenu(userActions, theme);
        }

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 2, 0, 0),
        };
        actions.Children.Add(MakeIconAction("复制", "\uE8C8", () => CopyText(mainText), theme));
        actions.Children.Add(MakeIconAction("撤销到此", "\uE7A7", () => _ = onUndo(message.Seq), theme));
        actions.Children.Add(MakeIconAction("分叉", "\uF003", () => _ = onFork(message.Seq), theme));
        actions.Children.Add(MakeIconAction("重新生成", "\uE72C", () => _ = onRegenerate(message.Seq), theme));

        var container = new StackPanel { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 4) };
        container.Children.Add(bubble);
        container.Children.Add(actions);
        return container;
    }

    private UIElement RenderAssistantMessage(MessageEntry message, double maxWidth)
    {
        var theme = host.Theme;
        var root = new StackPanel { Spacing = 8, Margin = new Thickness(0, 4, 0, 8), MaxWidth = maxWidth };

        var results = message.Blocks
            .Where(b => b.Kind == BlockKind.ToolResult && !string.IsNullOrEmpty(b.CallId))
            .GroupBy(b => b.CallId!)
            .ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);

        foreach (var block in message.Blocks)
        {
            switch (block.Kind)
            {
                case BlockKind.Text:
                    if (!string.IsNullOrWhiteSpace(block.Text))
                    {
                        root.Children.Add(MarkdownRenderer.Render(block.Text, theme, 14));
                    }

                    break;

                case BlockKind.ToolCall:
                    var matchingResult = block.CallId is not null && results.TryGetValue(block.CallId, out var r) ? r : null;
                    root.Children.Add(RenderToolCall(block, matchingResult, theme));
                    break;

                case BlockKind.ApprovalRequest:
                    root.Children.Add(RenderApproval(block, theme));
                    break;

                case BlockKind.Card:
                    root.Children.Add(RenderCard(block, theme));
                    break;

                case BlockKind.Error:
                    root.Children.Add(new Border
                    {
                        Background = theme.Brush("MochiDangerSoftBrush"),
                        BorderBrush = theme.Brush("MochiDangerBrush"),
                        BorderThickness = new Thickness(1),
                        CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(12, 8, 12, 8),
                        Child = new TextBlock
                        {
                            Text = block.ErrorMessage ?? "发生未知错误。",
                            FontSize = 13,
                            TextWrapping = TextWrapping.Wrap,
                            Foreground = theme.Brush("MochiDangerBrush"),
                        },
                    });
                    break;
            }
        }

        if (message.Status == MessageStatus.Streaming && message.Blocks.Count == 0)
        {
            root.Children.Add(new TextBlock
            {
                Text = "正在思考…",
                FontSize = 13,
                Foreground = theme.Brush("MochiTextMutedBrush"),
            });
        }
        else if (message.Status == MessageStatus.Interrupted)
        {
            root.Children.Add(new TextBlock
            {
                Text = "已停止生成",
                FontSize = 12,
                Foreground = theme.Brush("MochiTextMutedBrush"),
            });
        }

        return root;
    }

    private UIElement RenderToolCall(MessageBlock call, MessageBlock? result, ThemeService theme)
    {
        var isError = result?.IsError == true || call.Status == "error";
        var isRunning = call.Status == "running";
        var statusBrushKey = isError ? "MochiDangerBrush" : isRunning ? "MochiInfoBrush" : "MochiSuccessBrush";

        var header = new Grid { ColumnSpacing = 8 };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        header.Children.Add(new Border
        {
            Width = 6,
            Height = 6,
            CornerRadius = new CornerRadius(3),
            Background = theme.Brush(statusBrushKey),
            VerticalAlignment = VerticalAlignment.Center,
        });

        var nameText = new TextBlock
        {
            Text = call.ToolName ?? "tool",
            FontFamily = Application.Current.Resources["MochiMonoFontFamily"] as FontFamily ?? new FontFamily("Consolas"),
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = theme.Brush("MochiTextBrush"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(nameText, 1);
        header.Children.Add(nameText);

        var riskBadge = MakeRiskBadge(call.ToolRisk, theme);
        Grid.SetColumn(riskBadge, 2);
        header.Children.Add(riskBadge);

        var statusText = new TextBlock
        {
            Text = isError ? "失败" : isRunning ? "执行中" : call.Status == "interrupted" ? "已中断" : "已完成",
            FontSize = 12,
            Foreground = theme.Brush("MochiTextMutedBrush"),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(statusText, 3);
        header.Children.Add(statusText);

        var details = new StackPanel { Spacing = 6, Margin = new Thickness(0, 6, 0, 0) };
        if (!string.IsNullOrWhiteSpace(call.ArgsJson))
        {
            details.Children.Add(MakeMonoBox("参数", call.ArgsJson, theme));
        }

        if (result is not null && !string.IsNullOrWhiteSpace(result.Result))
        {
            details.Children.Add(MakeMonoBox(isError ? "错误输出" : "返回结果", result.Result, theme));
        }

        var expander = new Expander
        {
            Header = header,
            Content = details,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Background = theme.Brush("MochiSurfaceAltBrush"),
            BorderBrush = theme.Brush("MochiBorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 4, 10, 4),
            IsExpanded = !string.IsNullOrEmpty(call.CallId) && _expandedCallIds.Contains(call.CallId),
        };
        if (!string.IsNullOrEmpty(call.CallId))
        {
            var callId = call.CallId;
            expander.Expanding += (_, _) => _expandedCallIds.Add(callId);
            expander.Collapsed += (_, _) => _expandedCallIds.Remove(callId);
        }

        return expander;
    }

    private UIElement RenderApproval(MessageBlock block, ThemeService theme)
    {
        var stack = new StackPanel { Spacing = 8 };
        var topRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        topRow.Children.Add(new TextBlock
        {
            Text = "需要授权",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = theme.Brush("MochiWarningBrush"),
            VerticalAlignment = VerticalAlignment.Center,
        });
        topRow.Children.Add(new TextBlock
        {
            Text = block.ToolName ?? "tool",
            FontFamily = Application.Current.Resources["MochiMonoFontFamily"] as FontFamily ?? new FontFamily("Consolas"),
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = theme.Brush("MochiTextBrush"),
            VerticalAlignment = VerticalAlignment.Center,
        });
        topRow.Children.Add(MakeRiskBadge(block.ToolRisk, theme));
        stack.Children.Add(topRow);

        if (!string.IsNullOrWhiteSpace(block.ArgsJson))
        {
            stack.Children.Add(MakeMonoBox("调用参数", block.ArgsJson, theme));
        }

        if (block.Decision == "pending" && !string.IsNullOrEmpty(block.RequestId))
        {
            var reqId = block.RequestId;
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            buttons.Children.Add(MakeApprovalButton("允许一次", true, () => _ = onApproval(reqId, ApprovalDecision.Approved, ApprovalScope.Once), theme));
            buttons.Children.Add(MakeApprovalButton("本会话允许", false, () => _ = onApproval(reqId, ApprovalDecision.Approved, ApprovalScope.Session), theme));
            buttons.Children.Add(MakeApprovalButton("始终允许", false, () => _ = onApproval(reqId, ApprovalDecision.Approved, ApprovalScope.Always), theme));
            buttons.Children.Add(MakeApprovalButton("拒绝", false, () => _ = onApproval(reqId, ApprovalDecision.Denied, ApprovalScope.Once), theme, danger: true));
            buttons.Children.Add(MakeApprovalButton("始终拒绝", false, () => _ = onApproval(reqId, ApprovalDecision.Denied, ApprovalScope.Always), theme, danger: true));
            stack.Children.Add(new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = buttons,
            });
        }
        else
        {
            var label = block.Decision switch
            {
                "approved" => "已允许",
                "denied" => "已拒绝",
                "expired" => "已过期",
                _ => "已处理",
            };
            var scope = block.Scope switch
            {
                "session" => " · 本会话",
                "always" => " · 始终",
                "once" => " · 一次",
                _ => "",
            };
            stack.Children.Add(new TextBlock
            {
                Text = label + scope,
                FontSize = 12,
                Foreground = theme.Brush("MochiTextMutedBrush"),
            });
        }

        return new Border
        {
            Background = block.Decision == "pending" ? theme.Brush("MochiWarningSoftBrush") : theme.Brush("MochiSurfaceAltBrush"),
            BorderBrush = block.Decision == "pending" ? theme.Brush("MochiWarningBrush") : theme.Brush("MochiBorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 10, 12, 10),
            Child = stack,
        };
    }

    private UIElement RenderCard(MessageBlock block, ThemeService theme)
    {
        var spec = CardSpecCodec.TryParse(block.CardJson);
        if (spec is null)
        {
            return new TextBlock { Text = block.Text ?? "交互卡片", FontSize = 13, Foreground = theme.Brush("MochiTextMutedBrush") };
        }

        var stack = new StackPanel { Spacing = 10 };
        stack.Children.Add(new TextBlock
        {
            Text = spec.Title,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = theme.Brush("MochiTextBrush"),
        });

        if (block.Decision == "pending" && !string.IsNullOrEmpty(block.RequestId))
        {
            var selections = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var q in spec.Questions)
            {
                var qId = q.Id ?? q.Question ?? "q";
                selections[qId] = [];

                var qPanel = new StackPanel { Spacing = 5 };
                qPanel.Children.Add(new TextBlock
                {
                    Text = q.Question ?? "",
                    FontSize = 13,
                    Foreground = theme.Brush("MochiTextSecondaryBrush"),
                    TextWrapping = TextWrapping.Wrap,
                });

                var optionsPanel = new StackPanel { Spacing = 4 };
                foreach (var opt in q.Options ?? [])
                {
                    var optLabel = opt.Label;
                    if (q.Type == "multi")
                    {
                        var cb = new CheckBox
                        {
                            Content = optLabel,
                            FontSize = 13,
                        };
                        cb.Checked += (_, _) =>
                        {
                            if (!selections[qId].Contains(optLabel)) selections[qId].Add(optLabel);
                        };
                        cb.Unchecked += (_, _) => selections[qId].Remove(optLabel);
                        optionsPanel.Children.Add(cb);
                    }
                    else
                    {
                        var rb = new RadioButton
                        {
                            Content = optLabel,
                            GroupName = block.RequestId + "_" + qId,
                            FontSize = 13,
                        };
                        rb.Checked += (_, _) =>
                        {
                            selections[qId].Clear();
                            selections[qId].Add(optLabel);
                        };
                        optionsPanel.Children.Add(rb);
                    }
                }

                qPanel.Children.Add(optionsPanel);
                stack.Children.Add(qPanel);
            }

            var reqId = block.RequestId;
            var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            btnRow.Children.Add(MakeApprovalButton("提交回答", true, () =>
            {
                var answers = spec.Questions.Select(q =>
                {
                    var qId = q.Id ?? q.Question ?? "q";
                    return new CardAnswer
                    {
                        Id = qId,
                        Question = q.Question ?? "",
                        Type = q.Type,
                        Values = selections.TryGetValue(qId, out var vals) ? vals.ToList() : [],
                    };
                }).ToList();
                var json = CardSpecCodec.SerializeAnswers(answers);
                _ = onCardAnswer(reqId, json);
            }, theme));
            btnRow.Children.Add(MakeApprovalButton("跳过", false, () => _ = onCardCancel(reqId), theme));
            stack.Children.Add(btnRow);
        }
        else
        {
            var answers = CardSpecCodec.TryParseAnswers(block.Result);
            if (answers.Count == 0)
            {
                stack.Children.Add(new TextBlock
                {
                    Text = block.Decision == "expired" ? "卡片已过期" : "已跳过",
                    FontSize = 12,
                    Foreground = theme.Brush("MochiTextMutedBrush"),
                });
            }
            else
            {
                foreach (var a in answers)
                {
                    stack.Children.Add(new TextBlock
                    {
                        Text = $"{a.Question}：{string.Join("、", a.Values)}",
                        FontSize = 13,
                        Foreground = theme.Brush("MochiTextSecondaryBrush"),
                        TextWrapping = TextWrapping.Wrap,
                    });
                }
            }
        }

        return new Border
        {
            Background = theme.Brush("MochiSurfaceBrush"),
            BorderBrush = theme.Brush("MochiBorderStrongBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 12, 14, 12),
            Child = stack,
        };
    }

    private static Border MakeRiskBadge(string? risk, ThemeService theme)
    {
        var (fgKey, bgKey) = (risk ?? "").ToLowerInvariant() switch
        {
            "high" => ("MochiDangerBrush", "MochiDangerSoftBrush"),
            "low" => ("MochiSuccessBrush", "MochiSuccessSoftBrush"),
            _ => ("MochiWarningBrush", "MochiWarningSoftBrush"),
        };

        return new Border
        {
            Background = theme.Brush(bgKey),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(6, 1, 6, 1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = AppUtilities.RiskLabel(risk),
                FontSize = 11,
                FontWeight = FontWeights.SemiBold,
                Foreground = theme.Brush(fgKey),
            },
        };
    }

    private static Border MakePill(string text, ThemeService theme) => new()
    {
        Background = theme.Brush("MochiSurfaceBrush"),
        BorderBrush = theme.Brush("MochiBorderBrush"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(6),
        Padding = new Thickness(7, 2, 7, 2),
        Child = new TextBlock
        {
            Text = text,
            FontSize = 11,
            Foreground = theme.Brush("MochiTextSecondaryBrush"),
        },
    };

    private static StackPanel MakeMonoBox(string label, string content, ThemeService theme)
    {
        var panel = new StackPanel { Spacing = 3 };
        panel.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 11,
            Foreground = theme.Brush("MochiTextMutedBrush"),
        });
        panel.Children.Add(new Border
        {
            Background = theme.Brush("MochiCodeBgBrush"),
            BorderBrush = theme.Brush("MochiBorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 6, 8, 6),
            Child = new TextBlock
            {
                Text = content.Length > 1800 ? content[..1800] + "\n…（已截断）" : content,
                FontFamily = Application.Current.Resources["MochiMonoFontFamily"] as FontFamily ?? new FontFamily("Consolas"),
                FontSize = 12,
                IsTextSelectionEnabled = true,
                TextWrapping = TextWrapping.Wrap,
                Foreground = theme.Brush("MochiTextSecondaryBrush"),
            },
        });
        return panel;
    }

    private static Button MakeApprovalButton(string label, bool primary, Action onClick, ThemeService theme, bool danger = false)
    {
        var styleKey = primary ? "PrimaryButtonStyle" : danger ? "DangerButtonStyle" : "OutlineButtonStyle";
        var btn = new Button
        {
            Content = label,
            Style = Application.Current.Resources[styleKey] as Style,
            FontSize = 12,
            Padding = new Thickness(10, 4, 10, 4),
        };
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private static Button MakeIconAction(string label, string glyph, Action onClick, ThemeService theme)
    {
        var btn = new Button
        {
            Style = Application.Current.Resources["IconButtonStyle"] as Style,
            Width = 26,
            Height = 26,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(0),
            Content = new FontIcon
            {
                Glyph = glyph,
                FontSize = 12,
                Foreground = theme.Brush("MochiTextSecondaryBrush"),
            },
        };
        ToolTipService.SetToolTip(btn, label);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(btn, label);
        btn.Click += (_, _) => onClick();
        return btn;
    }

    private static MenuFlyout BuildUserMessageMenu((string Label, string Glyph, Action Handler)[] items, ThemeService theme)
    {
        var menu = new MenuFlyout();
        foreach (var (label, glyph, handler) in items)
        {
            var item = new MenuFlyoutItem
            {
                Text = label,
                Icon = new FontIcon { Glyph = glyph },
                RequestedTheme = theme.CurrentElementTheme,
            };
            item.Click += (_, _) => handler();
            menu.Items.Add(item);
        }

        menu.Opening += (_, _) =>
        {
            var current = theme.CurrentElementTheme;
            foreach (var entry in menu.Items)
            {
                entry.RequestedTheme = current;
            }
        };
        return menu;
    }

    private static void CopyText(string text)
    {
        try
        {
            var pkg = new DataPackage();
            pkg.SetText(text);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(pkg);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Copy message failed: {ex.Message}");
        }
    }
}
