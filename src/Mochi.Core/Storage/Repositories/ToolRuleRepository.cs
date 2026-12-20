using Mochi.Core.Domain;

namespace Mochi.Core.Storage.Repositories;

public sealed class ToolRuleRepository(Database db)
{
    public ToolPolicy? GetOverride(string toolName)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT policy FROM tool_rules WHERE tool_name = $name";
        command.Parameters.AddWithValue("$name", toolName);
        return command.ExecuteScalar() is string raw && Enum.TryParse<ToolPolicy>(raw, ignoreCase: true, out var policy)
            ? policy
            : null;
    }

    public void SetOverride(string toolName, ToolPolicy? policy)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        if (policy is null)
        {
            command.CommandText = "DELETE FROM tool_rules WHERE tool_name = $name";
            command.Parameters.AddWithValue("$name", toolName);
        }
        else
        {
            command.CommandText = """
                INSERT INTO tool_rules (tool_name, policy, updated_at)
                VALUES ($name, $policy, $updated)
                ON CONFLICT(tool_name) DO UPDATE SET policy = excluded.policy, updated_at = excluded.updated_at
                """;
            command.Parameters.AddWithValue("$name", toolName);
            command.Parameters.AddWithValue("$policy", policy.Value.ToString());
            command.Parameters.AddWithValue("$updated", SqliteUtil.NowMs());
        }

        command.ExecuteNonQuery();
    }

    public int ClearAll()
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM tool_rules";
        return command.ExecuteNonQuery();
    }

    public Dictionary<string, ToolPolicy> List()
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT tool_name, policy FROM tool_rules";
        using var reader = command.ExecuteReader();
        var map = new Dictionary<string, ToolPolicy>(StringComparer.Ordinal);
        while (reader.Read())
        {
            if (Enum.TryParse<ToolPolicy>(reader.GetString(1), ignoreCase: true, out var policy))
            {
                map[reader.GetString(0)] = policy;
            }
        }

        return map;
    }
}
