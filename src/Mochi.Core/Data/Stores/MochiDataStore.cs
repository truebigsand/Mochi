using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Mochi.Core.Data;

public sealed class MochiDataStore(MochiDb db)
{
    public const int DefaultSearchLimit = 200;

    public event Action<string>? Changed;

    public FragmentRecord AddFragment(FragmentSource source, string text, string? fileRef = null, string? tags = null)
    {
        var now = SqliteUtil.NowMs();
        var record = new FragmentRecord(Guid.NewGuid().ToString("N"), source, text, fileRef, tags, now, now);
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO fragments (Id, Source, Text, FileRef, Tags, CreatedAt, UpdatedAt) VALUES ($id, $source, $text, $file, $tags, $created, $updated)";
        command.Parameters.AddWithValue("$id", record.Id);
        command.Parameters.AddWithValue("$source", record.Source.ToString());
        command.Parameters.AddWithValue("$text", record.Text);
        command.Parameters.AddWithValue("$file", (object?)record.FileRef ?? DBNull.Value);
        command.Parameters.AddWithValue("$tags", (object?)record.Tags ?? DBNull.Value);
        command.Parameters.AddWithValue("$created", record.CreatedAt);
        command.Parameters.AddWithValue("$updated", record.UpdatedAt);
        command.ExecuteNonQuery();
        Notify("fragments");
        return record;
    }

