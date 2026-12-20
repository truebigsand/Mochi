using Microsoft.Data.Sqlite;

namespace Mochi.Core.Data;

public sealed class SlashCommandStore(MochiDb db)
{
    public void EnsureBuiltins()
    {
        var existing = List()
            .Select(command => command.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var builtins = new[]
        {
            ("总结今天的记录", "汇总今天的碎片、笔记和会话，写成笔记并提炼待办", "请查看今天新增的碎片记录和相关会话，按主题归纳要点，指出值得长期保留的内容，并写成一篇笔记；有明确行动项时创建待办。"),
            ("整理今天的待办", "盘点未完成待办并给出优先级", "请查看当前未完成的待办，结合今天的记录，合并重复项、调整标题与说明，并给出优先级建议。"),
            ("生成周复盘", "汇总最近 7 天的记录，生成周复盘笔记", "请汇总最近 7 天的碎片记录、笔记和已完成待办，写一份周复盘笔记，包含成果、进展、问题与下周建议。"),
        };
        foreach (var (name, description, prompt) in builtins)
        {
            if (existing.Contains(name))
            {
                continue;
            }

            Add(name, description, prompt, builtin: true);
            existing.Add(name);
        }
    }

    public SlashCommandRecord Add(string name, string description, string prompt, bool builtin = false)
    {
        var trimmedName = name.Trim();
        Validate(trimmedName, prompt, null);
        var now = SqliteUtil.NowMs();
        var record = new SlashCommandRecord(Guid.NewGuid().ToString("N"), trimmedName, description.Trim(), prompt.Trim(), builtin, now, now);
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO slash_commands (Id, Name, Description, Prompt, Builtin, CreatedAt, UpdatedAt) VALUES ($id, $name, $description, $prompt, $builtin, $created, $updated)";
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

    public List<SlashCommandRecord> List()
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Name, Description, Prompt, Builtin, CreatedAt, UpdatedAt FROM slash_commands ORDER BY Builtin DESC, CreatedAt";
        using var reader = command.ExecuteReader();
        var list = new List<SlashCommandRecord>();
        while (reader.Read())
        {
            list.Add(Map(reader));
        }

        return list;
    }

    public SlashCommandRecord? Get(string id)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Name, Description, Prompt, Builtin, CreatedAt, UpdatedAt FROM slash_commands WHERE Id = $id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public void Update(SlashCommandRecord record)
    {
        var trimmedName = record.Name.Trim();
        Validate(trimmedName, record.Prompt, record.Id);
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE slash_commands SET Name = $name, Description = $description, Prompt = $prompt, UpdatedAt = $updated WHERE Id = $id";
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
        command.CommandText = "DELETE FROM slash_commands WHERE Id = $id AND Builtin = 0";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    private void Validate(string trimmedName, string prompt, string? excludingId)
    {
        if (string.IsNullOrWhiteSpace(trimmedName))
        {
            throw new ArgumentException("命令名称不能为空。");
        }

        if (string.IsNullOrWhiteSpace(prompt))
        {
            throw new ArgumentException("命令提示词不能为空。");
        }

        using var connection = db.Open();
        using var command = connection.CreateCommand();
        if (excludingId is null)
        {
            command.CommandText = "SELECT 1 FROM slash_commands WHERE Name = $name COLLATE NOCASE LIMIT 1";
        }
        else
        {
            command.CommandText = "SELECT 1 FROM slash_commands WHERE Name = $name COLLATE NOCASE AND Id <> $id LIMIT 1";
            command.Parameters.AddWithValue("$id", excludingId);
        }

        command.Parameters.AddWithValue("$name", trimmedName);
        if (command.ExecuteScalar() is not null)
        {
            throw new InvalidOperationException("已存在同名的斜杠命令。");
        }
    }

    private static SlashCommandRecord Map(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetString(1),
        reader.GetString(2),
        reader.GetString(3),
        reader.GetInt64(4) != 0,
        reader.GetInt64(5),
        reader.GetInt64(6));
}
