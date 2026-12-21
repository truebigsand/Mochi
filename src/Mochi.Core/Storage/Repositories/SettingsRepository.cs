using System.Text.Json;
using Mochi.Core.Domain;
using Mochi.Core.Security;

namespace Mochi.Core.Storage.Repositories;

public sealed class SettingsRepository(Database db, string dataRoot)
{
    private readonly object _whitelistLock = new();

    public T Get<T>(string key, T fallback)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT value_json FROM settings WHERE key = $key";
        command.Parameters.AddWithValue("$key", key);
        var raw = command.ExecuteScalar();
        if (raw is not string json)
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
        command.CommandText = "INSERT INTO settings (key, value_json) VALUES ($key, $val) ON CONFLICT(key) DO UPDATE SET value_json = excluded.value_json";
        command.Parameters.AddWithValue("$key", key);
        command.Parameters.AddWithValue("$val", JsonSerializer.Serialize(value, JsonDefaults.Options));
        command.ExecuteNonQuery();
    }

    public void Remove(string key)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM settings WHERE key = $key";
        command.Parameters.AddWithValue("$key", key);
        command.ExecuteNonQuery();
    }

    public ThemePalette GetThemePalette()
        => SqliteUtil.ParseEnum(Get<string?>(SettingKeys.ThemePalette, null), ThemePalette.Neutral);

    public void SetThemePalette(ThemePalette palette) => Set(SettingKeys.ThemePalette, palette.ToString());

    public ThemeMode GetThemeMode()
        => SqliteUtil.ParseEnum(Get<string?>(SettingKeys.ThemeMode, null), ThemeMode.System);

    public void SetThemeMode(ThemeMode mode) => Set(SettingKeys.ThemeMode, mode.ToString());

    public string GetDefaultWorkingDirectory()
    {
        var configured = Get<string?>(SettingKeys.DefaultWorkingDirectory, null);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            try
            {
                return Path.GetFullPath(configured);
            }
            catch (Exception)
            {
            }
        }

        return AppPaths.DefaultWorkingDirectory;
    }

    public void SetDefaultWorkingDirectory(string path)
    {
        var normalized = ValidateDirectory(path, "默认工作目录");
        Set(SettingKeys.DefaultWorkingDirectory, normalized);
    }

    public List<string> GetWhitelistDirectories()
    {
        lock (_whitelistLock)
        {
            return Get(SettingKeys.WhitelistDirectories, new List<string>());
        }
    }

    public bool AddWhitelistDirectory(string path)
    {
        var normalized = ValidateDirectory(path, "白名单");

        lock (_whitelistLock)
        {
            var list = Get(SettingKeys.WhitelistDirectories, new List<string>());
            if (list.Any(existing => string.Equals(existing, normalized, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }

            list.Add(normalized);
            Set(SettingKeys.WhitelistDirectories, list);
            return true;
        }
    }

    public void RemoveWhitelistDirectory(string path)
    {
        var target = TryNormalizeForRemoval(path);
        lock (_whitelistLock)
        {
            var list = Get(SettingKeys.WhitelistDirectories, new List<string>());
            list.RemoveAll(existing => string.Equals(TryNormalizeForRemoval(existing), target, StringComparison.OrdinalIgnoreCase));
            Set(SettingKeys.WhitelistDirectories, list);
        }
    }

    private string ValidateDirectory(string path, string purpose)
    {
        var normalized = PathGuard.Normalize(path);
        var normalizedDataRoot = PathGuard.Normalize(dataRoot);
        if (PathGuard.IsDiskRoot(normalized)
            || PathGuard.IsWithin(normalized, normalizedDataRoot)
            || PathGuard.IsWithin(normalizedDataRoot, normalized))
        {
            throw new InvalidOperationException($"不允许将磁盘根目录、应用数据目录或其上级/子目录设为{purpose}。");
        }

        return normalized;
    }

    private static string TryNormalizeForRemoval(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "";
        }

        try
        {
            return Path.TrimEndingDirectorySeparator(PathGuard.Normalize(path));
        }
        catch (Exception)
        {
            try
            {
                return Path.TrimEndingDirectorySeparator(Path.GetFullPath(Environment.ExpandEnvironmentVariables(path.Trim())));
            }
            catch (Exception)
            {
                return Path.TrimEndingDirectorySeparator(path.Trim());
            }
        }
    }

    public SearchConfig GetSearchConfig() => Get(SettingKeys.SearchConfig, new SearchConfig());

    public void SetSearchConfig(SearchConfig config) => Set(SettingKeys.SearchConfig, config);
}
