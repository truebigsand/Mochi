using System.Text;
using Mochi.Core.Domain;

namespace Mochi.Core.Sessions;

public static class SessionExporter
{
    public static string ToMarkdown(Conversation conversation, IReadOnlyList<MessageEntry> messages)
    {
        var builder = new StringBuilder();
        builder.AppendLine($"# {conversation.Title}");
        builder.AppendLine();
        var modeLabel = conversation.Mode == AppMode.Work ? "工作" : "日常";
        var originLabel = conversation.Origin == ConversationOrigin.Overlay ? "悬浮窗" : "主窗口";
        var updated = DateTimeOffset.FromUnixTimeMilliseconds(conversation.UpdatedAt).ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        builder.AppendLine($"- 模式：{modeLabel} · 来源：{originLabel}");
        builder.AppendLine($"- 更新时间：{updated}");
        builder.AppendLine();

        foreach (var message in messages)
        {
            builder.AppendLine(message.Role == MessageRole.User ? "## 用户" : "## 助手");
            builder.AppendLine();
            foreach (var block in message.Blocks)
            {
                switch (block.Kind)
                {
                    case BlockKind.Text:
                        if (!string.IsNullOrWhiteSpace(block.Text))
                        {
                            builder.AppendLine(block.Text.TrimEnd());
                            builder.AppendLine();
                        }

                        break;

                    case BlockKind.Reference:
                        builder.AppendLine($"> 引用（{block.RefKind ?? "内容"}）：{block.Text}");
                        builder.AppendLine();
                        break;

                    case BlockKind.Attachment:
                        builder.AppendLine($"> 附件：{block.FileName ?? block.AttachmentId}");
                        builder.AppendLine();
                        break;

                    case BlockKind.Card:
                        var spec = CardSpecCodec.TryParse(block.CardJson);
                        var stateNote = block.Decision switch
                        {
                            "pending" => "（未作答）",
                            "expired" => "（已过期）",
                            _ => "",
                        };
                        builder.AppendLine($"> 卡片：{spec?.Title ?? block.Text ?? "卡片"}{stateNote}");
                        foreach (var answer in CardSpecCodec.TryParseAnswers(block.Result))
                        {
                            if (answer?.Values is { Count: > 0 })
                            {
                                builder.AppendLine($"> - {answer.Question}：{string.Join("、", answer.Values)}");
                            }
                        }

                        builder.AppendLine();
                        break;

                    case BlockKind.ApprovalRequest:
                        var scopeLabel = block.Scope switch
                        {
                            "once" => " · 一次",
                            "session" => " · 本会话",
                            "always" => " · 始终",
                            _ => "",
                        };
                        var reasonNote = string.IsNullOrWhiteSpace(block.Reason) ? "" : $"（{block.Reason.Trim()}）";
                        builder.AppendLine($"> 授权：{block.ToolName}（{ApprovalLabel(block.Decision)}{scopeLabel}）{reasonNote}");
                        builder.AppendLine();
                        break;

                    case BlockKind.Error:
                        builder.AppendLine($"> 错误：{block.ErrorMessage}");
                        builder.AppendLine();
                        break;
                }
            }

            if (message.Status == MessageStatus.Interrupted)
            {
                builder.AppendLine("（已停止生成）");
                builder.AppendLine();
            }
            else if (message.Status == MessageStatus.Failed)
            {
                builder.AppendLine("（本轮失败）");
                builder.AppendLine();
            }
        }

        return builder.ToString().TrimEnd() + "\n";
    }

    private static string ApprovalLabel(string? decision) => decision switch
    {
        "approved" => "已允许",
        "denied" => "已拒绝",
        "expired" => "已过期",
        _ => "等待处理",
    };
}
