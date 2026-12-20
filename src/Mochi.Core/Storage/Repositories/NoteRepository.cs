using Microsoft.Data.Sqlite;
using Mochi.Core.Domain;

namespace Mochi.Core.Storage.Repositories;

public sealed class NoteRepository(Database db)
{
    public NoteItem Add(string title, string bodyMd, string? tags = null, string? sourceConversationId = null)
    {
        var now = SqliteUtil.NowMs();
        var item = new NoteItem(
            Guid.NewGuid().ToString("N"),
            string.IsNullOrWhiteSpace(title) ? "无标题笔记" : title.Trim(),
            bodyMd,
            NormalizeOptional(tags),
            NormalizeOptional(sourceConversationId),
            now,
            now);

        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO notes (id, title, body_md, tags, source_conversation_id, created_at, updated_at)
            VALUES ($id, $title, $body, $tags, $src, $created, $updated)
            """;
        command.Parameters.AddWithValue("$id", item.Id);
        command.Parameters.AddWithValue("$title", item.Title);
        command.Parameters.AddWithValue("$body", item.BodyMd);
        command.Parameters.AddWithValue("$tags", (object?)item.Tags ?? DBNull.Value);
        command.Parameters.AddWithValue("$src", (object?)item.SourceConversationId ?? DBNull.Value);
        command.Parameters.AddWithValue("$created", item.CreatedAt);
        command.Parameters.AddWithValue("$updated", item.UpdatedAt);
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
            SET title = $title, body_md = $body, tags = $tags, updated_at = $updated
            WHERE id = $id
            """;
        command.Parameters.AddWithValue("$title", string.IsNullOrWhiteSpace(item.Title) ? "无标题笔记" : item.Title.Trim());
        command.Parameters.AddWithValue("$body", item.BodyMd);
        command.Parameters.AddWithValue("$tags", (object?)NormalizeOptional(item.Tags) ?? DBNull.Value);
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
        command.CommandText = """
            SELECT id, title, body_md, tags, source_conversation_id, created_at, updated_at
            FROM notes WHERE id = $id
            """;
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public List<NoteItem> List(int limit = 200)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, title, body_md, tags, source_conversation_id, created_at, updated_at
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
        command.CommandText = """
            SELECT id, title, body_md, tags, source_conversation_id, created_at, updated_at
            FROM notes
            WHERE title LIKE $q ESCAPE '\' OR body_md LIKE $q ESCAPE '\' OR tags LIKE $q ESCAPE '\'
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

    public int Count()
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM notes";
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private static string? NormalizeOptional(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static NoteItem Map(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetString(1),
        reader.GetString(2),
        reader.IsDBNull(3) ? null : reader.GetString(3),
        reader.IsDBNull(4) ? null : reader.GetString(4),
        reader.GetInt64(5),
        reader.GetInt64(6));
}