    public List<FragmentRecord> ListFragments()
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Source, Text, FileRef, Tags, CreatedAt, UpdatedAt FROM fragments ORDER BY CreatedAt DESC";
        using var reader = command.ExecuteReader();
        return ReadFragments(reader);
    }

    public List<FragmentRecord> ListFragmentsByLocalDay(DateTime localDay, int limit = 200)
    {
        var dayStart = DateTime.SpecifyKind(localDay.Date, DateTimeKind.Local);
        var start = new DateTimeOffset(dayStart);
        var end = new DateTimeOffset(DateTime.SpecifyKind(dayStart.AddDays(1), DateTimeKind.Local));
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Source, Text, FileRef, Tags, CreatedAt, UpdatedAt FROM fragments WHERE CreatedAt >= $start AND CreatedAt < $end ORDER BY CreatedAt DESC LIMIT $limit";
        command.Parameters.AddWithValue("$start", start.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$end", end.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$limit", limit);
        using var reader = command.ExecuteReader();
        return ReadFragments(reader);
    }

    public FragmentRecord? GetFragment(string id)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Source, Text, FileRef, Tags, CreatedAt, UpdatedAt FROM fragments WHERE Id = $id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? MapFragment(reader) : null;
    }

    public List<FragmentRecord> SearchFragments(string query, int limit = DefaultSearchLimit)
    {
        var pattern = SqliteUtil.LikePattern(query);
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Source, Text, FileRef, Tags, CreatedAt, UpdatedAt FROM fragments WHERE Text LIKE $q ESCAPE '\\' OR Tags LIKE $q ESCAPE '\\' ORDER BY CreatedAt DESC LIMIT $limit";
        command.Parameters.AddWithValue("$q", pattern);
        command.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 1000));
        using var reader = command.ExecuteReader();
        return ReadFragments(reader);
    }

    public void UpdateFragment(FragmentRecord fragment)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE fragments SET Text = $text, FileRef = $file, Tags = $tags, UpdatedAt = $updated WHERE Id = $id";
        command.Parameters.AddWithValue("$text", fragment.Text);
        command.Parameters.AddWithValue("$file", (object?)fragment.FileRef ?? DBNull.Value);
        command.Parameters.AddWithValue("$tags", (object?)fragment.Tags ?? DBNull.Value);
        command.Parameters.AddWithValue("$updated", SqliteUtil.NowMs());
        command.Parameters.AddWithValue("$id", fragment.Id);
        command.ExecuteNonQuery();
        Notify("fragments");
    }

    public bool DeleteFragment(string id)
    {
        var changed = Execute("DELETE FROM fragments WHERE Id = $id", id);
        if (changed)
        {
            Notify("fragments");
        }

        return changed;
    }

    public NoteRecord AddNote(string title, string contentMd, string? tags = null, string? sourceSessionId = null)
    {
        var now = SqliteUtil.NowMs();
        var record = new NoteRecord(Guid.NewGuid().ToString("N"), title, contentMd, tags, sourceSessionId, now, now);
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO notes (Id, Title, ContentMd, Tags, SourceSessionId, CreatedAt, UpdatedAt) VALUES ($id, $title, $content, $tags, $source, $created, $updated)";
        command.Parameters.AddWithValue("$id", record.Id);
        command.Parameters.AddWithValue("$title", record.Title);
        command.Parameters.AddWithValue("$content", record.ContentMd);
        command.Parameters.AddWithValue("$tags", (object?)record.Tags ?? DBNull.Value);
        command.Parameters.AddWithValue("$source", (object?)record.SourceSessionId ?? DBNull.Value);
        command.Parameters.AddWithValue("$created", record.CreatedAt);
        command.Parameters.AddWithValue("$updated", record.UpdatedAt);
        command.ExecuteNonQuery();
        Notify("notes");
        return record;
    }

    public List<NoteRecord> ListNotes()
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Title, ContentMd, Tags, SourceSessionId, CreatedAt, UpdatedAt FROM notes ORDER BY UpdatedAt DESC";
        using var reader = command.ExecuteReader();
        return ReadNotes(reader);
    }

    public NoteRecord? GetNote(string id)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Title, ContentMd, Tags, SourceSessionId, CreatedAt, UpdatedAt FROM notes WHERE Id = $id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? MapNote(reader) : null;
    }

    public List<NoteRecord> SearchNotes(string query, int limit = DefaultSearchLimit)
    {
        var pattern = SqliteUtil.LikePattern(query);
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Title, ContentMd, Tags, SourceSessionId, CreatedAt, UpdatedAt FROM notes WHERE Title LIKE $q ESCAPE '\\' OR ContentMd LIKE $q ESCAPE '\\' OR Tags LIKE $q ESCAPE '\\' ORDER BY UpdatedAt DESC LIMIT $limit";
        command.Parameters.AddWithValue("$q", pattern);
        command.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 1000));
        using var reader = command.ExecuteReader();
        return ReadNotes(reader);
    }

    public void UpdateNote(NoteRecord note)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE notes SET Title = $title, ContentMd = $content, Tags = $tags, UpdatedAt = $updated WHERE Id = $id";
        command.Parameters.AddWithValue("$title", note.Title);
        command.Parameters.AddWithValue("$content", note.ContentMd);
        command.Parameters.AddWithValue("$tags", (object?)note.Tags ?? DBNull.Value);
        command.Parameters.AddWithValue("$updated", SqliteUtil.NowMs());
        command.Parameters.AddWithValue("$id", note.Id);
        command.ExecuteNonQuery();
        Notify("notes");
    }

    public bool DeleteNote(string id)
    {
        var changed = Execute("DELETE FROM notes WHERE Id = $id", id);
        if (changed)
        {
            Notify("notes");
        }

        return changed;
    }

    public TodoRecord AddTodo(string title, string? notes = null, string? tags = null, string? sourceSessionId = null, long? dueDate = null)
    {
        var now = SqliteUtil.NowMs();
        var record = new TodoRecord(Guid.NewGuid().ToString("N"), title, notes, TodoStatuses.Open, dueDate, tags, sourceSessionId, now, null);
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO todos (Id, Title, Notes, Status, DueDate, Tags, SourceSessionId, CreatedAt, CompletedAt) VALUES ($id, $title, $notes, $status, $due, $tags, $source, $created, NULL)";
        command.Parameters.AddWithValue("$id", record.Id);
        command.Parameters.AddWithValue("$title", record.Title);
        command.Parameters.AddWithValue("$notes", (object?)record.Notes ?? DBNull.Value);
        command.Parameters.AddWithValue("$status", record.Status);
        command.Parameters.AddWithValue("$due", (object?)record.DueDate ?? DBNull.Value);
        command.Parameters.AddWithValue("$tags", (object?)record.Tags ?? DBNull.Value);
        command.Parameters.AddWithValue("$source", (object?)record.SourceSessionId ?? DBNull.Value);
        command.Parameters.AddWithValue("$created", record.CreatedAt);
        command.ExecuteNonQuery();
        Notify("todos");
        return record;
    }

    public List<TodoRecord> ListTodos(string status = "all")
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = status switch
        {
            TodoStatuses.Open => "SELECT Id, Title, Notes, Status, DueDate, Tags, SourceSessionId, CreatedAt, CompletedAt FROM todos WHERE Status = 'open' ORDER BY CreatedAt DESC",
            TodoStatuses.Done => "SELECT Id, Title, Notes, Status, DueDate, Tags, SourceSessionId, CreatedAt, CompletedAt FROM todos WHERE Status = 'done' ORDER BY CompletedAt DESC",
            _ => "SELECT Id, Title, Notes, Status, DueDate, Tags, SourceSessionId, CreatedAt, CompletedAt FROM todos ORDER BY CASE Status WHEN 'open' THEN 0 ELSE 1 END, CreatedAt DESC",
        };
        using var reader = command.ExecuteReader();
        return ReadTodos(reader);
    }

    public TodoRecord? GetTodo(string id)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Title, Notes, Status, DueDate, Tags, SourceSessionId, CreatedAt, CompletedAt FROM todos WHERE Id = $id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? MapTodo(reader) : null;
    }

    public List<TodoRecord> SearchTodos(string query, int limit = DefaultSearchLimit)
    {
        var pattern = SqliteUtil.LikePattern(query);
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Title, Notes, Status, DueDate, Tags, SourceSessionId, CreatedAt, CompletedAt FROM todos WHERE Title LIKE $q ESCAPE '\\' OR Notes LIKE $q ESCAPE '\\' OR Tags LIKE $q ESCAPE '\\' ORDER BY CreatedAt DESC LIMIT $limit";
        command.Parameters.AddWithValue("$q", pattern);
        command.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 1000));
        using var reader = command.ExecuteReader();
        return ReadTodos(reader);
    }

    public void UpdateTodo(TodoRecord todo)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE todos SET Title = $title, Notes = $notes, Status = $status, DueDate = $due, Tags = $tags, CompletedAt = $completed WHERE Id = $id";
        command.Parameters.AddWithValue("$title", todo.Title);
        command.Parameters.AddWithValue("$notes", (object?)todo.Notes ?? DBNull.Value);
        command.Parameters.AddWithValue("$status", todo.Status);
        command.Parameters.AddWithValue("$due", (object?)todo.DueDate ?? DBNull.Value);
        command.Parameters.AddWithValue("$tags", (object?)todo.Tags ?? DBNull.Value);
        command.Parameters.AddWithValue("$completed", (object?)todo.CompletedAt ?? DBNull.Value);
        command.Parameters.AddWithValue("$id", todo.Id);
        command.ExecuteNonQuery();
        Notify("todos");
    }

    public void SetTodoStatus(string id, string status)
    {
        var todo = GetTodo(id);
        if (todo is null)
        {
            return;
        }

        var normalized = status == TodoStatuses.Done ? TodoStatuses.Done : TodoStatuses.Open;
        UpdateTodo(todo with { Status = normalized, CompletedAt = normalized == TodoStatuses.Done ? SqliteUtil.NowMs() : null });
    }

    public bool DeleteTodo(string id)
    {
        var changed = Execute("DELETE FROM todos WHERE Id = $id", id);
        if (changed)
        {
            Notify("todos");
        }

        return changed;
    }

    public static bool TryParseLocalDay(string? day, out DateTime value)
    {
        if (string.IsNullOrWhiteSpace(day))
        {
            value = DateTime.Today;
            return true;
        }

        return DateTime.TryParseExact(day.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
    }

    public static long EndOfLocalDayMs(DateTime localDay)
    {
        var nextDayStart = DateTime.SpecifyKind(localDay.Date.AddDays(1), DateTimeKind.Local);
        return new DateTimeOffset(nextDayStart).ToUnixTimeMilliseconds() - 1;
    }

    private bool Execute(string sql, string id)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteNonQuery() > 0;
    }

    private void Notify(string kind)
    {
        var handlers = Changed;
        if (handlers is null)
        {
            return;
        }

        foreach (var handler in handlers.GetInvocationList().Cast<Action<string>>())
        {
            try
            {
                handler(kind);
            }
            catch
            {
                // 隔离单个订阅者异常，避免中断写入调用方或其他视图刷新。
            }
        }
    }

    private static List<FragmentRecord> ReadFragments(SqliteDataReader reader)
    {
        var list = new List<FragmentRecord>();
        while (reader.Read())
        {
            list.Add(MapFragment(reader));
        }

        return list;
    }

    private static FragmentRecord MapFragment(SqliteDataReader reader) => new(
        reader.GetString(0),
        SqliteUtil.ParseEnum(reader.GetString(1), FragmentSource.Manual),
        reader.GetString(2),
        reader.IsDBNull(3) ? null : reader.GetString(3),
        reader.IsDBNull(4) ? null : reader.GetString(4),
        reader.GetInt64(5),
        reader.GetInt64(6));

    private static List<NoteRecord> ReadNotes(SqliteDataReader reader)
    {
        var list = new List<NoteRecord>();
        while (reader.Read())
        {
            list.Add(MapNote(reader));
        }

        return list;
    }

    private static NoteRecord MapNote(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetString(1),
        reader.GetString(2),
        reader.IsDBNull(3) ? null : reader.GetString(3),
        reader.IsDBNull(4) ? null : reader.GetString(4),
        reader.GetInt64(5),
        reader.GetInt64(6));

    private static List<TodoRecord> ReadTodos(SqliteDataReader reader)
    {
        var list = new List<TodoRecord>();
        while (reader.Read())
        {
            list.Add(MapTodo(reader));
        }

        return list;
    }

    private static TodoRecord MapTodo(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetString(1),
        reader.IsDBNull(2) ? null : reader.GetString(2),
        reader.GetString(3),
        reader.IsDBNull(4) ? null : reader.GetInt64(4),
        reader.IsDBNull(5) ? null : reader.GetString(5),
        reader.IsDBNull(6) ? null : reader.GetString(6),
        reader.GetInt64(7),
        reader.IsDBNull(8) ? null : reader.GetInt64(8));
}
