using Microsoft.Data.Sqlite;
using Mochi.Core.Domain;

namespace Mochi.Core.Storage.Repositories;

public sealed class TodoRepository(Database db)
{
    private const string SelectColumns =
        "id, title, details, status, due_at, tags, source_conversation_id, created_at, completed_at, attachment_path, attachment_name, media_type";

    public TodoItemRecord Add(
        string title,
        string? details = null,
        long? dueAt = null,
        string? tags = null,
        string? sourceConversationId = null,
        string? attachmentPath = null,
        string? attachmentName = null,
        string? mediaType = null)
    {
        var trimmedTitle = title.Trim();
        if (trimmedTitle.Length == 0)
        {
            throw new ArgumentException("待办标题不能为空。", nameof(title));
        }

        var now = SqliteUtil.NowMs();
        var item = new TodoItemRecord(
            Guid.NewGuid().ToString("N"),
            trimmedTitle,
            SqliteUtil.NormalizeOptional(details),
            TodoStatuses.Open,
            dueAt,
            SqliteUtil.NormalizeOptional(tags),
            SqliteUtil.NormalizeOptional(sourceConversationId),
            now,
            null,
            SqliteUtil.NormalizeOptional(attachmentPath),
            SqliteUtil.NormalizeOptional(attachmentName),
            SqliteUtil.NormalizeOptional(mediaType));

        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO todos (id, title, details, status, due_at, tags, source_conversation_id, created_at, completed_at, attachment_path, attachment_name, media_type)
            VALUES ($id, $title, $details, $status, $due, $tags, $src, $created, NULL, $attachment, $attachmentName, $mediaType)
            """;
        command.Parameters.AddWithValue("$id", item.Id);
        command.Parameters.AddWithValue("$title", item.Title);
        command.Parameters.AddWithValue("$details", (object?)item.Details ?? DBNull.Value);
        command.Parameters.AddWithValue("$status", item.Status);
        command.Parameters.AddWithValue("$due", (object?)item.DueAt ?? DBNull.Value);
        command.Parameters.AddWithValue("$tags", (object?)item.Tags ?? DBNull.Value);
        command.Parameters.AddWithValue("$src", (object?)item.SourceConversationId ?? DBNull.Value);
        command.Parameters.AddWithValue("$created", item.CreatedAt);
        command.Parameters.AddWithValue("$attachment", (object?)item.AttachmentPath ?? DBNull.Value);
        command.Parameters.AddWithValue("$attachmentName", (object?)item.AttachmentName ?? DBNull.Value);
        command.Parameters.AddWithValue("$mediaType", (object?)item.MediaType ?? DBNull.Value);
        command.ExecuteNonQuery();
        return item;
    }

    public void Update(TodoItemRecord item)
    {
        var trimmedTitle = item.Title.Trim();
        if (trimmedTitle.Length == 0)
        {
            throw new ArgumentException("待办标题不能为空。", nameof(item));
        }

        var normalizedStatus = NormalizeStatus(item.Status);
        long? completedAt = normalizedStatus == TodoStatuses.Done
            ? item.CompletedAt ?? SqliteUtil.NowMs()
            : null;

        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE todos
            SET title = $title,
                details = $details,
                status = $status,
                due_at = $due,
                tags = $tags,
                completed_at = $completed,
                attachment_path = $attachment,
                attachment_name = $attachmentName,
                media_type = $mediaType
            WHERE id = $id
            """;
        command.Parameters.AddWithValue("$title", trimmedTitle);
        command.Parameters.AddWithValue("$details", (object?)SqliteUtil.NormalizeOptional(item.Details) ?? DBNull.Value);
        command.Parameters.AddWithValue("$status", normalizedStatus);
        command.Parameters.AddWithValue("$due", (object?)item.DueAt ?? DBNull.Value);
        command.Parameters.AddWithValue("$tags", (object?)SqliteUtil.NormalizeOptional(item.Tags) ?? DBNull.Value);
        command.Parameters.AddWithValue("$completed", (object?)completedAt ?? DBNull.Value);
        command.Parameters.AddWithValue("$attachment", (object?)SqliteUtil.NormalizeOptional(item.AttachmentPath) ?? DBNull.Value);
        command.Parameters.AddWithValue("$attachmentName", (object?)SqliteUtil.NormalizeOptional(item.AttachmentName) ?? DBNull.Value);
        command.Parameters.AddWithValue("$mediaType", (object?)SqliteUtil.NormalizeOptional(item.MediaType) ?? DBNull.Value);
        command.Parameters.AddWithValue("$id", item.Id);
        command.ExecuteNonQuery();
    }

