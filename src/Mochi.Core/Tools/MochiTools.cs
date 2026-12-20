using System.ComponentModel;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.AI;
using Mochi.Core.Agent;
using Mochi.Core.Data;

namespace Mochi.Core.Tools;

public sealed class MochiToolSet(AgentBuildContext context)
{
    private readonly MochiDataStore _data = context.Data;
    private readonly SessionStore _sessions = context.Sessions;
    private readonly ClipboardService _clipboard = context.Clipboard;
    private readonly string _sessionId = context.SessionId;

    public IEnumerable<AIFunction> CreateFunctions()
    {
        yield return Create(nameof(MochiSearch), "mochi_search", "跨笔记、待办、碎片和会话搜索关键词");
        yield return Create(nameof(NotesList), "notes_list", "列出最近的笔记（标题、标签、时间）");
        yield return Create(nameof(NotesRead), "notes_read", "读取一篇笔记的完整 Markdown 内容");
        yield return Create(nameof(NotesCreate), "notes_create", "新建一篇笔记");
        yield return Create(nameof(NotesUpdate), "notes_update", "修改笔记的标题、内容或标签");
        yield return Create(nameof(NotesDelete), "notes_delete", "删除一篇笔记");
        yield return Create(nameof(TodosList), "todos_list", "列出待办（open、done 或 all）");
        yield return Create(nameof(TodosCreate), "todos_create", "新建一条待办");
        yield return Create(nameof(TodosUpdate), "todos_update", "修改待办的标题、备注、状态、标签或到期日");
        yield return Create(nameof(TodosDelete), "todos_delete", "删除一条待办");
        yield return Create(nameof(FragmentsList), "fragments_list", "列出碎片记录，可按本地日期 yyyy-MM-dd 过滤");
        yield return Create(nameof(FragmentsRead), "fragments_read", "读取一条碎片记录的完整文本");
        yield return Create(nameof(FragmentsCreate), "fragments_create", "新增一条碎片记录");
        yield return Create(nameof(FragmentsUpdate), "fragments_update", "修改一条碎片记录的文本或标签");
        yield return Create(nameof(FragmentsDelete), "fragments_delete", "删除一条碎片记录");
        yield return Create(nameof(SessionsList), "sessions_list", "列出会话，可按本地日期 yyyy-MM-dd 过滤");
        yield return Create(nameof(SessionsRead), "sessions_read", "读取指定会话最近若干条消息的文本");
        yield return Create(nameof(ClipboardRead), "clipboard_read", "读取剪贴板中的文本");
        yield return Create(nameof(ClipboardWrite), "clipboard_write", "把文本写入剪贴板");
        yield return Create(nameof(ShowCard), "show_card", "向用户展示一张交互卡片并等待作答。questions 是问题数组：每个问题有 question、type（single 单选 / multi 多选 / confirm 确认）、options（每项 label 与可选 description）和 required。返回用户作答的 JSON，请据此继续。");
    }

    private AIFunction Create(string methodName, string toolName, string description)
        => AIFunctionFactory.Create(typeof(MochiToolSet).GetMethod(methodName)!, this, toolName, description);

    public string MochiSearch([Description("搜索关键词")] string query, [Description("范围：all、notes、todos、fragments、sessions")] string scope = "all", [Description("每类最多返回条数")] int limit = 10)
        => Guard(() =>
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                return "错误：搜索关键词不能为空。";
            }

            limit = Math.Clamp(limit, 1, 50);
            var normalized = scope.Trim().ToLowerInvariant();
            if (normalized is not ("all" or "notes" or "todos" or "fragments" or "sessions"))
            {
                return "错误：scope 仅支持 all、notes、todos、fragments 或 sessions。";
            }

