using Microsoft.Data.Sqlite;
using Mochi.Core.Domain;

namespace Mochi.Core.Storage.Repositories;

public sealed class NoteRepository(Database db)
{
    private const string SelectColumns =
        "id, title, body_md, tags, source_conversation_id, created_at, updated_at, attachment_path, attachment_name, media_type";

    public NoteItem Add(
        string title,
        string bodyMd,
        string? tags = null,
        string? sourceConversationId = null,
        string? attachmentPath = null,
        string? attachmentName = null,
        string? mediaType = null)
    {
        var now = SqliteUtil.NowMs();
        var item = new NoteItem(
            Guid.NewGuid().ToString("N"),
            string.IsNullOrWhiteSpace(title) ? "无标题笔记" : title.Trim(),
            bodyMd,
            SqliteUtil.NormalizeOptional(tags),
            SqliteUtil.NormalizeOptional(sourceConversationId),
            now,
            now,
            SqliteUtil.NormalizeOptional(attachmentPath),
            SqliteUtil.NormalizeOptional(attachmentName),
            SqliteUtil.NormalizeOptional(mediaType));

        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO notes (id, title, body_md, tags, source_conversation_id, created_at, updated_at, attachment_path, attachment_name, media_type)
            VALUES ($id, $title, $body, $tags, $src, $created, $updated, $attachment, $attachmentName, $mediaType)
            """;
        command.Parameters.AddWithValue("$id", item.Id);
        command.Parameters.AddWithValue("$title", item.Title);
        command.Parameters.AddWithValue("$body", item.BodyMd);
        command.Parameters.AddWithValue("$tags", (object?)item.Tags ?? DBNull.Value);
        command.Parameters.AddWithValue("$src", (object?)item.SourceConversationId ?? DBNull.Value);
        command.Parameters.AddWithValue("$created", item.CreatedAt);
        command.Parameters.AddWithValue("$updated", item.UpdatedAt);
        command.Parameters.AddWithValue("$attachment", (object?)item.AttachmentPath ?? DBNull.Value);
        command.Parameters.AddWithValue("$attachmentName", (object?)item.AttachmentName ?? DBNull.Value);
        command.Parameters.AddWithValue("$mediaType", (object?)item.MediaType ?? DBNull.Value);
        command.ExecuteNonQuery();
        return item;
    }

    public void Update(NoteItem item)
    {
        var now = SqliteUtil.NowMs();
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE notes
            SET title = $title,
                body_md = $body,
                tags = $tags,
                attachment_path = $attachment,
                attachment_name = $attachmentName,
                media_type = $mediaType,
                updated_at = $updated
            WHERE id = $id
            """;
        command.Parameters.AddWithValue("$title", string.IsNullOrWhiteSpace(item.Title) ? "无标题笔记" : item.Title.Trim());
        command.Parameters.AddWithValue("$body", item.BodyMd);
        command.Parameters.AddWithValue("$tags", (object?)SqliteUtil.NormalizeOptional(item.Tags) ?? DBNull.Value);
        command.Parameters.AddWithValue("$attachment", (object?)SqliteUtil.NormalizeOptional(item.AttachmentPath) ?? DBNull.Value);
        command.Parameters.AddWithValue("$attachmentName", (object?)SqliteUtil.NormalizeOptional(item.AttachmentName) ?? DBNull.Value);
        command.Parameters.AddWithValue("$mediaType", (object?)SqliteUtil.NormalizeOptional(item.MediaType) ?? DBNull.Value);
        command.Parameters.AddWithValue("$updated", now);
        command.Parameters.AddWithValue("$id", item.Id);
        command.ExecuteNonQuery();
    }

    public void Delete(string id)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM notes WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    public NoteItem? Get(string id)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"SELECT {SelectColumns} FROM notes WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public List<NoteItem> List(int limit = 200)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {SelectColumns}
            FROM notes
            ORDER BY updated_at DESC
            LIMIT $limit
            """;
        command.Parameters.AddWithValue("$limit", limit);
        using var reader = command.ExecuteReader();
        var list = new List<NoteItem>();
        while (reader.Read())
        {
            list.Add(Map(reader));
        }

        return list;
    }

    public List<NoteItem> Search(string query, int limit = 100)
    {
        var trimmed = query.Trim();
        if (trimmed.Length == 0)
        {
            return List(limit);
        }

        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {SelectColumns}
            FROM notes
            WHERE title LIKE $q ESCAPE '\'
               OR body_md LIKE $q ESCAPE '\'
               OR tags LIKE $q ESCAPE '\'
               OR attachment_name LIKE $q ESCAPE '\'
            ORDER BY updated_at DESC
            LIMIT $limit
            """;
        command.Parameters.AddWithValue("$q", SqliteUtil.LikePattern(trimmed));
        command.Parameters.AddWithValue("$limit", limit);
        using var reader = command.ExecuteReader();
        var list = new List<NoteItem>();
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
        command.CommandText = "SELECT attachment_path FROM notes WHERE attachment_path IS NOT NULL AND attachment_path <> ''";
        using var reader = command.ExecuteReader();
        var list = new List<string>();
        while (reader.Read())
        {
            list.Add(reader.GetString(0));
        }

        return list;
    }

    public int Count()
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM notes";
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private static NoteItem Map(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetString(1),
        reader.GetString(2),
        reader.IsDBNull(3) ? null : reader.GetString(3),
        reader.IsDBNull(4) ? null : reader.GetString(4),
        reader.GetInt64(5),
        reader.GetInt64(6),
        reader.IsDBNull(7) ? null : reader.GetString(7),
        reader.IsDBNull(8) ? null : reader.GetString(8),
        reader.IsDBNull(9) ? null : reader.GetString(9));
}
