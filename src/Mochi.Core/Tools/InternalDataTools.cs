using System.ComponentModel;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Mochi.Core.Domain;
using Mochi.Core.Storage;
using Mochi.Core.Sessions;

namespace Mochi.Core.Tools;

public sealed class InternalDataTools(AgentBuildContext context)
{
    public IEnumerable<AIFunction> CreateFunctions()
    {
        yield return Create(nameof(GetCurrentTime), "get_current_time", "获取当前本地日期、时间和时区");
        yield return Create(nameof(MochiSearch), "mochi_search", "跨速记、笔记、待办和对话搜索关键词");
        yield return Create(nameof(CapturesList), "captures_list", "列出速记，可按本地日期 yyyy-MM-dd 过滤");
        yield return Create(nameof(CapturesRead), "captures_read", "读取一条速记的完整内容");
        yield return Create(nameof(CapturesCreate), "captures_create", "新增一条速记");
        yield return Create(nameof(CapturesUpdate), "captures_update", "修改一条速记");
        yield return Create(nameof(CapturesDelete), "captures_delete", "删除一条速记");
        yield return Create(nameof(NotesList), "notes_list", "列出笔记");
        yield return Create(nameof(NotesRead), "notes_read", "读取一篇笔记的完整内容");
        yield return Create(nameof(NotesCreate), "notes_create", "新建一篇笔记");
        yield return Create(nameof(NotesUpdate), "notes_update", "修改一篇笔记");
        yield return Create(nameof(NotesDelete), "notes_delete", "删除一篇笔记");
        yield return Create(nameof(TodosList), "todos_list", "列出待办，可按 open/done 过滤");
        yield return Create(nameof(TodosCreate), "todos_create", "新建一条待办");
        yield return Create(nameof(TodosUpdate), "todos_update", "修改待办或切换状态");
        yield return Create(nameof(TodosDelete), "todos_delete", "删除一条待办");
        yield return Create(nameof(ConversationsList), "conversations_list", "列出对话，可按本地日期 yyyy-MM-dd 过滤");
        yield return Create(nameof(ConversationsRead), "conversations_read", "读取指定对话最近的消息文本");
        yield return Create(nameof(ClipboardRead), "clipboard_read", "读取系统剪贴板文本");
        yield return Create(nameof(ClipboardWrite), "clipboard_write", "写入文本到系统剪贴板");
        yield return Create(nameof(ShowCard), "show_card", "向用户展示交互卡片并等待作答。questions 是问题数组，每项含 question、type（single/multi/confirm）、options（label、可选 description）与 required。");
    }

    private AIFunction Create(string methodName, string toolName, string description)
        => AIFunctionFactory.Create(typeof(InternalDataTools).GetMethod(methodName)!, this, toolName, description);

    public string GetCurrentTime()
    {
        var now = DateTimeOffset.Now;
        var tz = TimeZoneInfo.Local;
        return $"{now:yyyy-MM-dd HH:mm:ss}（{tz.DisplayName}，UTC{now:zzz}）";
    }

    public string MochiSearch(
        [Description("搜索关键词")] string query,
        [Description("范围：all、captures、notes、todos、conversations")] string scope = "all",
        [Description("每类最多返回条数")] int limit = 10)
        => Guard(() =>
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                return "错误：搜索关键词不能为空。";
            }

            limit = Math.Clamp(limit, 1, 50);
            var normalized = scope.Trim().ToLowerInvariant();
            if (normalized is not ("all" or "captures" or "notes" or "todos" or "conversations"))
            {
                return "错误：scope 仅支持 all、captures、notes、todos 或 conversations。";
            }

            var builder = new StringBuilder();
            if (normalized is "all" or "captures")
            {
                foreach (var item in context.Captures.Search(query, limit))
                {
                    builder.AppendLine($"[速记] id={item.Id} 时间={FormatTime(item.CreatedAt)} 标签={item.Tags}\n{ToolText.Truncate(item.Text, 200, "…")}");
                }
            }

            if (normalized is "all" or "notes")
            {
                foreach (var note in context.Notes.Search(query, limit))
                {
                    builder.AppendLine($"[笔记] id={note.Id} 标题={note.Title} 标签={note.Tags} 更新={FormatTime(note.UpdatedAt)}\n{ToolText.Truncate(note.BodyMd, 200, "…")}");
                }
            }

            if (normalized is "all" or "todos")
            {
                foreach (var todo in context.Todos.Search(query, limit))
                {
                    builder.AppendLine($"[待办] id={todo.Id} 状态={todo.Status} 标题={todo.Title} 截止={FormatDay(todo.DueAt)}");
                }
            }

            if (normalized is "all" or "conversations")
            {
                foreach (var conv in context.Conversations.Search(query, limit))
                {
                    builder.AppendLine($"[对话] id={conv.Id} 标题={conv.Title} 模式={conv.Mode} 更新={FormatTime(conv.UpdatedAt)}");
                }
            }