            var builder = new StringBuilder();
            if (normalized is "all" or "notes")
            {
                foreach (var note in _data.SearchNotes(query, limit))
                {
                    AppendLine(builder, $"[笔记] id={note.Id} 标题={note.Title} 标签={note.Tags} 更新={FormatTime(note.UpdatedAt)}\n{ToolText.Truncate(note.ContentMd, 200, "…")}");
                }
            }

            if (normalized is "all" or "todos")
            {
                foreach (var todo in _data.SearchTodos(query, limit))
                {
                    AppendLine(builder, $"[待办] id={todo.Id} 状态={todo.Status} 标题={todo.Title} 标签={todo.Tags} 备注={ToolText.Truncate(todo.Notes, 120, "…")}");
                }
            }

            if (normalized is "all" or "fragments")
            {
                foreach (var fragment in _data.SearchFragments(query, limit))
                {
                    AppendLine(builder, $"[碎片] id={fragment.Id} 时间={FormatTime(fragment.CreatedAt)} 来源={fragment.Source} 标签={fragment.Tags}\n{ToolText.Truncate(fragment.Text, 200, "…")}");
                }
            }

            if (normalized is "all" or "sessions")
            {
                foreach (var session in _sessions.SearchSessions(query).Take(limit))
                {
                    AppendLine(builder, $"[会话] id={session.Id} 标题={session.Title} 来源={session.Origin} 更新={FormatTime(session.UpdatedAt)}");
                }
            }

