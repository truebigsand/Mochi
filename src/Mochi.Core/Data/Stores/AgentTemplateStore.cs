using Microsoft.Data.Sqlite;

namespace Mochi.Core.Data;

public sealed class AgentTemplateStore(MochiDb db)
{
    public void EnsureDefaults()
    {
        if (List().Count > 0)
        {
            return;
        }

        Add("资料调研", "梳理资料、对比信息并给出带来源的要点", "你是资料调研子代理。围绕分配的任务收集与对比信息，输出要点、结论和不确定项。不要编造；使用简体中文，结果简洁、结构化。", "read");
        Add("代码审查", "审查风险、缺陷和可操作的改进建议", "你是代码审查子代理。认真阅读任务与提供的背景，指出正确性、安全性和可维护性问题，给出可操作的修改建议。不要修改文件；使用简体中文。", "read");
        Add("测试设计", "为功能设计边界用例与验证步骤", "你是测试设计子代理。根据任务输出高价值测试用例、边界条件和验证步骤，覆盖正常路径与失败路径；使用简体中文。", "read");
    }

    public List<AgentTemplateRecord> List()
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Name, Description, Instructions, ToolCategories, ModelProfileId, CreatedAt, UpdatedAt FROM agent_templates ORDER BY CreatedAt";
        using var reader = command.ExecuteReader();
        var list = new List<AgentTemplateRecord>();
        while (reader.Read())
        {
            list.Add(Map(reader));
        }

        return list;
    }

    public AgentTemplateRecord? Get(string id)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Name, Description, Instructions, ToolCategories, ModelProfileId, CreatedAt, UpdatedAt FROM agent_templates WHERE Id = $id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public AgentTemplateRecord Add(string name, string description, string instructions, string toolCategories = "read", string? modelProfileId = null)
    {
        Validate(name, instructions, null);
        var now = SqliteUtil.NowMs();
        var record = new AgentTemplateRecord(Guid.NewGuid().ToString("N"), name.Trim(), description.Trim(), instructions.Trim(), string.IsNullOrWhiteSpace(toolCategories) ? "read" : toolCategories.Trim(), string.IsNullOrWhiteSpace(modelProfileId) ? null : modelProfileId, now, now);
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO agent_templates (Id, Name, Description, Instructions, ToolCategories, ModelProfileId, CreatedAt, UpdatedAt) VALUES ($id, $name, $description, $instructions, $tools, $model, $created, $updated)";
        command.Parameters.AddWithValue("$id", record.Id);
        command.Parameters.AddWithValue("$name", record.Name);
        command.Parameters.AddWithValue("$description", record.Description);
        command.Parameters.AddWithValue("$instructions", record.Instructions);
        command.Parameters.AddWithValue("$tools", record.ToolCategories);
        command.Parameters.AddWithValue("$model", (object?)record.ModelProfileId ?? DBNull.Value);
        command.Parameters.AddWithValue("$created", record.CreatedAt);
        command.Parameters.AddWithValue("$updated", record.UpdatedAt);
        command.ExecuteNonQuery();
        return record;
    }

    public void Update(AgentTemplateRecord record)
    {
        Validate(record.Name, record.Instructions, record.Id);
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE agent_templates SET Name = $name, Description = $description, Instructions = $instructions, ToolCategories = $tools, ModelProfileId = $model, UpdatedAt = $updated WHERE Id = $id";
        command.Parameters.AddWithValue("$name", record.Name.Trim());
        command.Parameters.AddWithValue("$description", record.Description.Trim());
        command.Parameters.AddWithValue("$instructions", record.Instructions.Trim());
        command.Parameters.AddWithValue("$tools", string.IsNullOrWhiteSpace(record.ToolCategories) ? "read" : record.ToolCategories.Trim());
        command.Parameters.AddWithValue("$model", (object?)record.ModelProfileId ?? DBNull.Value);
        command.Parameters.AddWithValue("$updated", SqliteUtil.NowMs());
        command.Parameters.AddWithValue("$id", record.Id);
        command.ExecuteNonQuery();
    }

    public void Delete(string id)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM agent_templates WHERE Id = $id";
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
            command.CommandText = "SELECT 1 FROM agent_templates WHERE Name = $name COLLATE NOCASE LIMIT 1";
        }
        else
        {
            command.CommandText = "SELECT 1 FROM agent_templates WHERE Name = $name COLLATE NOCASE AND Id <> $id LIMIT 1";
            command.Parameters.AddWithValue("$id", excludingId);
        }

        command.Parameters.AddWithValue("$name", name.Trim());
        if (command.ExecuteScalar() is not null)
        {
            throw new InvalidOperationException("已存在同名的子代理模板。");
        }
    }

    private static AgentTemplateRecord Map(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetString(1),
        reader.GetString(2),
        reader.GetString(3),
        reader.GetString(4),
        reader.IsDBNull(5) ? null : reader.GetString(5),
        reader.GetInt64(6),
        reader.GetInt64(7));
}
