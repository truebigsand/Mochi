using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Mochi.App.Services;
using Mochi.App.Theme;
using Mochi.Core;
using Mochi.Core.Agent;
using Mochi.Core.Data;
using Windows.ApplicationModel.DataTransfer;
using FontWeights = Microsoft.UI.Text.FontWeights;

namespace Mochi.App.Features.Chat;

public sealed record MessageViewActions(
    Func<MessageRecord, Task> Undo,
    Func<MessageRecord, Task> Fork,
    Func<MessageRecord, Task> Regenerate);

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
    private readonly Func<MessageRecord, MessageBlock, string, Task>? _onCardAnswer;
    private readonly MessageViewActions? _actions;
    private readonly List<(int Index, TextBlock Block)> _plainTexts = [];
    private MessageRecord _record;
    private string _signature;
    private bool _dark;

    public MessageView(
        MessageRecord record,
        bool collapseTools,
        Func<MessageRecord, MessageBlock, ApprovalDecision, ApprovalScope, Task> onApproval,
        bool hideTools = false,
        Func<MessageRecord, MessageBlock, string, Task>? onCardAnswer = null,
        MessageViewActions? actions = null)
    {
        _record = record;
        _collapseTools = collapseTools;
        _hideTools = hideTools;
        _onApproval = onApproval;
        _onCardAnswer = onCardAnswer;
        _actions = actions;
        _dark = ResolveInitialDark();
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
            builder.Append('|').Append(block.Kind)
                .Append(':').Append(block.CallId)
                .Append(':').Append(block.RequestId)
                .Append(':').Append(block.Decision)
                .Append(':').Append(block.Scope)
                .Append(':').Append(block.IsError)
                .Append(':').Append(block.ToolName)
                .Append(':').Append(block.Status)
                .Append(':').Append(block.ArgsJson?.Length ?? 0)
                .Append(':').Append(block.Result?.Length ?? 0)
                .Append(':').Append(HashTail(block.Result))
                .Append(':').Append(block.ErrorMessage?.Length ?? 0)
                .Append(':').Append(block.CardJson?.Length ?? 0)
                .Append(':').Append(block.AttachmentId);
            if (record.Status != MessageStatus.Streaming)
            {
                builder.Append(':').Append(block.Text?.Length ?? 0);
            }
        }

        return builder.ToString();
    }

    private static int HashTail(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        var start = Math.Max(0, text.Length - 32);
        return HashCode.Combine(text.Length, text[start..]);
    }

    private void Rebuild()
    {
        _plainTexts.Clear();
        var menu = _actions is null ? null : BuildActionMenu(_record);
        var actionButton = menu is null ? null : BuildActionButton(_record, menu);

        if (_record.Role == MessageRole.User)
        {
            var bubble = BuildUser(_record, _dark);
            if (actionButton is null)
            {
                Content = bubble;
                return;
            }

            // 把操作按钮贴放在用户气泡左侧齐底，省去下方独占一整行的空白。
            var row = new Grid { ColumnSpacing = 4, HorizontalAlignment = HorizontalAlignment.Right };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            actionButton.VerticalAlignment = VerticalAlignment.Bottom;
            Grid.SetColumn(actionButton, 0);
            Grid.SetColumn(bubble, 1);
            row.Children.Add(actionButton);
            row.Children.Add(bubble);
            Content = row;
            return;
        }

        Content = WrapAssistant(BuildAssistant(_record, _dark), _dark, actionButton);
    }

    private static Button BuildActionButton(MessageRecord record, MenuFlyout menu)
    {
        var iconStyle = Application.Current.Resources.TryGetValue("CompactIconButtonStyle", out var resource) && resource is Style s ? s : null;
        var button = new Button
        {
            Content = new FontIcon { Glyph = "\uE712", FontSize = 12 },
            Style = iconStyle,
            Width = 26,
            Height = 26,
            MinWidth = 26,
            MinHeight = 26,
            Opacity = 0.55,
            Flyout = menu,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, $"消息操作 {record.Seq}");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(button, "消息操作");
        ToolTipService.SetToolTip(button, "消息操作");
        return button;
    }

    private MenuFlyout? BuildActionMenu(MessageRecord record)
    {
        if (_actions is null)
        {
            return null;
        }

        var menu = new MenuFlyout();
        void Add(string text, Func<MessageRecord, Task> handler)
        {
            var item = new MenuFlyoutItem { Text = text };
            item.Click += async (_, _) =>
            {
                try
                {
                    await handler(record);
                }
                catch (Exception)
                {
                }
            };
            menu.Items.Add(item);
        }

        void AddCopy(string label)
        {
            var text = string.Join("\n\n", record.Blocks
                .Where(block => block.Kind == BlockKind.Text && !string.IsNullOrWhiteSpace(block.Text))
                .Select(block => block.Text!.Trim()));
            if (text.Length == 0)
            {
                return;
            }

            var item = new MenuFlyoutItem { Text = label };
            item.Click += (_, _) =>
            {
                try
                {
                    var package = new DataPackage();
                    package.SetText(text);
                    Clipboard.SetContent(package);
                }
                catch (Exception)
                {
                }
            };
            menu.Items.Add(item);
        }

        if (record.Role == MessageRole.User)
        {
            AddCopy("复制消息");
            Add("回到这里（撤销）", _actions.Undo);
            Add("重新生成这一轮", _actions.Regenerate);
            Add("从这里分叉", _actions.Fork);
        }
        else if (record.Role == MessageRole.Assistant && record.Status is MessageStatus.Complete or MessageStatus.Interrupted or MessageStatus.Failed)
        {
            AddCopy("复制回复");
            Add("重新生成这一轮", _actions.Regenerate);
            if (record.Status == MessageStatus.Complete)
            {
                Add("从这里分叉", _actions.Fork);
            }
        }

        return menu.Items.Count > 0 ? menu : null;
    }

    private static Border BuildUser(MessageRecord record, bool dark)
    {
        var text = string.Join("\n", record.Blocks.Where(block => block.Kind == BlockKind.Text).Select(block => block.Text));
        var references = record.Blocks.Where(block => block.Kind == BlockKind.Reference).Select(block => block.Text ?? "引用").ToList();
        var attachments = record.Blocks.Where(block => block.Kind == BlockKind.Attachment).Select(block => block.FileName ?? "附件").ToList();
        var panel = new StackPanel { Spacing = 6 };
        if (references.Count > 0 || attachments.Count > 0)
        {
            var chips = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
            foreach (var title in references)
            {
                chips.Children.Add(AppHelpers.BuildBadge("引用 · " + title, dark, BadgeTone.Brand));
            }

            foreach (var file in attachments)
            {
                chips.Children.Add(AppHelpers.BuildBadge("附件 · " + file, dark, BadgeTone.Neutral));
            }

            panel.Children.Add(new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = chips,
            });
        }

        panel.Children.Add(new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            IsTextSelectionEnabled = true,
            FontSize = 14,
            LineHeight = 21,
            Foreground = MochiPalette.UserText(dark),
        });
        return new Border
        {
            Background = MochiPalette.UserBubble(dark),
            BorderBrush = MochiPalette.UserBubbleStroke(dark),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16, 16, 5, 16),
            Padding = new Thickness(14, 9, 14, 9),
            HorizontalAlignment = HorizontalAlignment.Right,
            MaxWidth = 640,
            Child = panel,
        };
    }

    private FrameworkElement WrapAssistant(StackPanel body, bool dark, Button? actionButton)
    {
        if (_hideTools)
        {
            var card = new Border
            {
                Background = MochiPalette.Card(dark),
                BorderBrush = MochiPalette.CardStroke(dark),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14, 14, 14, 5),
                Padding = new Thickness(12, 9, 12, 9),
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = body,
            };
            if (actionButton is null)
            {
                return card;
            }

            var compactRow = new Grid { ColumnSpacing = 4, HorizontalAlignment = HorizontalAlignment.Left };
            compactRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            compactRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            actionButton.VerticalAlignment = VerticalAlignment.Bottom;
            Grid.SetColumn(card, 0);
            Grid.SetColumn(actionButton, 1);
            compactRow.Children.Add(card);
            compactRow.Children.Add(actionButton);
            return compactRow;
        }

        var row = new Grid { ColumnSpacing = 12, HorizontalAlignment = HorizontalAlignment.Stretch };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var gutter = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
        gutter.Children.Add(new Border
        {
            Width = 26,
            Height = 26,
            CornerRadius = new CornerRadius(13),
            Background = MochiPalette.Accent(dark),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = new TextBlock
            {
                Text = "麻",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = MochiPalette.OnAccent(dark),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        });
        if (actionButton is not null)
        {
            actionButton.HorizontalAlignment = HorizontalAlignment.Center;
            gutter.Children.Add(actionButton);
        }

        row.Children.Add(gutter);
        Grid.SetColumn(body, 1);
        row.Children.Add(body);
        return row;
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
                    root.Children.Add(BuildCard(block, record, dark));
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

    private static TextBlock OptionText(CardOption option) => new()
    {
        Text = string.IsNullOrWhiteSpace(option.Description) ? option.Label : $"{option.Label} — {option.Description}",
        TextWrapping = TextWrapping.Wrap,
        FontSize = 12,
    };

    private Border BuildCard(MessageBlock block, MessageRecord record, bool dark)
    {
        var spec = CardSpecCodec.TryParse(block.CardJson);
        if (spec is null)
        {
            return new Border
            {
                Background = MochiPalette.Card(dark),
                BorderBrush = MochiPalette.CardStroke(dark),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12),
                Child = new TextBlock { Text = block.Text ?? "卡片内容无效", TextWrapping = TextWrapping.Wrap },
            };
        }

        var compact = _hideTools;
        var active = block.Decision == "pending" && record.Status == MessageStatus.Streaming && _onCardAnswer is not null;
        var existing = CardSpecCodec.TryParseAnswers(block.Result)
            .GroupBy(answer => answer.Id, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key ?? "", group => group.First().Values ?? [], StringComparer.OrdinalIgnoreCase);
        var panel = new StackPanel { Spacing = compact ? 6 : 8 };
        var titleRow = new Grid { ColumnSpacing = 8 };
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        titleRow.Children.Add(new Border
        {
            Width = 24,
            Height = 24,
            CornerRadius = new CornerRadius(7),
            Background = MochiPalette.AccentSoft(dark),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new FontIcon
            {
                Glyph = "\uE8BD",
                FontSize = 12,
                Foreground = MochiPalette.Accent(dark),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        });
        var titleText = new TextBlock
        {
            Text = spec.Title,
            FontSize = compact ? 13 : 14,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(titleText, 1);
        titleRow.Children.Add(titleText);
        if (block.Decision == "answered")
        {
            var badge = AppHelpers.BuildBadge("已回答", dark, BadgeTone.Success);
            Grid.SetColumn(badge, 2);
            titleRow.Children.Add(badge);
        }
        else if (block.Decision == "expired" || (block.Decision == "pending" && record.Status != MessageStatus.Streaming))
        {
            var badge = AppHelpers.BuildBadge("已过期", dark, BadgeTone.Neutral);
            Grid.SetColumn(badge, 2);
            titleRow.Children.Add(badge);
        }
        else if (active)
        {
            var badge = AppHelpers.BuildBadge("待回答", dark, BadgeTone.Brand);
            Grid.SetColumn(badge, 2);
            titleRow.Children.Add(badge);
        }

        panel.Children.Add(titleRow);

        var getters = new List<Func<List<string>>>();
        var controls = new List<Control>();
        Action? clearRequiredError = null;
        const string requiredMessage = "请回答所有必答问题。";
        var error = new TextBlock
        {
            Text = requiredMessage,
            FontSize = 11,
            Foreground = MochiPalette.Error(dark),
            Visibility = Visibility.Collapsed,
            TextWrapping = TextWrapping.Wrap,
        };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetLiveSetting(error, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        foreach (var question in spec.Questions)
        {
            var selectedValues = existing.TryGetValue(question.Id ?? "", out var found) ? found : new List<string>();
            var selectedSet = new HashSet<string>(selectedValues, StringComparer.OrdinalIgnoreCase);
            var questionPanel = new StackPanel { Spacing = 3 };
            questionPanel.Children.Add(new TextBlock
            {
                Text = question.Question + (question.Required ? "" : "（可选）"),
                FontSize = compact ? 12 : 12.5,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
            });
            var options = question.Options ?? [];
            if (question.Type == "multi")
            {
                var boxes = new List<(CardOption Option, CheckBox Box)>();
                foreach (var option in options)
                {
                    var box = new CheckBox
                    {
                        Content = OptionText(option),
                        IsEnabled = active,
                        IsChecked = selectedSet.Contains(option.Label),
                        MinWidth = 0,
                    };
                    box.Checked += (_, _) => clearRequiredError?.Invoke();
                    box.Unchecked += (_, _) => clearRequiredError?.Invoke();
                    boxes.Add((option, box));
                    questionPanel.Children.Add(box);
                    controls.Add(box);
                }

                getters.Add(() => boxes.Where(pair => pair.Box.IsChecked == true).Select(pair => pair.Option.Label).ToList());
            }
            else
            {
                var radios = new List<(CardOption Option, RadioButton Button)>();
                var groupName = $"card_{record.Id}_{block.RequestId}_{question.Id}";
                foreach (var option in options)
                {
                    var radio = new RadioButton
                    {
                        Content = OptionText(option),
                        GroupName = groupName,
                        IsEnabled = active,
                        IsChecked = selectedSet.Contains(option.Label),
                        MinWidth = 0,
                    };
                    radio.Checked += (_, _) => clearRequiredError?.Invoke();
                    radios.Add((option, radio));
                    questionPanel.Children.Add(radio);
                    controls.Add(radio);
                }

                getters.Add(() => radios.Where(pair => pair.Button.IsChecked == true).Select(pair => pair.Option.Label).ToList());
            }

            panel.Children.Add(questionPanel);
        }

        clearRequiredError = () =>
        {
            if (error.Visibility != Visibility.Visible || error.Text != requiredMessage)
            {
                return;
            }

            for (var index = 0; index < spec.Questions.Count; index++)
            {
                if (spec.Questions[index].Required && getters[index]().Count == 0)
                {
                    return;
                }
            }

            error.Visibility = Visibility.Collapsed;
        };

        if (active)
        {
            var submit = new Button
            {
                Content = "提交",
                FontSize = compact ? 11.5 : 12,
                Padding = compact ? new Thickness(8, 3, 8, 3) : new Thickness(10, 4, 10, 4),
                HorizontalAlignment = HorizontalAlignment.Left,
            };
            submit.Click += async (_, _) =>
            {
                var answers = new List<CardAnswer>();
                for (var index = 0; index < spec.Questions.Count; index++)
                {
                    var question = spec.Questions[index];
                    var values = getters[index]();
                    if (question.Required && values.Count == 0)
                    {
                        error.Text = requiredMessage;
                        error.Visibility = Visibility.Visible;
                        return;
                    }

                    answers.Add(new CardAnswer { Id = question.Id ?? "", Question = question.Question ?? "", Type = question.Type, Values = values });
                }

                error.Visibility = Visibility.Collapsed;
                submit.IsEnabled = false;
                foreach (var control in controls)
                {
                    control.IsEnabled = false;
                }

                try
                {
                    var payload = CardSpecCodec.SerializeAnswers(answers);
                    await _onCardAnswer!(record, block, payload);
                }
                catch (Exception exception)
                {
                    error.Text = "提交失败：" + exception.Message;
                    error.Visibility = Visibility.Visible;
                    submit.IsEnabled = true;
                    foreach (var control in controls)
                    {
                        control.IsEnabled = true;
                    }
                }
            };
            panel.Children.Add(submit);
        }

        panel.Children.Add(error);
        return new Border
        {
            Background = MochiPalette.Card(dark),
            BorderBrush = MochiPalette.CardStroke(dark),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(compact ? 12 : 14),
            Padding = compact ? new Thickness(10, 8, 10, 8) : new Thickness(14, 12, 14, 12),
            Child = panel,
        };
    }

    private Expander BuildToolTrace(List<(int Index, MessageBlock Block)> trace, MessageRecord record, bool dark)
    {
        var calls = trace.Count(item => item.Block.Kind == BlockKind.ToolCall);
        var results = trace.Where(item => item.Block.Kind == BlockKind.ToolResult).ToList();
        var runningCount = trace.Count(item => item.Block.Kind == BlockKind.ToolCall && item.Block.Status == "running");
        var hasError = results.Any(item => item.Block.IsError == true);
        var isRunning = runningCount > 0 && record.Status == MessageStatus.Streaming;
        var headerText = calls > 0
            ? (isRunning ? $"工具调用 · {calls}（运行中…）" : $"工具调用 · {calls}")
            : $"工具结果 · {results.Count}";

        var headerRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        headerRow.Children.Add(new Microsoft.UI.Xaml.Shapes.Ellipse
        {
            Width = 7,
            Height = 7,
            Fill = isRunning ? MochiPalette.Accent(dark) : hasError ? MochiPalette.Error(dark) : MochiPalette.Success(dark),
            VerticalAlignment = VerticalAlignment.Center,
        });
        headerRow.Children.Add(new TextBlock
        {
            Text = headerText,
            FontSize = 12,
            FontWeight = FontWeights.Medium,
            Foreground = MochiPalette.SecondaryText(dark),
            VerticalAlignment = VerticalAlignment.Center,
        });

        Border BuildCodeBlock(string label, string body, bool isError)
        {
            var inner = new StackPanel { Spacing = 4 };
            inner.Children.Add(AppHelpers.BuildBadge(label, dark, isError ? BadgeTone.Danger : BadgeTone.Neutral));
            inner.Children.Add(new TextBlock
            {
                Text = body,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
                Foreground = isError ? MochiPalette.Error(dark) : MochiPalette.CodeText(dark),
            });
            return new Border
            {
                Background = MochiPalette.CodeBackground(dark),
                BorderBrush = MochiPalette.CodeStroke(dark),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 8, 10, 8),
                Child = inner,
            };
        }

        var content = new StackPanel { Spacing = 10 };
        var matchedResultIds = new HashSet<int>();
        foreach (var (_, block) in trace)
        {
            if (block.Kind == BlockKind.ToolCall)
            {
                var item = new StackPanel { Spacing = 6 };
                var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                titleRow.Children.Add(new TextBlock
                {
                    Text = block.ToolName ?? "工具",
                    FontFamily = new FontFamily("Consolas"),
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                });
                if (block.Status == "running" && record.Status == MessageStatus.Streaming)
                {
                    titleRow.Children.Add(AppHelpers.BuildBadge("运行中…", dark, BadgeTone.Brand));
                }

                item.Children.Add(titleRow);
                item.Children.Add(BuildCodeBlock("参数", FormatArgs(block.ArgsJson), isError: false));
                if (!string.IsNullOrEmpty(block.CallId))
                {
                    for (var rIdx = 0; rIdx < results.Count; rIdx++)
                    {
                        var result = results[rIdx];
                        if (result.Block.CallId == block.CallId)
                        {
                            matchedResultIds.Add(rIdx);
                            item.Children.Add(BuildCodeBlock(
                                result.Block.IsError == true ? "错误" : "结果",
                                Truncate(result.Block.Result ?? "", 1500),
                                result.Block.IsError == true));
                        }
                    }
                }

                content.Children.Add(new Border
                {
                    Background = MochiPalette.SubtleCard(dark),
                    BorderBrush = MochiPalette.CardStroke(dark),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(10),
                    Child = item,
                });
            }
        }

        for (var rIdx = 0; rIdx < results.Count; rIdx++)
        {
            if (matchedResultIds.Contains(rIdx))
            {
                continue;
            }

            var result = results[rIdx];
            content.Children.Add(BuildCodeBlock(
                result.Block.IsError == true ? "错误" : "结果",
                Truncate(result.Block.Result ?? "", 1500),
                result.Block.IsError == true));
        }

        return new Expander
        {
            Header = headerRow,
            IsExpanded = !_collapseTools,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(12),
            Content = content,
        };
    }

    private Border BuildApproval(MessageBlock block, MessageRecord record, bool dark)
    {
        var compact = _hideTools;
        var panel = new StackPanel { Spacing = compact ? 6 : 8 };
        var headerRow = new Grid { ColumnSpacing = 8 };
        headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        headerRow.Children.Add(new Border
        {
            Width = 24,
            Height = 24,
            CornerRadius = new CornerRadius(7),
            Background = block.Decision == "pending" ? MochiPalette.WarningSoft(dark) : MochiPalette.SubtleCard(dark),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new FontIcon
            {
                Glyph = "\uE72E",
                FontSize = 12,
                Foreground = block.Decision == "pending" ? MochiPalette.Warning(dark) : MochiPalette.SecondaryText(dark),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        });
        var title = new TextBlock
        {
            Text = block.ToolName ?? "工具",
            FontFamily = new FontFamily("Consolas"),
            FontWeight = FontWeights.SemiBold,
            FontSize = compact ? 12 : 12.5,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(title, 1);
        headerRow.Children.Add(title);
        var (statusLabel, statusTone) = block.Decision switch
        {
            "pending" => ("需要授权", BadgeTone.Warning),
            "approved" => ("已允许 · " + ScopeLabel(block.Scope), BadgeTone.Success),
            "denied" => ("已拒绝 · " + ScopeLabel(block.Scope), BadgeTone.Danger),
            _ => ("已取消", BadgeTone.Neutral),
        };
        var badge = AppHelpers.BuildBadge(statusLabel, dark, statusTone);
        Grid.SetColumn(badge, 2);
        headerRow.Children.Add(badge);
        panel.Children.Add(headerRow);

        panel.Children.Add(new Border
        {
            Background = MochiPalette.CodeBackground(dark),
            BorderBrush = MochiPalette.CodeStroke(dark),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = compact ? new Thickness(8, 6, 8, 6) : new Thickness(10, 8, 10, 8),
            Child = new TextBlock
            {
                Text = compact ? FormatArgsCompact(block.ArgsJson) : FormatArgs(block.ArgsJson),
                FontFamily = compact ? null : new FontFamily("Consolas"),
                FontSize = compact ? 11 : 11.5,
                TextWrapping = TextWrapping.Wrap,
                MaxLines = compact ? 3 : 0,
                TextTrimming = compact ? TextTrimming.CharacterEllipsis : TextTrimming.None,
                IsTextSelectionEnabled = !compact,
                Foreground = MochiPalette.CodeText(dark),
            },
        });

        if (block.Decision == "pending")
        {
            var buttonFont = compact ? 11 : 12;
            var buttonPadding = compact ? new Thickness(7, 3, 7, 3) : new Thickness(10, 4, 10, 4);
            var allowOnce = new Button { Content = "允许一次", FontSize = buttonFont, Padding = buttonPadding, HorizontalAlignment = compact ? HorizontalAlignment.Stretch : HorizontalAlignment.Left };
            if (Application.Current.Resources.TryGetValue("BrandAccentButtonStyle", out var style) && style is Style accentStyle)
            {
                allowOnce.Style = accentStyle;
            }

            var allowSession = new Button { Content = "本会话允许", FontSize = buttonFont, Padding = buttonPadding, HorizontalAlignment = compact ? HorizontalAlignment.Stretch : HorizontalAlignment.Left };
            var allowAlways = new Button { Content = "始终允许", FontSize = buttonFont, Padding = buttonPadding, HorizontalAlignment = compact ? HorizontalAlignment.Stretch : HorizontalAlignment.Left };
            var deny = new Button { Content = "拒绝", FontSize = buttonFont, Padding = buttonPadding, HorizontalAlignment = compact ? HorizontalAlignment.Stretch : HorizontalAlignment.Left };
            var all = new[] { allowOnce, allowSession, allowAlways, deny };
            async void Decide(ApprovalDecision decision, ApprovalScope scope)
            {
                foreach (var button in all)
                {
                    button.IsEnabled = false;
                }

                try
                {
                    await _onApproval(record, block, decision, scope);
                }
                catch (Exception)
                {
                    foreach (var button in all)
                    {
                        button.IsEnabled = true;
                    }
                }
            }

            allowOnce.Click += (_, _) => Decide(ApprovalDecision.Approved, ApprovalScope.Once);
            allowSession.Click += (_, _) => Decide(ApprovalDecision.Approved, ApprovalScope.Session);
            allowAlways.Click += (_, _) => Decide(ApprovalDecision.Approved, ApprovalScope.Always);
            deny.Click += (_, _) => Decide(ApprovalDecision.Denied, ApprovalScope.Once);

            if (compact)
            {
                // 桌宠窄卡片使用 2x2 网格，避免四个按钮横向裁切。
                var grid = new Grid { ColumnSpacing = 4, RowSpacing = 4 };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetRow(allowOnce, 0);
                Grid.SetColumn(allowOnce, 0);
                Grid.SetRow(allowSession, 0);
                Grid.SetColumn(allowSession, 1);
                Grid.SetRow(allowAlways, 1);
                Grid.SetColumn(allowAlways, 0);
                Grid.SetRow(deny, 1);
                Grid.SetColumn(deny, 1);
                grid.Children.Add(allowOnce);
                grid.Children.Add(allowSession);
                grid.Children.Add(allowAlways);
                grid.Children.Add(deny);
                panel.Children.Add(grid);
            }
            else
            {
                var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                buttons.Children.Add(allowOnce);
                buttons.Children.Add(allowSession);
                buttons.Children.Add(allowAlways);
                buttons.Children.Add(deny);
                panel.Children.Add(buttons);
            }
        }

        return new Border
        {
            Background = MochiPalette.Card(dark),
            BorderBrush = MochiPalette.CardStroke(dark),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(compact ? 12 : 14),
            Padding = compact ? new Thickness(10, 8, 10, 8) : new Thickness(14, 12, 14, 12),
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
