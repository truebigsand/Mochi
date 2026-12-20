using System.Text.Json;

namespace Mochi.Core.Data;

public sealed class SettingsService(MochiDb db, string dataRoot)
{
    private readonly object _whitelistLock = new();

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

    public string? GetDefaultModelProfileId() => Get<string?>(SettingKeys.DefaultModelProfileId, null);

    public void SetDefaultModelProfileId(string? id)
    {
        if (string.IsNullOrEmpty(id))
        {
            Remove(SettingKeys.DefaultModelProfileId);
        }
        else
        {
            Set(SettingKeys.DefaultModelProfileId, id);
        }
    }

    public string GetDefaultWorkingDirectory()
    {
        var configured = Get<string?>(SettingKeys.DefaultWorkingDirectory, null);
        return string.IsNullOrWhiteSpace(configured) ? MochiPaths.DefaultWorkingDirectory : configured;
    }

    public void SetDefaultWorkingDirectory(string path) => Set(SettingKeys.DefaultWorkingDirectory, path);

    public SearchConfig GetSearchConfig() => Get(SettingKeys.SearchConfig, new SearchConfig());

    public void SetSearchConfig(SearchConfig config) => Set(SettingKeys.SearchConfig, config);

    public List<string> GetWhitelistDirectories() => Get<List<string>>(SettingKeys.WhitelistDirectories, []);

    public void SetWhitelistDirectories(IEnumerable<string> directories)
    {
        lock (_whitelistLock)
        {
            Set(SettingKeys.WhitelistDirectories, directories.Where(path => !string.IsNullOrWhiteSpace(path)).Select(path => Path.GetFullPath(path)).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
        }
    }

    public bool AddWhitelistDirectory(string path)
    {
        var full = Path.GetFullPath(path);
        lock (_whitelistLock)
        {
            var directories = GetWhitelistDirectories();
            if (directories.Any(existing => string.Equals(existing, full, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }

            directories.Add(full);
            Set(SettingKeys.WhitelistDirectories, directories.Select(p => Path.GetFullPath(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
            return true;
        }
    }

    public void RemoveWhitelistDirectory(string path)
    {
        lock (_whitelistLock)
        {
            var directories = GetWhitelistDirectories().Where(existing => !string.Equals(existing, path, StringComparison.OrdinalIgnoreCase)).ToList();
            Set(SettingKeys.WhitelistDirectories, directories);
        }
    }
}
