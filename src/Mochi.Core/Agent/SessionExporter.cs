using System.Text;
using Mochi.Core.Data;

namespace Mochi.Core.Agent;

public static class SessionExporter
{
    public static string ToMarkdown(SessionRecord session, IReadOnlyList<MessageRecord> messages)
    {
        var builder = new StringBuilder();
        builder.AppendLine($"# {session.Title}");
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
                        }

                        break;
                    case BlockKind.Reference:
                        builder.AppendLine($"> 引用：{block.Text}");
                        break;
                    case BlockKind.Attachment:
                        builder.AppendLine($"> 附件：{block.FileName ?? block.AttachmentId}");
                        break;
                    case BlockKind.Card:
                        var spec = CardSpecCodec.TryParse(block.CardJson);
                        builder.AppendLine($"> 卡片：{spec?.Title ?? block.Text ?? "卡片"}");
                        foreach (var answer in CardSpecCodec.TryParseAnswers(block.Result))
                        {
                            if (answer.Values.Count > 0)
                            {
                                builder.AppendLine($"> - {answer.Question}：{string.Join("、", answer.Values)}");
                            }
                        }

                        break;
                    case BlockKind.Error:
                        builder.AppendLine($"> 错误：{block.ErrorMessage}");
                        break;
                    case BlockKind.ApprovalRequest:
                        builder.AppendLine($"> 授权：{block.ToolName}（{ApprovalLabel(block.Decision)}）");
                        break;
                }
            }

            if (message.Status == MessageStatus.Interrupted)
            {
                builder.AppendLine("（已停止生成）");
            }
            else if (message.Status == MessageStatus.Failed)
            {
                builder.AppendLine("（本轮失败）");
            }

            builder.AppendLine();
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
