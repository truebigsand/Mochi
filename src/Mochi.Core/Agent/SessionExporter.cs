using System.Text;
using Mochi.Core.Data;

namespace Mochi.Core.Agent;

public static class SessionExporter
{
    public static string ToMarkdown(SessionRecord session, IReadOnlyList<MessageRecord> messages)
    {
        var title = session.Title.Replace("\r", " ").Replace("\n", " ").Trim();
        var builder = new StringBuilder();
        builder.AppendLine($"# {title}");
        builder.AppendLine();
        builder.AppendLine($"- 来源：{OriginLabel(session.Origin)}");
        builder.AppendLine($"- 更新时间：{DateTimeOffset.FromUnixTimeMilliseconds(session.UpdatedAt).ToLocalTime():yyyy-MM-dd HH:mm}");
        builder.AppendLine($"- 消息数：{messages.Count}");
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
                            if (answer.Values.Count > 0)
                            {
                                builder.AppendLine($"> - {answer.Question}：{string.Join("、", answer.Values)}");
                            }
                        }

                        builder.AppendLine();
                        break;
                    case BlockKind.Error:
                        builder.AppendLine($"> 错误：{block.ErrorMessage}");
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

    private static string OriginLabel(SessionOrigin origin) => origin switch
    {
        SessionOrigin.Work => "工作",
        SessionOrigin.Pet => "桌宠",
        _ => "日常",
    };

    private static string ApprovalLabel(string? decision) => decision switch
    {
        "approved" => "已允许",
        "denied" => "已拒绝",
        "expired" => "已过期",
        _ => "等待处理",
    };
}
