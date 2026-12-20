using Microsoft.Data.Sqlite;
using Mochi.Core.Domain;

namespace Mochi.Core.Storage.Repositories;

public sealed class AgentTemplateRepository(Database db, SettingsRepository settings)
{
    public void EnsureDefaults()
    {
        if (settings.Get(SettingKeys.TemplatesSeeded, false))
        {
            return;
        }

        if (List().Count == 0)
        {
            Add("资料调研", "梳理资料、对比信息并给出带来源的要点", "你是资料调研子代理。围绕分配的任务收集与对比信息，输出要点、结论和不确定项。不要编造；使用简体中文，结果简洁、结构化。");
            Add("代码审查", "审查风险、缺陷和可操作的改进建议", "你是代码审查子代理。认真阅读任务与提供的背景，指出正确性、安全性和可维护性问题，给出可操作的修改建议。不要修改文件；使用简体中文。");
            Add("测试设计", "为功能设计边界用例与验证步骤", "你是测试设计子代理。根据任务输出高价值测试用例、边界条件和验证步骤，覆盖正常路径与失败路径；使用简体中文。");
        }

        settings.Set(SettingKeys.TemplatesSeeded, true);
    }

    public List<AgentTemplate> List()
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, name, description, instructions, provider_id, created_at, updated_at
            FROM agent_templates ORDER BY created_at ASC
            """;
        using var reader = command.ExecuteReader();
        var list = new List<AgentTemplate>();
        while (reader.Read())
        {
            list.Add(Map(reader));
        }

        return list;
    }

    public AgentTemplate? Get(string id)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, name, description, instructions, provider_id, created_at, updated_at
            FROM agent_templates WHERE id = $id
            """;
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public AgentTemplate Add(string name, string description, string instructions, string? providerId = null)
    {
        Validate(name, instructions, null);
        var now = SqliteUtil.NowMs();
        var normalizedProvider = string.IsNullOrWhiteSpace(providerId) ? null : providerId.Trim();
        var record = new AgentTemplate(
            Guid.NewGuid().ToString("N"),
            name.Trim(),
            description.Trim(),
            instructions.Trim(),
            normalizedProvider,
            now,
            now);

        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO agent_templates (id, name, description, instructions, provider_id, created_at, updated_at)
            VALUES ($id, $name, $description, $instructions, $prov, $created, $updated)
            """;
        command.Parameters.AddWithValue("$id", record.Id);
        command.Parameters.AddWithValue("$name", record.Name);
        command.Parameters.AddWithValue("$description", record.Description);
        command.Parameters.AddWithValue("$instructions", record.Instructions);
        command.Parameters.AddWithValue("$prov", (object?)record.ProviderId ?? DBNull.Value);
        command.Parameters.AddWithValue("$created", record.CreatedAt);
        command.Parameters.AddWithValue("$updated", record.UpdatedAt);
        command.ExecuteNonQuery();
        return record;
    }

    public void Update(AgentTemplate record)
    {
        Validate(record.Name, record.Instructions, record.Id);
        var normalizedProvider = string.IsNullOrWhiteSpace(record.ProviderId) ? null : record.ProviderId.Trim();
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE agent_templates
            SET name = $name, description = $description, instructions = $instructions,
                provider_id = $prov, updated_at = $updated
            WHERE id = $id
            """;
        command.Parameters.AddWithValue("$name", record.Name.Trim());
        command.Parameters.AddWithValue("$description", record.Description.Trim());
        command.Parameters.AddWithValue("$instructions", record.Instructions.Trim());
        command.Parameters.AddWithValue("$prov", (object?)normalizedProvider ?? DBNull.Value);
        command.Parameters.AddWithValue("$updated", SqliteUtil.NowMs());
        command.Parameters.AddWithValue("$id", record.Id);
        command.ExecuteNonQuery();
    }

    public void Delete(string id)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM agent_templates WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    private void Validate(string name, string instructions, string? excludingId)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("模板名称不能为空。");
        }

        if (string.IsNullOrWhiteSpace(instructions))
        {
            throw new ArgumentException("模板指令不能为空。");
        }

        using var connection = db.Open();
        using var command = connection.CreateCommand();
        if (excludingId is null)
        {
            command.CommandText = "SELECT 1 FROM agent_templates WHERE name = $name COLLATE NOCASE LIMIT 1";
        }
        else
        {
            command.CommandText = "SELECT 1 FROM agent_templates WHERE name = $name COLLATE NOCASE AND id <> $id LIMIT 1";
            command.Parameters.AddWithValue("$id", excludingId);
        }

        command.Parameters.AddWithValue("$name", name.Trim());
        if (command.ExecuteScalar() is not null)
        {
            throw new InvalidOperationException("已存在同名的子代理模板。");
        }
    }

    private static AgentTemplate Map(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetString(1),
        reader.GetString(2),
        reader.GetString(3),
        reader.IsDBNull(4) ? null : reader.GetString(4),
        reader.GetInt64(5),
        reader.GetInt64(6));
}
