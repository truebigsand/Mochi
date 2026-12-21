using System.Text;
using Microsoft.Extensions.AI;
using Mochi.Core.Domain;
using Mochi.Core.Security;
using Mochi.Core.Storage;
using Mochi.Core.Storage.Repositories;
using Mochi.Core.Tools;

namespace Mochi.Core.Sessions;

internal sealed class PromptComposer(
    string dataRoot,
    CaptureRepository captures,
    NoteRepository notes,
    TodoRepository todos,
    ConversationRepository conversations)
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
                StoredPath = attachment.StoredPath,
            });
        }

        return blocks;
    }

    public ChatMessage BuildUserChatMessage(
        string text,
        IReadOnlyList<MessageReference> references,
        IReadOnlyList<AttachmentInput> attachments,
        PathGuard pathGuard)
    {
        var builder = new StringBuilder();
        var attachmentsRoot = PathGuard.Normalize(AppPaths.AttachmentsRoot(dataRoot));
        var extraContents = new List<AIContent>();
        foreach (var reference in references)
        {
            builder.AppendLine(ResolveReference(reference, pathGuard, attachmentsRoot, extraContents));
            builder.AppendLine();
        }

        foreach (var attachment in attachments)
        {
            if (string.IsNullOrWhiteSpace(attachment.StoredPath)
                || !IsSafeAttachmentPath(attachment.StoredPath, attachmentsRoot))
            {
                builder.AppendLine($"[附件 {attachment.FileName} 路径不在受管附件目录内，已跳过读取]").AppendLine();
                continue;
            }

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
                        builder.AppendLine($"[图片附件 {attachment.FileName} 超过 20 MB，未内联发送]").AppendLine();
                        continue;
                    }

                    var bytes = File.ReadAllBytes(attachment.StoredPath);
                    extraContents.Add(new DataContent(bytes, attachment.MediaType) { Name = attachment.FileName });
                    builder.AppendLine($"[图片附件：{attachment.FileName}]").AppendLine();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    builder.AppendLine($"[图片附件 {attachment.FileName} 无法读取：{ex.Message}]").AppendLine();
                }
            }
            else if (attachment.MediaType.StartsWith("text/", StringComparison.OrdinalIgnoreCase) || attachment.MediaType == "application/json")
            {
                try
                {
                    var content = ReadLimitedText(attachment.StoredPath, MaxInlineTextChars);
                    builder.AppendLine($"【附件 {attachment.FileName}】").AppendLine(content).AppendLine();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    builder.AppendLine($"[附件 {attachment.FileName} 无法读取：{ex.Message}]").AppendLine();
                }
            }
            else
            {
                builder.AppendLine($"[文件附件：{attachment.FileName}，路径：{attachment.StoredPath}]").AppendLine();
            }
        }

        var prefix = builder.Length > 0 ? builder + "【用户问题】\n" : "";
        var contents = new List<AIContent> { new TextContent(prefix + text) };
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

    private string ResolveReference(MessageReference reference, PathGuard pathGuard, string attachmentsRoot, List<AIContent> extraContents)
    {
        switch (reference.Kind.ToLowerInvariant())
        {
            case "capture":
                var capture = captures.Get(reference.Id);
                if (capture is null)
                {
                    return $"[引用速记 {reference.Title} 已不存在]";
                }

                var capSb = new StringBuilder();
                capSb.Append("【引用速记】");
                if (!string.IsNullOrWhiteSpace(capture.Tags))
                {
                    capSb.Append($" 标签：{capture.Tags}");
                }

                capSb.AppendLine();
                if (!string.IsNullOrWhiteSpace(capture.Text))
                {
                    capSb.AppendLine(ToolText.Truncate(capture.Text, MaxInlineTextChars));
                }

                AppendAttachmentContext(capSb, capture.AttachmentPath, capture.AttachmentName, capture.MediaType, attachmentsRoot, extraContents);
                return capSb.ToString().TrimEnd();

            case "note":
                var note = notes.Get(reference.Id);
                if (note is null)
                {
                    return $"[引用笔记 {reference.Title} 已不存在]";
                }

                var noteSb = new StringBuilder();
                noteSb.AppendLine($"【引用笔记：{note.Title}】");
                if (!string.IsNullOrWhiteSpace(note.Tags))
                {
                    noteSb.AppendLine($"标签：{note.Tags}");
                }

                if (!string.IsNullOrWhiteSpace(note.BodyMd))
                {
                    noteSb.AppendLine(ToolText.Truncate(note.BodyMd, MaxInlineTextChars));
                }

                AppendAttachmentContext(noteSb, note.AttachmentPath, note.AttachmentName, note.MediaType, attachmentsRoot, extraContents);
                return noteSb.ToString().TrimEnd();

            case "todo":
                var todo = todos.Get(reference.Id);
                if (todo is null)
                {
                    return $"[引用待办 {reference.Title} 已不存在]";
                }

                var due = todo.DueAt is null
                    ? "无"
                    : DateTimeOffset.FromUnixTimeMilliseconds(todo.DueAt.Value).ToLocalTime().ToString("yyyy-MM-dd");
                var todoSb = new StringBuilder();
                todoSb.Append($"【引用待办：{todo.Title}】状态={todo.Status} 截止={due}");
                if (!string.IsNullOrWhiteSpace(todo.Tags))
                {
                    todoSb.Append($" 标签={todo.Tags}");
                }

                todoSb.AppendLine();
                if (!string.IsNullOrWhiteSpace(todo.Details))
                {
                    todoSb.AppendLine(ToolText.Truncate(todo.Details, 4000));
                }

                AppendAttachmentContext(todoSb, todo.AttachmentPath, todo.AttachmentName, todo.MediaType, attachmentsRoot, extraContents);
                return todoSb.ToString().TrimEnd();

            case "conversation":
                var conv = conversations.Get(reference.Id);
                if (conv is null)
                {
                    return $"[引用对话 {reference.Title} 已不存在]";
                }

                var recent = conversations.GetMessages(conv.Id).TakeLast(12);
                var sb = new StringBuilder();
                sb.AppendLine($"【引用对话：{conv.Title}】");
                foreach (var msg in recent)
                {
                    var role = msg.Role == MessageRole.User ? "用户" : "助手";
                    var text = string.Join(" ", msg.Blocks.Where(b => b.Kind == BlockKind.Text && !string.IsNullOrWhiteSpace(b.Text)).Select(b => b.Text));
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        sb.AppendLine($"[{role}] {ToolText.Truncate(text, 800)}");
                    }
                }

                return ToolText.Truncate(sb.ToString().TrimEnd(), MaxInlineTextChars);

            case "file":
                try
                {
                    if (!pathGuard.IsInsideAllowedRoots(reference.Id))
                    {
                        return $"[引用文件 {reference.Title} 位于允许目录之外，未自动读取]";
                    }

                    var full = pathGuard.Resolve(reference.Id);
                    if (!File.Exists(full))
                    {
                        return $"[引用文件 {reference.Title} 不存在]";
                    }

                    return $"【引用文件：{reference.Title}】\n{ReadLimitedText(full, MaxInlineTextChars)}";
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return $"[引用文件 {reference.Title} 无法读取：{ex.Message}]";
                }

            default:
                return $"【引用：{reference.Title}】";
        }
    }

    private static void AppendAttachmentContext(
        StringBuilder sb,
        string? attachmentPath,
        string? attachmentName,
        string? mediaType,
        string attachmentsRoot,
        List<AIContent> extraContents)
    {
        if (string.IsNullOrWhiteSpace(attachmentPath))
        {
            return;
        }

        var name = string.IsNullOrWhiteSpace(attachmentName) ? Path.GetFileName(attachmentPath) : attachmentName;
        var media = string.IsNullOrWhiteSpace(mediaType) ? AttachmentStore.MediaTypeFor(name) : mediaType;
        var isManaged = IsSafeAttachmentPath(attachmentPath, attachmentsRoot);
        if (!isManaged)
        {
            sb.AppendLine($"[附件 {name} 路径不在受管附件目录内，已跳过读取]");
            return;
        }

        if (!File.Exists(attachmentPath))
        {
            sb.AppendLine($"[附件 {name} 已不存在]");
            return;
        }

        var info = new FileInfo(attachmentPath);
        if (media.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
        {
            if (info.Length > MaxInlineImageBytes)
            {
                sb.AppendLine($"[图片附件：{name} 超过 20 MB，未内联发送]");
                return;
            }

            try
            {
                extraContents.Add(new DataContent(File.ReadAllBytes(attachmentPath), media) { Name = name });
                sb.AppendLine($"[图片附件：{name}]");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                sb.AppendLine($"[图片附件 {name} 无法读取：{ex.Message}]");
            }

            return;
        }

        sb.AppendLine($"[文件附件：{name}，类型：{media}，大小：{info.Length} 字节，受管路径：{attachmentPath}；请自行决定如何读取分析]");
    }

    private static bool IsSafeAttachmentPath(string storedPath, string attachmentsRoot)
    {
        try
        {
            var normalized = PathGuard.Normalize(storedPath);
            return PathGuard.IsWithin(normalized, attachmentsRoot);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string ReadLimitedText(string path, int maxChars)
    {
        using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var buffer = new char[maxChars + 1];
        var read = reader.ReadBlock(buffer, 0, buffer.Length);
        return read > maxChars
            ? new string(buffer, 0, maxChars) + "\n…（内容过长，已截断）"
            : new string(buffer, 0, read);
    }
}