            return builder.Length == 0 ? "没有找到匹配内容。" : builder.ToString().TrimEnd();
        });

    public string CapturesList([Description("可选本地日期 yyyy-MM-dd")] string date = "", [Description("最多返回条数")] int limit = 30)
        => Guard(() =>
        {
            limit = Math.Clamp(limit, 1, 200);
            List<CaptureItem> items;
            if (!string.IsNullOrWhiteSpace(date))
            {
                if (!SqliteUtil.TryParseLocalDay(date, out var day))
                {
                    return "错误：日期格式需为 yyyy-MM-dd。";
                }

                items = context.Captures.ListByLocalDay(day, limit);
            }
            else
            {
                items = context.Captures.List(limit: limit);
            }

            if (items.Count == 0)
            {
                return "没有符合条件的速记。";
            }

            var builder = new StringBuilder();
            foreach (var item in items)
            {
                var attach = string.IsNullOrWhiteSpace(item.AttachmentPath)
                    ? ""
                    : $" 附件={item.AttachmentName ?? Path.GetFileName(item.AttachmentPath)}";
                builder.AppendLine($"id={item.Id} 时间={FormatTime(item.CreatedAt)} 来源={item.Source} 标签={item.Tags}{attach}\n{ToolText.Truncate(item.Text, 240, "…")}");
            }

            return builder.ToString().TrimEnd();
        });

    public string CapturesRead([Description("速记 id")] string id)
        => Guard(() =>
        {
            var item = context.Captures.Get(id);
            if (item is null)
            {
                return "错误：速记不存在。";
            }

            var sb = new StringBuilder();
            sb.AppendLine($"id={item.Id}");
            sb.AppendLine($"时间={FormatTime(item.CreatedAt)}");
            sb.AppendLine($"来源={item.Source}");
            sb.AppendLine($"标签={item.Tags}");
            if (!string.IsNullOrWhiteSpace(item.AttachmentPath))
            {
                sb.AppendLine($"附件={item.AttachmentName ?? Path.GetFileName(item.AttachmentPath)}（{item.MediaType ?? "未知类型"}）");
                sb.AppendLine($"附件路径={item.AttachmentPath}");
            }

            if (!string.IsNullOrWhiteSpace(item.Text))
            {
                sb.AppendLine();
                sb.AppendLine(item.Text);
            }

            return sb.ToString().TrimEnd();
        });

    public string CapturesCreate([Description("速记内容")] string text, [Description("可选标签")] string tags = "")
        => Guard(() =>
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return "错误：速记内容不能为空。";
            }

            var created = context.Captures.Add(text, CaptureSource.Agent, null, tags);
            context.NotifyDataChanged?.Invoke("captures");
            return $"已新增速记 id={created.Id}";
        });

    public string CapturesUpdate([Description("速记 id")] string id, [Description("新内容")] string text, [Description("可选标签")] string tags = "")
        => Guard(() =>
        {
            var current = context.Captures.Get(id);
            if (current is null)
            {
                return "错误：速记不存在。";
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                return "错误：速记内容不能为空。";
            }

            context.Captures.Update(current with { Text = text, Tags = ApplyOptionalUpdate(tags, current.Tags) });
            context.NotifyDataChanged?.Invoke("captures");
            return $"已更新速记 id={id}";
        });

    public string CapturesDelete([Description("速记 id")] string id)
        => Guard(() =>
        {
            if (context.Captures.Get(id) is null)
            {
                return "错误：速记不存在。";
            }

            context.Captures.Delete(id);
            context.NotifyDataChanged?.Invoke("captures");
            return $"已删除速记 id={id}";
        });

    public string NotesList([Description("最多返回条数")] int limit = 20)
        => Guard(() =>
        {
            var notes = context.Notes.List(Math.Clamp(limit, 1, 100));
            if (notes.Count == 0)
            {
                return "还没有笔记。";
            }

            var builder = new StringBuilder();
            foreach (var note in notes)
            {
                builder.AppendLine($"id={note.Id} 标题={note.Title} 标签={note.Tags} 更新={FormatTime(note.UpdatedAt)}");
            }

            return builder.ToString().TrimEnd();
        });

    public string NotesRead([Description("笔记 id")] string id)
        => Guard(() =>
        {
            var note = context.Notes.Get(id);
            if (note is null)
            {
                return "错误：笔记不存在。";
            }

            var attach = string.IsNullOrWhiteSpace(note.AttachmentPath)
                ? ""
                : $"\n附件：{note.AttachmentName ?? Path.GetFileName(note.AttachmentPath)}（{note.MediaType ?? "未知类型"}）\n附件路径：{note.AttachmentPath}";
            return $"标题：{note.Title}\n标签：{note.Tags}\n更新时间：{FormatTime(note.UpdatedAt)}{attach}\n\n{note.BodyMd}";
        });

    public string NotesCreate([Description("标题")] string title, [Description("正文（Markdown）")] string content, [Description("可选标签")] string tags = "")
        => Guard(() =>
        {
            var note = context.Notes.Add(title, content, tags, context.ConversationId);
            context.NotifyDataChanged?.Invoke("notes");
            return $"已创建笔记 id={note.Id} 标题={note.Title}";
        });

    public string NotesUpdate([Description("笔记 id")] string id, [Description("新标题，留空保留原值")] string title = "", [Description("新正文，留空保留原值，传 clear 清空")] string content = "", [Description("新标签，留空保留原值，传 clear 清空")] string tags = "")
        => Guard(() =>
        {
            var current = context.Notes.Get(id);
            if (current is null)
            {
                return "错误：笔记不存在。";
            }

            context.Notes.Update(current with
            {
                Title = string.IsNullOrWhiteSpace(title) ? current.Title : title,
                BodyMd = string.Equals(content.Trim(), "clear", StringComparison.OrdinalIgnoreCase)
                    ? ""
                    : (content.Length == 0 ? current.BodyMd : content),
                Tags = ApplyOptionalUpdate(tags, current.Tags),
            });
            context.NotifyDataChanged?.Invoke("notes");
            return $"已更新笔记 id={id}";
        });

    public string NotesDelete([Description("笔记 id")] string id)
        => Guard(() =>
        {
            if (context.Notes.Get(id) is null)
            {
                return "错误：笔记不存在。";
            }

            context.Notes.Delete(id);
            context.NotifyDataChanged?.Invoke("notes");
            return $"已删除笔记 id={id}";
        });

    public string TodosList([Description("状态过滤：all、open、done")] string status = "open", [Description("最多返回条数")] int limit = 50)
        => Guard(() =>
        {
            var filter = status.Trim().ToLowerInvariant() switch
            {
                "" or "all" => null,
                "open" => TodoStatuses.Open,
                "done" => TodoStatuses.Done,
                _ => throw new ArgumentException("status 仅支持 all、open 或 done。"),
            };

            var items = context.Todos.List(filter, Math.Clamp(limit, 1, 200));
            if (items.Count == 0)
            {
                return "没有符合条件的待办。";
            }

            var builder = new StringBuilder();
            foreach (var item in items)
            {
                var attach = string.IsNullOrWhiteSpace(item.AttachmentPath)
                    ? ""
                    : $" 附件={item.AttachmentName ?? Path.GetFileName(item.AttachmentPath)} 附件路径={item.AttachmentPath}";
                builder.AppendLine($"id={item.Id} 状态={item.Status} 标题={item.Title} 截止={FormatDay(item.DueAt)} 标签={item.Tags}{attach} 备注={ToolText.Truncate(item.Details, 100, "…")}");
            }

            return builder.ToString().TrimEnd();
        });

    public string TodosCreate([Description("待办标题")] string title, [Description("可选详情")] string details = "", [Description("可选截止日期 yyyy-MM-dd")] string dueDate = "", [Description("可选标签")] string tags = "")
        => Guard(() =>
        {
            long? dueAt = null;
            if (!string.IsNullOrWhiteSpace(dueDate))
            {
                if (!SqliteUtil.TryParseLocalDay(dueDate, out var parsed))
                {
                    return "错误：截止日期格式需为 yyyy-MM-dd。";
                }

                dueAt = SqliteUtil.EndOfLocalDayMs(parsed);
            }

            var item = context.Todos.Add(title, details, dueAt, tags, context.ConversationId);
            context.NotifyDataChanged?.Invoke("todos");
            return $"已创建待办 id={item.Id} 标题={item.Title}";
        });

    public string TodosUpdate([Description("待办 id")] string id, [Description("新标题，留空保留")] string title = "", [Description("新状态：open/done，留空保留")] string status = "", [Description("新详情，留空保留")] string details = "", [Description("新截止日期 yyyy-MM-dd，传 clear 清除")] string dueDate = "", [Description("新标签，留空保留，传 clear 清空")] string tags = "")
        => Guard(() =>
        {
            var current = context.Todos.Get(id);
            if (current is null)
            {
                return "错误：待办不存在。";
            }

            var dueAt = current.DueAt;
            if (!string.IsNullOrWhiteSpace(dueDate))
            {
                if (string.Equals(dueDate.Trim(), "clear", StringComparison.OrdinalIgnoreCase))
                {
                    dueAt = null;
                }
                else if (SqliteUtil.TryParseLocalDay(dueDate, out var parsed))
                {
                    dueAt = SqliteUtil.EndOfLocalDayMs(parsed);
                }
                else
                {
                    return "错误：截止日期格式需为 yyyy-MM-dd 或 clear。";
                }
            }

            context.Todos.Update(current with
            {
                Title = string.IsNullOrWhiteSpace(title) ? current.Title : title,
                Status = string.IsNullOrWhiteSpace(status) ? current.Status : status,
                Details = ApplyOptionalUpdate(details, current.Details),
                DueAt = dueAt,
                Tags = ApplyOptionalUpdate(tags, current.Tags),
            });
            context.NotifyDataChanged?.Invoke("todos");
            return $"已更新待办 id={id}";
        });

    public string TodosDelete([Description("待办 id")] string id)
        => Guard(() =>
        {
            if (context.Todos.Get(id) is null)
            {
                return "错误：待办不存在。";
            }

            context.Todos.Delete(id);
            context.NotifyDataChanged?.Invoke("todos");
            return $"已删除待办 id={id}";
        });

    private static string? ApplyOptionalUpdate(string raw, string? current)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return current;
        }

        return string.Equals(raw.Trim(), "clear", StringComparison.OrdinalIgnoreCase) ? null : raw;
    }

    public string ConversationsList([Description("可选本地日期 yyyy-MM-dd")] string date = "", [Description("最多返回条数")] int limit = 20)
        => Guard(() =>
        {
            var list = context.Conversations.List();
            if (!string.IsNullOrWhiteSpace(date))
            {
                if (!SqliteUtil.TryParseLocalDay(date, out var day))
                {
                    return "错误：日期格式需为 yyyy-MM-dd。";
                }

                list = list.Where(conv => DateTimeOffset.FromUnixTimeMilliseconds(conv.UpdatedAt).ToLocalTime().Date == day.Date).ToList();
            }

            list = list.Take(Math.Clamp(limit, 1, 100)).ToList();
            if (list.Count == 0)
            {
                return "没有符合条件的对话。";
            }

            var builder = new StringBuilder();
            foreach (var conv in list)
            {
                builder.AppendLine($"id={conv.Id} 标题={conv.Title} 模式={conv.Mode} 更新={FormatTime(conv.UpdatedAt)}");
            }

            return builder.ToString().TrimEnd();
        });

    public string ConversationsRead([Description("对话 id")] string id, [Description("最多读取最近多少条消息")] int limit = 20)
        => Guard(() =>
        {
            var conv = context.Conversations.Get(id);
            if (conv is null)
            {
                return "错误：对话不存在。";
            }

            var messages = context.Conversations.GetMessages(id).TakeLast(Math.Clamp(limit, 1, 60)).ToList();
            var builder = new StringBuilder();
            builder.AppendLine($"对话：{conv.Title}");
            foreach (var msg in messages)
            {
                var role = msg.Role == MessageRole.User ? "用户" : "助手";
                var text = string.Join(" ", msg.Blocks.Where(b => b.Kind == BlockKind.Text && !string.IsNullOrWhiteSpace(b.Text)).Select(b => b.Text));
                if (!string.IsNullOrWhiteSpace(text))
                {
                    builder.AppendLine($"[{role}] {ToolText.Truncate(text, 400, "…")}");
                }
            }

            return builder.ToString().TrimEnd();
        });

    public string ClipboardRead()
        => Guard(() => ToolText.Truncate(context.Clipboard.ReadText(), 8000));

    public string ClipboardWrite([Description("要写入剪贴板的文本")] string text)
        => Guard(() =>
        {
            context.Clipboard.WriteText(text);
            return $"已写入剪贴板（{text.Length} 字符）";
        });

    public async Task<string> ShowCard(
        [Description("卡片标题")] string title,
        [Description("问题列表")] List<CardQuestion> questions,
        CancellationToken cancellationToken = default)
    {
        if (context.RequestCardAsync is null)
        {
            return "错误：当前上下文不支持展示交互卡片。";
        }

        CardSpec spec;
        try
        {
            spec = CardSpecCodec.Normalize(title, questions);
        }
        catch (ArgumentException ex)
        {
            return "错误：" + ex.Message;
        }

        var json = CardSpecCodec.Serialize(spec);
        return await context.RequestCardAsync(spec.Title, json, cancellationToken).ConfigureAwait(false);
    }

    private static string Guard(Func<string> action)
    {
        try
        {
            return action();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or JsonException or Microsoft.Data.Sqlite.SqliteException)
        {
            return "错误：" + ex.Message;
        }
    }

    private static string FormatTime(long unixMs)
        => DateTimeOffset.FromUnixTimeMilliseconds(unixMs).ToLocalTime().ToString("yyyy-MM-dd HH:mm");

    private static string FormatDay(long? unixMs)
        => unixMs is null ? "无" : DateTimeOffset.FromUnixTimeMilliseconds(unixMs.Value).ToLocalTime().ToString("yyyy-MM-dd");
}
