using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Mochi.App.Services;
using Mochi.Core.Domain;

namespace Mochi.App.Features.Work;

public sealed partial class AuditPanel : UserControl
{
    private readonly AppHost _host;
    private string? _conversationId;

    public AuditPanel(AppHost host)
    {
        _host = host;
        InitializeComponent();
        _host.Events.Published += OnAppEvent;
    }

    public void SetConversation(string? conversationId)
    {
        _conversationId = conversationId;
        Refresh();
    }

    public void Refresh()
    {
        AuditListPanel.Children.Clear();
        if (string.IsNullOrEmpty(_conversationId))
        {
            AuditListPanel.Children.Add(MakeHint("尚未选择对话。"));
            return;
        }

        var entries = _host.Sessions.ListAuditEntries(_conversationId);
        if (entries.Count == 0)
        {
            AuditListPanel.Children.Add(MakeHint("本对话还没有工具调用或审批记录。"));
            return;
        }

        foreach (var entry in entries)
        {
            var (fgKey, bgKey) = entry.Risk switch
            {
                ToolRisk.High => ("MochiDangerBrush", "MochiDangerSoftBrush"),
                ToolRisk.Low => ("MochiSuccessBrush", "MochiSuccessSoftBrush"),
                _ => ("MochiWarningBrush", "MochiWarningSoftBrush"),
            };

            var stack = new StackPanel { Spacing = 4 };
            var head = new Grid { ColumnSpacing = 6 };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            head.Children.Add(new Border
            {
                Background = _host.Theme.Brush(bgKey),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5, 1, 5, 1),
                Child = new TextBlock { Text = AppUtilities.RiskLabel(entry.Risk), FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = _host.Theme.Brush(fgKey) },
            });

            var name = new TextBlock
            {
                Text = entry.ToolName,
                FontFamily = Application.Current.Resources["MochiMonoFontFamily"] as FontFamily ?? new FontFamily("Consolas"),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = _host.Theme.Brush("MochiTextBrush"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(name, 1);
            head.Children.Add(name);

            var timeText = new TextBlock
            {
                Text = AppUtilities.FormatRelativeTime(entry.Timestamp),
                FontSize = 10.5,
                Foreground = _host.Theme.Brush("MochiTextMutedBrush"),
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(timeText, 2);
            head.Children.Add(timeText);
            stack.Children.Add(head);

            var kindLabel = entry.Kind == "approval" ? "审批" : "调用";
            var decisionPart = string.IsNullOrWhiteSpace(entry.Decision) ? "" : $" · {entry.Decision}";
            var scopePart = string.IsNullOrWhiteSpace(entry.Scope) ? "" : $" ({entry.Scope})";
            stack.Children.Add(new TextBlock
            {
                Text = kindLabel + decisionPart + scopePart,
                FontSize = 11,
                Foreground = _host.Theme.Brush(entry.IsError ? "MochiDangerBrush" : "MochiTextSecondaryBrush"),
            });

            if (!string.IsNullOrWhiteSpace(entry.Summary))
            {
                stack.Children.Add(new TextBlock
                {
                    Text = entry.Summary,
                    FontFamily = Application.Current.Resources["MochiMonoFontFamily"] as FontFamily ?? new FontFamily("Consolas"),
                    FontSize = 11,
                    MaxLines = 3,
                    TextWrapping = TextWrapping.Wrap,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = _host.Theme.Brush("MochiTextMutedBrush"),
                });
            }

            AuditListPanel.Children.Add(new Border
            {
                Background = _host.Theme.Brush("MochiSurfaceAltBrush"),
                BorderBrush = _host.Theme.Brush("MochiBorderBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(9, 7, 9, 7),
                Child = stack,
            });
        }
    }

    private TextBlock MakeHint(string text) => new()
    {
        Text = text,
        FontSize = 12,
        Foreground = _host.Theme.Brush("MochiTextMutedBrush"),
        Margin = new Thickness(4, 14, 0, 0),
    };

    private void OnRefreshClicked(object sender, RoutedEventArgs e) => Refresh();

    private void OnAppEvent(AppEvent appEvent)
    {
        if (appEvent is AuditChangedEvent a && a.ConversationId == _conversationId)
        {
            DispatcherQueue.TryEnqueue(Refresh);
        }
    }
}