    public void SetStatus(string id, string status)
    {
        var normalizedStatus = NormalizeStatus(status);
        long? completedAt = normalizedStatus == TodoStatuses.Done ? SqliteUtil.NowMs() : null;
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE todos SET status = $status, completed_at = $completed WHERE id = $id";
        command.Parameters.AddWithValue("$status", normalizedStatus);
        command.Parameters.AddWithValue("$completed", (object?)completedAt ?? DBNull.Value);
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    public void Delete(string id)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM todos WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    public TodoItemRecord? Get(string id)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {SelectColumns} FROM todos WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public List<TodoItemRecord> List(string? status = null, int limit = 300)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        var where = "";
        if (!string.IsNullOrWhiteSpace(status))
        {
            where = "WHERE status = $status";
            command.Parameters.AddWithValue("$status", NormalizeStatus(status));
        }

        command.CommandText = $"""
            SELECT {SelectColumns}
            FROM todos {where}
            ORDER BY CASE WHEN status = 'open' THEN 0 ELSE 1 END,
                     CASE WHEN due_at IS NULL THEN 1 ELSE 0 END,
                     due_at ASC,
                     created_at DESC
            LIMIT $limit
            """;
        command.Parameters.AddWithValue("$limit", limit);
        using var reader = command.ExecuteReader();
        var list = new List<TodoItemRecord>();
        while (reader.Read())
        {
            list.Add(Map(reader));
        }

        return list;
    }

    public List<TodoItemRecord> Search(string query, int limit = 100)
    {
        var trimmed = query.Trim();
        if (trimmed.Length == 0)
        {
            return List(limit: limit);
        }

        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {SelectColumns}
            FROM todos
            WHERE title LIKE $q ESCAPE '\'
               OR details LIKE $q ESCAPE '\'
               OR tags LIKE $q ESCAPE '\'
               OR attachment_name LIKE $q ESCAPE '\'
            ORDER BY CASE WHEN status = 'open' THEN 0 ELSE 1 END, created_at DESC
            LIMIT $limit
            """;
        command.Parameters.AddWithValue("$q", SqliteUtil.LikePattern(trimmed));
        command.Parameters.AddWithValue("$limit", limit);
        using var reader = command.ExecuteReader();
        var list = new List<TodoItemRecord>();
        while (reader.Read())
        {
            list.Add(Map(reader));
        }

        return list;
    }

    public List<string> ListReferencedAttachmentPaths()
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT attachment_path FROM todos WHERE attachment_path IS NOT NULL AND attachment_path <> ''";
        using var reader = command.ExecuteReader();
        var list = new List<string>();
        while (reader.Read())
        {
            list.Add(reader.GetString(0));
        }

        return list;
    }

    public int Count(string? status = null)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        if (string.IsNullOrWhiteSpace(status))
        {
            command.CommandText = "SELECT COUNT(*) FROM todos";
        }
        else
        {
            command.CommandText = "SELECT COUNT(*) FROM todos WHERE status = $status";
            command.Parameters.AddWithValue("$status", NormalizeStatus(status));
        }

        return Convert.ToInt32(command.ExecuteScalar());
    }

    private static string NormalizeStatus(string status)
    {
        var normalized = status.Trim().ToLowerInvariant();
        if (normalized is TodoStatuses.Open or TodoStatuses.Done)
        {
            return normalized;
        }

        throw new ArgumentException($"不支持的待办状态：{status}，仅支持 open 或 done。", nameof(status));
    }

    private static TodoItemRecord Map(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetString(1),
        reader.IsDBNull(2) ? null : reader.GetString(2),
        reader.GetString(3),
        reader.IsDBNull(4) ? null : reader.GetInt64(4),
        reader.IsDBNull(5) ? null : reader.GetString(5),
        reader.IsDBNull(6) ? null : reader.GetString(6),
        reader.GetInt64(7),
        reader.IsDBNull(8) ? null : reader.GetInt64(8),
        reader.IsDBNull(9) ? null : reader.GetString(9),
        reader.IsDBNull(10) ? null : reader.GetString(10),
        reader.IsDBNull(11) ? null : reader.GetString(11));
}
