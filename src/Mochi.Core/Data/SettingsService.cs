using System.Text.Json;

namespace Mochi.Core.Data;

public sealed class SettingsService(MochiDb db, string dataRoot)
{
    public string DataRoot { get; } = dataRoot;

    public T Get<T>(string key, T fallback)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT ValueJson FROM settings WHERE Key = $key";
        command.Parameters.AddWithValue("$key", key);
        var value = command.ExecuteScalar();
        if (value is not string json)
        {
            return fallback;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(json, JsonDefaults.Options) ?? fallback;
        }
        catch (JsonException)
        {
            return fallback;
        }
    }

    public void Set<T>(string key, T value)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO settings (Key, ValueJson) VALUES ($key, $value) ON CONFLICT(Key) DO UPDATE SET ValueJson = excluded.ValueJson";
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$value", JsonSerializer.Serialize(value, JsonDefaults.Options));
        command.ExecuteNonQuery();
    }

    public void Remove(string key)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM settings WHERE Key = $key";
        command.Parameters.AddWithValue("$key", key);
        command.ExecuteNonQuery();
    }

    public string? GetDefaultModelProfileId() => Get<string?>("defaultModelProfileId", null);

    public void SetDefaultModelProfileId(string? id)
    {
        if (string.IsNullOrEmpty(id))
        {
            Remove("defaultModelProfileId");
        }
        else
        {
            Set("defaultModelProfileId", id);
        }
    }

    public string GetDefaultWorkingDirectory()
    {
        var configured = Get<string?>("defaultWorkingDirectory", null);
        return string.IsNullOrWhiteSpace(configured) ? MochiPaths.DefaultWorkingDirectory : configured;
    }

    public void SetDefaultWorkingDirectory(string path) => Set("defaultWorkingDirectory", path);
}
