namespace Mochi.Core.Data;

public sealed class ToolPolicyStore(MochiDb db)
{
    public ToolPolicyKind? GetOverride(string toolName)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Policy FROM tool_policies WHERE ToolName = $name";
        command.Parameters.AddWithValue("$name", toolName);
        var value = command.ExecuteScalar();
        return value is string policy ? Enum.Parse<ToolPolicyKind>(policy) : null;
    }

    public void SetOverride(string toolName, ToolPolicyKind? policy)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        if (policy is null)
        {
            command.CommandText = "DELETE FROM tool_policies WHERE ToolName = $name";
            command.Parameters.AddWithValue("$name", toolName);
        }
        else
        {
            command.CommandText = "INSERT INTO tool_policies (ToolName, Policy, UpdatedAt) VALUES ($name, $policy, $updated) ON CONFLICT(ToolName) DO UPDATE SET Policy = excluded.Policy, UpdatedAt = excluded.UpdatedAt";
            command.Parameters.AddWithValue("$name", toolName);
            command.Parameters.AddWithValue("$policy", policy.Value.ToString());
            command.Parameters.AddWithValue("$updated", SessionStore.NowMs());
        }

        command.ExecuteNonQuery();
    }

    public Dictionary<string, ToolPolicyKind> ListOverrides()
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT ToolName, Policy FROM tool_policies";
        using var reader = command.ExecuteReader();
        var result = new Dictionary<string, ToolPolicyKind>();
        while (reader.Read())
        {
            result[reader.GetString(0)] = Enum.Parse<ToolPolicyKind>(reader.GetString(1));
        }

        return result;
    }
}
