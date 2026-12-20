using Microsoft.Data.Sqlite;
using Mochi.Core.Domain;

namespace Mochi.Core.Storage.Repositories;

public sealed class CaptureRepository(Database db)
{
    public CaptureItem Add(string text, CaptureSource source = CaptureSource.Manual, string? attachmentPath = null, string? tags = null)
    {
        var now = SqliteUtil.NowMs();
        var item = new CaptureItem(
            Guid.NewGuid().ToString("N"),
            source,
            text.Trim(),
            NormalizeOptional(attachmentPath),
            NormalizeOptional(tags),
            now,
            now);

        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO captures (id, source, text, attachment_path, tags, created_at, updated_at)
            VALUES ($id, $source, $text, $attachment, $tags, $created, $updated)
            """;
        command.Parameters.AddWithValue("$id", item.Id);
        command.Parameters.AddWithValue("$source", item.Source.ToString());
        command.Parameters.AddWithValue("$text", item.Text);
        command.Parameters.AddWithValue("$attachment", (object?)item.AttachmentPath ?? DBNull.Value);
        command.Parameters.AddWithValue("$tags", (object?)item.Tags ?? DBNull.Value);
        command.Parameters.AddWithValue("$created", item.CreatedAt);
        command.Parameters.AddWithValue("$updated", item.UpdatedAt);
        command.ExecuteNonQuery();
        return item;
    }

    public void Update(CaptureItem item)
    {
        var now = SqliteUtil.NowMs();
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE captures
            SET text = $text, tags = $tags, attachment_path = $attachment, updated_at = $updated
            WHERE id = $id
            """;
        command.Parameters.AddWithValue("$text", item.Text.Trim());
        command.Parameters.AddWithValue("$tags", (object?)NormalizeOptional(item.Tags) ?? DBNull.Value);
        command.Parameters.AddWithValue("$attachment", (object?)NormalizeOptional(item.AttachmentPath) ?? DBNull.Value);
        command.Parameters.AddWithValue("$updated", now);
        command.Parameters.AddWithValue("$id", item.Id);
        command.ExecuteNonQuery();
    }

    public void Delete(string id)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM captures WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    public CaptureItem? Get(string id)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, source, text, attachment_path, tags, created_at, updated_at
            FROM captures WHERE id = $id
            """;
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public List<CaptureItem> List(long? fromMs = null, long? toMs = null, int limit = 200)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        var conditions = new List<string>();
        if (fromMs is not null)
        {
            conditions.Add("created_at >= $from");
            command.Parameters.AddWithValue("$from", fromMs.Value);
        }

        if (toMs is not null)
        {
            conditions.Add("created_at <= $to");
            command.Parameters.AddWithValue("$to", toMs.Value);
        }

        var where = conditions.Count == 0 ? "" : "WHERE " + string.Join(" AND ", conditions);
        command.CommandText = $"""
            SELECT id, source, text, attachment_path, tags, created_at, updated_at
            FROM captures {where}
            ORDER BY created_at DESC
            LIMIT $limit
            """;
        command.Parameters.AddWithValue("$limit", limit);
        using var reader = command.ExecuteReader();
        var list = new List<CaptureItem>();
        while (reader.Read())
        {
            list.Add(Map(reader));
        }

        return list;
    }

    public List<CaptureItem> ListByLocalDay(DateTime localDay, int limit = 200)
    {
        var start = new DateTimeOffset(localDay.Year, localDay.Month, localDay.Day, 0, 0, 0, DateTimeOffset.Now.Offset).ToUnixTimeMilliseconds();
        var end = SqliteUtil.EndOfLocalDayMs(localDay);
        return List(start, end, limit);
    }

    public List<CaptureItem> Search(string query, int limit = 100)
    {
        var trimmed = query.Trim();
        if (trimmed.Length == 0)
        {
            return List(limit: limit);
        }

        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, source, text, attachment_path, tags, created_at, updated_at
            FROM captures
            WHERE text LIKE $q ESCAPE '\' OR tags LIKE $q ESCAPE '\'
            ORDER BY created_at DESC
            LIMIT $limit
            """;
        command.Parameters.AddWithValue("$q", SqliteUtil.LikePattern(trimmed));
        command.Parameters.AddWithValue("$limit", limit);
        using var reader = command.ExecuteReader();
        var list = new List<CaptureItem>();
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
        command.CommandText = "SELECT COUNT(*) FROM captures";
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private static string? NormalizeOptional(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static CaptureItem Map(SqliteDataReader reader) => new(
        reader.GetString(0),
        SqliteUtil.ParseEnum(reader.GetString(1), CaptureSource.Manual),
        reader.GetString(2),
        reader.IsDBNull(3) ? null : reader.GetString(3),
        reader.IsDBNull(4) ? null : reader.GetString(4),
        reader.GetInt64(5),
        reader.GetInt64(6));
}
