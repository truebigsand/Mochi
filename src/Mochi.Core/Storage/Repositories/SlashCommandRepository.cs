using Microsoft.Data.Sqlite;
using Mochi.Core.Domain;

namespace Mochi.Core.Storage.Repositories;

public sealed class SlashCommandRepository(Database db)
{
    public void EnsureBuiltins()
    {
        var existing = List()
            .Select(command => command.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var builtins = new[]
        {
            ("总结今天的记录", "汇总今天的速记、笔记和会话，写成笔记并提炼待办", "请查看今天新增的速记和相关会话，按主题归纳要点，指出值得长期保留的内容，并写成一篇笔记；有明确行动项时创建待办。"),
            ("整理今天的待办", "盘点未完成待办并给出优先级", "请查看当前未完成的待办，结合今天的记录，合并重复项、调整标题与说明，并给出优先级建议。"),
            ("生成周复盘", "汇总最近 7 天的记录，生成周复盘笔记", "请汇总最近 7 天的速记、笔记和已完成待办，写一份周复盘笔记，包含成果、进展、问题与下周建议。"),
        };

        foreach (var (name, description, prompt) in builtins)
        {
            if (!existing.Add(name))
            {
                continue;
            }

            Add(name, description, prompt, builtin: true);
        }
    }

    public SlashCommand Add(string name, string description, string prompt, bool builtin = false)
    {
        var trimmedName = name.Trim();
        Validate(trimmedName, prompt, null);
        var now = SqliteUtil.NowMs();
        var record = new SlashCommand(
            Guid.NewGuid().ToString("N"),
            trimmedName,
            description.Trim(),
            prompt.Trim(),
            builtin,
            now,
            now);

        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO slash_commands (id, name, description, prompt, builtin, created_at, updated_at)
            VALUES ($id, $name, $description, $prompt, $builtin, $created, $updated)
            """;
        command.Parameters.AddWithValue("$id", record.Id);
        command.Parameters.AddWithValue("$name", record.Name);
        command.Parameters.AddWithValue("$description", record.Description);
        command.Parameters.AddWithValue("$prompt", record.Prompt);
        command.Parameters.AddWithValue("$builtin", record.Builtin ? 1 : 0);
        command.Parameters.AddWithValue("$created", record.CreatedAt);
        command.Parameters.AddWithValue("$updated", record.UpdatedAt);
        command.ExecuteNonQuery();
        return record;
    }

    public List<SlashCommand> List()
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, name, description, prompt, builtin, created_at, updated_at
            FROM slash_commands
            ORDER BY builtin DESC, created_at ASC
            """;
        using var reader = command.ExecuteReader();
        var list = new List<SlashCommand>();
        while (reader.Read())
        {
            list.Add(Map(reader));
        }

        return list;
    }

    public SlashCommand? Get(string id)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, name, description, prompt, builtin, created_at, updated_at
            FROM slash_commands WHERE id = $id
            """;
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public void Update(SlashCommand record)
    {
        var current = Get(record.Id) ?? throw new InvalidOperationException("斜杠指令不存在。");
        var trimmedName = record.Name.Trim();
        if (current.Builtin && !string.Equals(current.Name, trimmedName, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("内置指令不允许重命名。");
        }

        Validate(trimmedName, record.Prompt, record.Id);
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE slash_commands
            SET name = $name, description = $description, prompt = $prompt, updated_at = $updated
            WHERE id = $id
            """;
        command.Parameters.AddWithValue("$name", trimmedName);
        command.Parameters.AddWithValue("$description", record.Description.Trim());
        command.Parameters.AddWithValue("$prompt", record.Prompt.Trim());
        command.Parameters.AddWithValue("$updated", SqliteUtil.NowMs());
        command.Parameters.AddWithValue("$id", record.Id);
        command.ExecuteNonQuery();
    }

    public void Delete(string id)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM slash_commands WHERE id = $id AND builtin = 0";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    private void Validate(string trimmedName, string prompt, string? excludingId)
    {
        if (trimmedName.Length == 0)
        {
            throw new ArgumentException("指令名称不能为空。");
        }

        if (string.IsNullOrWhiteSpace(prompt))
        {
            throw new ArgumentException("指令内容不能为空。");
        }

        using var connection = db.Open();
        using var command = connection.CreateCommand();
        if (excludingId is null)
        {
            command.CommandText = "SELECT 1 FROM slash_commands WHERE name = $name COLLATE NOCASE LIMIT 1";
        }
        else
        {
            command.CommandText = "SELECT 1 FROM slash_commands WHERE name = $name COLLATE NOCASE AND id <> $id LIMIT 1";
            command.Parameters.AddWithValue("$id", excludingId);
        }

        command.Parameters.AddWithValue("$name", trimmedName);
        if (command.ExecuteScalar() is not null)
        {
            throw new InvalidOperationException("已存在同名的斜杠指令。");
        }
    }

    private static SlashCommand Map(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetString(1),
        reader.GetString(2),
        reader.GetString(3),
        reader.GetInt64(4) != 0,
        reader.GetInt64(5),
        reader.GetInt64(6));
}
