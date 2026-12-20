using System.Text;
using Microsoft.Extensions.AI;
using Mochi.Core.Data;
using Mochi.Core.Security;
using Mochi.Core.Tools;

namespace Mochi.Core.Agent;

internal sealed class UserPromptBuilder(MochiDataStore data, SessionStore sessions)
{
    public const string DefaultTitle = "新对话";
    private const long MaxInlineImageBytes = 20 * 1024 * 1024;
    private const int MaxInlineTextChars = 20_000;

    public static List<MessageBlock> BuildUserBlocks(
        string text,
        IReadOnlyList<MessageReference> references,
        IReadOnlyList<AttachmentInput> attachments)
    {
        var blocks = new List<MessageBlock> { new() { Kind = BlockKind.Text, Text = text } };
        foreach (var reference in references)
        {
            blocks.Add(new MessageBlock
            {
                Kind = BlockKind.Reference,
                RefKind = reference.Kind,
                RefId = reference.Id,
                Text = reference.Title,
            });
        }

        foreach (var attachment in attachments)
        {
            blocks.Add(new MessageBlock
            {
                Kind = BlockKind.Attachment,
                AttachmentId = attachment.Id,
                FileName = attachment.FileName,
                MediaType = attachment.MediaType,
            });
        }

        return blocks;
    }

    public ChatMessage BuildUserChatMessage(
        string text,
        IReadOnlyList<MessageReference> references,
        IReadOnlyList<AttachmentInput> attachments,
        string workingRoot)
    {
        var builder = new StringBuilder();
        foreach (var reference in references)
        {
            builder.AppendLine(ResolveReference(reference, workingRoot));
            builder.AppendLine();
        }

        var extraContents = new List<AIContent>();
        foreach (var attachment in attachments)
        {
            if (attachment.MediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var info = new FileInfo(attachment.StoredPath);
                    if (!info.Exists)
                    {
                        builder.AppendLine($"[图片附件 {attachment.FileName} 已不存在]").AppendLine();
                        continue;
                    }

                    if (info.Length > MaxInlineImageBytes)
                    {
                        builder.AppendLine($"[图片附件 {attachment.FileName} 超过 20 MB，未内联发送，路径：{attachment.StoredPath}]").AppendLine();
                        continue;
                    }

                    var bytes = File.ReadAllBytes(attachment.StoredPath);
                    extraContents.Add(new DataContent(bytes, attachment.MediaType) { Name = attachment.FileName });
                    builder.AppendLine($"[图片附件：{attachment.FileName}]").AppendLine();
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    builder.AppendLine($"[图片附件 {attachment.FileName} 无法读取：{exception.Message}]").AppendLine();
                }
            }
            else if (attachment.MediaType.StartsWith("text/", StringComparison.OrdinalIgnoreCase) || attachment.MediaType is "application/json")
            {
                try
                {
                    var content = ReadLimitedText(attachment.StoredPath, MaxInlineTextChars);
                    builder.AppendLine($"【附件 {attachment.FileName}】").AppendLine(content).AppendLine();
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    builder.AppendLine($"[附件 {attachment.FileName} 无法读取：{exception.Message}]").AppendLine();
                }
            }
            else
            {
                builder.AppendLine($"[文件附件：{attachment.FileName}，保存路径 {attachment.StoredPath}]").AppendLine();
            }
        }

        var contents = new List<AIContent>
        {
            new TextContent((builder.Length > 0 ? builder + "【用户问题】\n" : "") + text),
        };
        contents.AddRange(extraContents);
        return new ChatMessage(ChatRole.User, contents);
    }

    public static string MakeTitle(string text)
    {
        var firstLine = text.Trim().Split('\n', 2)[0].Trim();
        if (firstLine.Length == 0)
        {
            return DefaultTitle;
        }

        return firstLine.Length <= 24 ? firstLine : firstLine[..24] + "…";
    }

    private string ResolveReference(MessageReference reference, string workingRoot)
    {
        switch (reference.Kind)
        {
            case "note":
                var note = data.GetNote(reference.Id);
                return note is null
                    ? $"[引用笔记 {reference.Title} 已不存在]"
                    : $"【引用笔记：{note.Title}（id={note.Id}，标签={note.Tags}）】\n{ToolText.Truncate(note.ContentMd, 4000, "…")}";
            case "fragment":
                var fragment = data.GetFragment(reference.Id);
                return fragment is null
                    ? $"[引用碎片 {reference.Title} 已不存在]"
                    : $"【引用碎片：{fragment.Id}（标签={fragment.Tags}）】\n{ToolText.Truncate(fragment.Text, 2000, "…")}";
            case "todo":
                var todo = data.GetTodo(reference.Id);
                return todo is null
                    ? $"[引用待办 {reference.Title} 已不存在]"
                    : $"【引用待办：{todo.Title}（状态={todo.Status}，备注={todo.Notes}）】";
            case "session":
                var session = sessions.GetSession(reference.Id);
                if (session is null)
                {
                    return $"[引用会话 {reference.Title} 已不存在]";
                }

                var messages = sessions.GetMessages(session.Id);
                var lines = new List<string>();
                var used = 0;
                foreach (var message in messages.Skip(Math.Max(0, messages.Count - 8)))
                {
                    var messageText = string.Join("\n", message.Blocks.Where(block => block.Kind == BlockKind.Text).Select(block => block.Text));
                    if (string.IsNullOrWhiteSpace(messageText))
                    {
                        continue;
                    }

                    var line = $"{(message.Role == MessageRole.User ? "用户" : "助手")}：{ToolText.Truncate(messageText, 600, "…")}";
                    if (used + line.Length > 3000)
                    {
                        break;
                    }

                    used += line.Length;
                    lines.Add(line);
                }

                return $"【引用会话：{session.Title}】\n" + string.Join("\n", lines);
            case "file":
                try
                {
                    var policy = new PathPolicy(workingRoot);
                    var resolved = policy.Resolve(reference.Id);
                    if (!PathPolicy.IsWithin(resolved, policy.WorkingRoot))
                    {
                        return "[引用文件位于工作区之外，已忽略]";
                    }

                    if (!File.Exists(resolved))
                    {
                        return $"[引用文件 {reference.Title} 已不存在]";
                    }

                    var info = new FileInfo(resolved);
                    if (info.Length > 200_000)
                    {
                        return $"[引用文件 {reference.Title} 较大（{info.Length} 字节），请用 read_file 分段读取]";
                    }

                    return $"【引用文件：{reference.Title}】\n{ReadLimitedText(resolved, 4000)}";
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or PathTooLongException)
                {
                    return $"[引用文件读取失败：{exception.Message}]";
                }
            default:
                return $"[引用 {reference.Kind}:{reference.Title}]";
        }
    }

    private static string ReadLimitedText(string path, int maxChars)
    {
        using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var buffer = new char[maxChars + 1];
        var read = 0;
        while (read < buffer.Length)
        {
            var chunk = reader.Read(buffer, read, buffer.Length - read);
            if (chunk == 0)
            {
                break;
            }

            read += chunk;
        }

        if (read <= maxChars)
        {
            return new string(buffer, 0, read);
        }

        return new string(buffer, 0, maxChars) + "…";
    }
}