            return builder.Length == 0 ? "没有找到匹配内容。" : builder.ToString().TrimEnd();
        });

    public string NotesList([Description("最多返回条数")] int limit = 20)
        => Guard(() =>
        {
            var notes = _data.ListNotes().Take(Math.Clamp(limit, 1, 100)).ToList();
            if (notes.Count == 0)
            {
                return "还没有笔记。";
            }

            var builder = new StringBuilder();
            foreach (var note in notes)
            {
                AppendLine(builder, $"id={note.Id} 标题={note.Title} 标签={note.Tags} 更新={FormatTime(note.UpdatedAt)}");
            }

            return builder.ToString().TrimEnd();
        });

    public string NotesRead([Description("笔记 id")] string id)
        => Guard(() =>
        {
            var note = _data.GetNote(id);
            return note is null
                ? "错误：笔记不存在。"
                : $"标题：{note.Title}\n标签：{note.Tags}\n更新时间：{FormatTime(note.UpdatedAt)}\n\n{note.ContentMd}";
        });

    public string NotesCreate([Description("笔记标题")] string title, [Description("Markdown 正文")] string contentMarkdown, [Description("标签，可留空")] string tags = "")
        => Guard(() =>
        {
            if (string.IsNullOrWhiteSpace(title))
            {
                return "错误：笔记标题不能为空。";
            }

            var note = _data.AddNote(title.Trim(), contentMarkdown, string.IsNullOrWhiteSpace(tags) ? null : tags.Trim(), _sessionId);
            return $"已创建笔记，id={note.Id}，标题={note.Title}";
        });

    public string NotesUpdate([Description("笔记 id")] string id, [Description("新标题，留空或 null 不修改")] string? title = null, [Description("新的 Markdown 正文，null 不修改")] string? contentMarkdown = null, [Description("新标签，null 不修改，填空字符串清空")] string? tags = null)
        => Guard(() =>
        {
            var note = _data.GetNote(id);
            if (note is null)
            {
                return "错误：笔记不存在。";
            }

            _data.UpdateNote(note with
            {
                Title = string.IsNullOrWhiteSpace(title) ? note.Title : title.Trim(),
                ContentMd = contentMarkdown ?? note.ContentMd,
                Tags = tags is null ? note.Tags : (string.IsNullOrWhiteSpace(tags) ? null : tags.Trim()),
            });
            return $"已更新笔记 {id}";
        });

    public string NotesDelete([Description("笔记 id")] string id)
        => Guard(() => _data.DeleteNote(id) ? $"已删除笔记 {id}" : "错误：笔记不存在。");

    public string TodosList([Description("状态：open、done 或 all")] string status = "all")
        => Guard(() =>
        {
            var normalized = status.Trim().ToLowerInvariant();
            if (normalized is not ("all" or "open" or "done"))
            {
                return "错误：status 仅支持 open、done 或 all。";
            }

            var todos = _data.ListTodos(normalized);
            if (todos.Count == 0)
            {
                return "没有待办。";
            }

            var nowMs = SqliteUtil.NowMs();
            var builder = new StringBuilder();
            foreach (var todo in todos)
            {
                var mark = todo.Status == TodoStatuses.Done ? "[x]" : "[ ]";
                var due = todo.DueDate is long dueMs
                    ? $" 到期={FormatDue(dueMs)}" + (todo.Status == TodoStatuses.Open && dueMs < nowMs ? "（已逾期）" : "")
                    : "";
                AppendLine(builder, $"id={todo.Id} {mark} 标题={todo.Title} 标签={todo.Tags} 备注={ToolText.Truncate(todo.Notes, 160, "…")} 创建={FormatTime(todo.CreatedAt)}{due}");
            }

            return builder.ToString().TrimEnd();
        });

    public string TodosCreate([Description("待办标题")] string title, [Description("备注，可留空")] string notes = "", [Description("标签，可留空")] string tags = "", [Description("到期日 yyyy-MM-dd，可留空")] string dueDate = "")
        => Guard(() =>
        {
            if (string.IsNullOrWhiteSpace(title))
            {
                return "错误：待办标题不能为空。";
            }

            long? due = null;
            if (!string.IsNullOrWhiteSpace(dueDate))
            {
                if (!MochiDataStore.TryParseLocalDay(dueDate, out var date))
                {
                    return "错误：到期日格式应为 yyyy-MM-dd。";
                }

                due = MochiDataStore.EndOfLocalDayMs(date);
            }

            var todo = _data.AddTodo(title.Trim(), string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(), string.IsNullOrWhiteSpace(tags) ? null : tags.Trim(), _sessionId, due);
            return $"已创建待办，id={todo.Id}，标题={todo.Title}";
        });

    public string TodosUpdate([Description("待办 id")] string id, [Description("新标题，留空或 null 不修改")] string? title = null, [Description("新备注，null 不修改，填 - 或空字符串清空")] string? notes = null, [Description("新状态：open 或 done，留空不修改")] string? status = null, [Description("新标签，null 不修改，填 - 或空字符串清空")] string? tags = null, [Description("新到期日 yyyy-MM-dd，留空不修改，填 - 清除")] string? dueDate = null)
        => Guard(() =>
        {
            var todo = _data.GetTodo(id);
            if (todo is null)
            {
                return "错误：待办不存在。";
            }

            var newStatus = todo.Status;
            if (!string.IsNullOrWhiteSpace(status))
            {
                var normalizedStatus = status.Trim().ToLowerInvariant();
                if (normalizedStatus is not (TodoStatuses.Open or TodoStatuses.Done))
                {
                    return "错误：status 仅支持 open 或 done。";
                }

                newStatus = normalizedStatus;
            }

            var newDue = todo.DueDate;
            if (!string.IsNullOrWhiteSpace(dueDate))
            {
                var value = dueDate.Trim();
                if (value == "-")
                {
                    newDue = null;
                }
                else if (MochiDataStore.TryParseLocalDay(value, out var date))
                {
                    newDue = MochiDataStore.EndOfLocalDayMs(date);
                }
                else
                {
                    return "错误：到期日格式应为 yyyy-MM-dd。";
                }
            }

            _data.UpdateTodo(todo with
            {
                Title = string.IsNullOrWhiteSpace(title) ? todo.Title : title.Trim(),
                Notes = NormalizeClearable(notes, todo.Notes),
                Status = newStatus,
                CompletedAt = newStatus == TodoStatuses.Done ? (todo.CompletedAt ?? SqliteUtil.NowMs()) : null,
                Tags = NormalizeClearable(tags, todo.Tags),
                DueDate = newDue,
            });
            return $"已更新待办 {id}";
        });

    public string TodosDelete([Description("待办 id")] string id)
        => Guard(() => _data.DeleteTodo(id) ? $"已删除待办 {id}" : "错误：待办不存在。");

    public string FragmentsList([Description("本地日期 yyyy-MM-dd，留空表示全部")] string? day = null, [Description("最多返回条数")] int limit = 50)
        => Guard(() =>
        {
            limit = Math.Clamp(limit, 1, 200);
            List<FragmentRecord> fragments;
            if (string.IsNullOrWhiteSpace(day))
            {
                fragments = _data.ListFragments().Take(limit).ToList();
            }
            else if (MochiDataStore.TryParseLocalDay(day, out var date))
            {
                fragments = _data.ListFragmentsByLocalDay(date, limit);
            }
            else
            {
                return "错误：日期格式应为 yyyy-MM-dd。";
            }

            if (fragments.Count == 0)
            {
                return "没有碎片记录。";
            }

            var builder = new StringBuilder();
            foreach (var fragment in fragments)
            {
                AppendLine(builder, $"id={fragment.Id} 时间={FormatTime(fragment.CreatedAt)} 来源={fragment.Source} 标签={fragment.Tags}\n{ToolText.Truncate(fragment.Text, 300, "…")}");
            }

            return builder.ToString().TrimEnd();
        });

    public string FragmentsRead([Description("碎片 id")] string id)
        => Guard(() =>
        {
            var fragment = _data.GetFragment(id);
            return fragment is null
                ? "错误：碎片记录不存在。"
                : $"时间：{FormatTime(fragment.CreatedAt)} 来源：{fragment.Source} 标签：{fragment.Tags}\n\n{fragment.Text}";
        });

    public string FragmentsCreate([Description("碎片文本")] string text, [Description("标签，可留空")] string tags = "")
        => Guard(() =>
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return "错误：碎片文本不能为空。";
            }

            var fragment = _data.AddFragment(FragmentSource.Agent, text.Trim(), tags: string.IsNullOrWhiteSpace(tags) ? null : tags.Trim());
            return $"已新增碎片记录，id={fragment.Id}";
        });

    public string FragmentsUpdate([Description("碎片 id")] string id, [Description("新的文本")] string text, [Description("新标签，null 不修改，填空字符串清空")] string? tags = null)
        => Guard(() =>
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return "错误：碎片文本不能为空。";
            }

            var fragment = _data.GetFragment(id);
            if (fragment is null)
            {
                return "错误：碎片记录不存在。";
            }

            _data.UpdateFragment(fragment with
            {
                Text = text.Trim(),
                Tags = tags is null ? fragment.Tags : (string.IsNullOrWhiteSpace(tags) ? null : tags.Trim()),
            });
            return $"已更新碎片记录 {id}";
        });

    public string FragmentsDelete([Description("碎片 id")] string id)
        => Guard(() => _data.DeleteFragment(id) ? $"已删除碎片记录 {id}" : "错误：碎片记录不存在。");

    public string SessionsList([Description("本地日期 yyyy-MM-dd，留空表示全部")] string? day = null, [Description("最多返回条数")] int limit = 20)
        => Guard(() =>
        {
            limit = Math.Clamp(limit, 1, 100);
            IEnumerable<SessionRecord> query = _sessions.ListSessions();
            if (!string.IsNullOrWhiteSpace(day))
            {
                if (!MochiDataStore.TryParseLocalDay(day, out var date))
                {
                    return "错误：日期格式应为 yyyy-MM-dd。";
                }

                var start = new DateTimeOffset(DateTime.SpecifyKind(date.Date, DateTimeKind.Local));
                var end = new DateTimeOffset(DateTime.SpecifyKind(date.Date.AddDays(1), DateTimeKind.Local));
                var startMs = start.ToUnixTimeMilliseconds();
                var endMs = end.ToUnixTimeMilliseconds();
                query = query.Where(session => session.UpdatedAt >= startMs && session.UpdatedAt < endMs);
            }

            var sessions = query.Take(limit).ToList();
            if (sessions.Count == 0)
            {
                return "没有会话。";
            }

            var builder = new StringBuilder();
            foreach (var session in sessions)
            {
                AppendLine(builder, $"id={session.Id} 标题={session.Title} 来源={session.Origin} 更新={FormatTime(session.UpdatedAt)}");
            }

            return builder.ToString().TrimEnd();
        });

    public string SessionsRead([Description("会话 id")] string sessionId, [Description("最多读取的消息条数")] int limit = 20)
        => Guard(() =>
        {
            var session = _sessions.GetSession(sessionId);
            if (session is null)
            {
                return "错误：会话不存在。";
            }

            var messages = _sessions.GetMessages(sessionId);
            if (messages.Count == 0)
            {
                return "该会话还没有消息。";
            }

            var builder = new StringBuilder();
            AppendLine(builder, $"会话：{session.Title}（{FormatTime(session.UpdatedAt)}）");
            var total = 0;
            foreach (var message in messages.Skip(Math.Max(0, messages.Count - Math.Clamp(limit, 1, 100))))
            {
                var text = string.Join("\n", message.Blocks.Where(block => block.Kind == BlockKind.Text).Select(block => block.Text));
                if (string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                var piece = $"{(message.Role == MessageRole.User ? "用户" : "助手")}：{ToolText.Truncate(text, 800, "…")}";
                total += piece.Length;
                if (total > 8000)
                {
                    AppendLine(builder, "……（内容过长，已截断）");
                    break;
                }

                AppendLine(builder, piece);
            }

            return builder.ToString().TrimEnd();
        });

    public string ClipboardRead()
    {
        try
        {
            var text = _clipboard.ReadText();
            return string.IsNullOrEmpty(text) ? "剪贴板中没有文本。" : ToolText.Truncate(text, 4000, "…");
        }
        catch (Exception exception)
        {
            return "错误：" + exception.Message;
        }
    }

    public string ClipboardWrite([Description("要写入剪贴板的文本")] string text)
    {
        try
        {
            _clipboard.WriteText(text);
            return "已写入剪贴板。";
        }
        catch (Exception exception)
        {
            return "错误：" + exception.Message;
        }
    }

    public async Task<string> ShowCard(
        [Description("卡片标题")] string title,
        [Description("问题列表；每个问题包含 question、type（single/multi/confirm）、options（label 与 description）和 required")] List<CardQuestion> questions,
        CancellationToken cancellationToken)
    {
        if (context.RequestCard is null)
        {
            return "错误：当前运行环境不支持卡片。";
        }

        CardSpec spec;
        try
        {
            spec = CardSpecCodec.Normalize(title, questions);
        }
        catch (ArgumentException exception)
        {
            return "错误：" + exception.Message;
        }

        return await context.RequestCard(spec.Title, CardSpecCodec.Serialize(spec), cancellationToken);
    }

    private static string Guard(Func<string> action)
    {
        try
        {
            return action();
        }
        catch (SqliteException exception)
        {
            return "错误：数据库操作失败：" + exception.Message;
        }
    }

    private static string? NormalizeClearable(string? value, string? current)
    {
        if (value is null)
        {
            return current;
        }

        var trimmed = value.Trim();
        return trimmed.Length == 0 || trimmed == "-" ? null : trimmed;
    }

    private static void AppendLine(StringBuilder builder, string line) => builder.AppendLine(line).AppendLine();

    private static string FormatTime(long milliseconds) => DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).ToLocalTime().ToString("yyyy-MM-dd HH:mm");

    private static string FormatDue(long milliseconds) => DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).ToLocalTime().ToString("yyyy-MM-dd");
}
