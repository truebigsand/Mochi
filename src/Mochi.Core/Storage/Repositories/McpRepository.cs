using System.Text.Json;
using Microsoft.Data.Sqlite;
using Mochi.Core.Domain;
using Mochi.Core.Security;

namespace Mochi.Core.Storage.Repositories;

public sealed class McpRepository(Database db, SecretBox secrets)
{
    public List<McpServerRecord> List()
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, name, transport, command, args_json, url, headers_enc, env_enc, auto_allow_json, enabled, created_at
            FROM mcp_servers ORDER BY name ASC
            """;
        using var reader = command.ExecuteReader();
        var list = new List<McpServerRecord>();
        while (reader.Read())
        {
            list.Add(Map(reader));
        }

        return list;
    }

    public McpServerRecord? Get(string id)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, name, transport, command, args_json, url, headers_enc, env_enc, auto_allow_json, enabled, created_at
            FROM mcp_servers WHERE id = $id
            """;
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public McpServerRecord Add(
        string name,
        string transport,
        string? command,
        IEnumerable<string>? args,
        string? url,
        IReadOnlyDictionary<string, string>? headers,
        IReadOnlyDictionary<string, string>? env,
        bool enabled,
        IEnumerable<string>? autoAllowTools)
    {
        var normalizedTransport = Validate(name, transport, command, url);
        var trimmedName = name.Trim();
        using var connection = db.Open();
        EnsureUniqueName(connection, trimmedName, null);

        var record = new McpServerRecord(
            Guid.NewGuid().ToString("N"),
            trimmedName,
            normalizedTransport,
            normalizedTransport == "stdio" ? SqliteUtil.NormalizeOptional(command) : null,
            normalizedTransport == "stdio" ? SerializeList(args) : "[]",
            normalizedTransport == "http" ? SqliteUtil.NormalizeOptional(url) : null,
            normalizedTransport == "http" ? ProtectDictionary(headers) : null,
            normalizedTransport == "stdio" ? ProtectDictionary(env) : null,
            SerializeList(autoAllowTools),
            enabled,
            SqliteUtil.NowMs());

        using var insert = connection.CreateCommand();
        insert.CommandText = """
            INSERT INTO mcp_servers (id, name, transport, command, args_json, url, headers_enc, env_enc, auto_allow_json, enabled, created_at)
            VALUES ($id, $name, $transport, $command, $args, $url, $headers, $env, $auto, $enabled, $created)
            """;
        Bind(insert, record);
        insert.ExecuteNonQuery();
        return record;
    }

    public void Update(
        string id,
        string name,
        string transport,
        string? command,
        IEnumerable<string>? args,
        string? url,
        IReadOnlyDictionary<string, string>? headers,
        IReadOnlyDictionary<string, string>? env,
        bool enabled,
        IEnumerable<string>? autoAllowTools)
    {
        var normalizedTransport = Validate(name, transport, command, url);
        var trimmedName = name.Trim();
        using var connection = db.Open();
        EnsureUniqueName(connection, trimmedName, id);

        var record = new McpServerRecord(
            id,
            trimmedName,
            normalizedTransport,
            normalizedTransport == "stdio" ? SqliteUtil.NormalizeOptional(command) : null,
            normalizedTransport == "stdio" ? SerializeList(args) : "[]",
            normalizedTransport == "http" ? SqliteUtil.NormalizeOptional(url) : null,
            normalizedTransport == "http" ? ProtectDictionary(headers) : null,
            normalizedTransport == "stdio" ? ProtectDictionary(env) : null,
            SerializeList(autoAllowTools),
            enabled,
            0);

        using var update = connection.CreateCommand();
        update.CommandText = """
            UPDATE mcp_servers
            SET name = $name, transport = $transport, command = $command, args_json = $args,
                url = $url, headers_enc = $headers, env_enc = $env, auto_allow_json = $auto, enabled = $enabled
            WHERE id = $id
            """;
        Bind(update, record);
        if (update.ExecuteNonQuery() == 0)
        {
            throw new InvalidOperationException("MCP 服务不存在。");
        }
    }

    public void SetEnabled(string id, bool enabled)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE mcp_servers SET enabled = $enabled WHERE id = $id";
        command.Parameters.AddWithValue("$enabled", enabled ? 1 : 0);
        command.Parameters.AddWithValue("$id", id);
        if (command.ExecuteNonQuery() == 0)
        {
            throw new InvalidOperationException("MCP 服务不存在。");
        }
    }

    public void Delete(string id)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM mcp_servers WHERE id = $id";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    public McpConnectionConfig Resolve(McpServerRecord record)
    {
        var warnings = new List<string>();
        var headers = UnprotectDictionary(record.HeadersProtectedJson, "请求头", warnings);
        var env = UnprotectDictionary(record.EnvProtectedJson, "环境变量", warnings);

        return new McpConnectionConfig(
            record.Id,
            record.Name,
            record.Transport,
            record.Command,
            DeserializeList(record.ArgsJson, "启动参数", warnings),
            record.Url,
            headers,
            env,
            record.Enabled,
            DeserializeList(record.AutoAllowToolsJson, "自动允许工具", warnings),
            warnings.Count == 0 ? null : warnings);
    }

    public List<McpServerRecord> ImportMany(IEnumerable<McpImportEntry> entries)
    {
        var entryList = entries.ToList();
        return SqliteExecutor.InTransaction(db, (connection, transaction) =>
        {
            var added = new List<McpServerRecord>(entryList.Count);
            foreach (var entry in entryList)
            {
                var normalizedTransport = Validate(entry.Name, entry.Transport, entry.Command, entry.Url);
                var trimmedName = entry.Name.Trim();
                EnsureUniqueName(connection, transaction, trimmedName, null);

                var record = new McpServerRecord(
                    Guid.NewGuid().ToString("N"),
                    trimmedName,
                    normalizedTransport,
                    normalizedTransport == "stdio" ? SqliteUtil.NormalizeOptional(entry.Command) : null,
                    normalizedTransport == "stdio" ? SerializeList(entry.Args) : "[]",
                    normalizedTransport == "http" ? SqliteUtil.NormalizeOptional(entry.Url) : null,
                    normalizedTransport == "http" ? ProtectDictionary(entry.Headers) : null,
                    normalizedTransport == "stdio" ? ProtectDictionary(entry.Env) : null,
                    SerializeList(entry.AutoAllowTools),
                    entry.Enabled,
                    SqliteUtil.NowMs());

                using var insert = connection.CreateCommand();
                insert.Transaction = transaction;
                insert.CommandText = """
                    INSERT INTO mcp_servers (id, name, transport, command, args_json, url, headers_enc, env_enc, auto_allow_json, enabled, created_at)
                    VALUES ($id, $name, $transport, $command, $args, $url, $headers, $env, $auto, $enabled, $created)
                    """;
                Bind(insert, record);
                insert.ExecuteNonQuery();
                added.Add(record);
            }

            return added;
        });
    }

    private string? ProtectDictionary(IReadOnlyDictionary<string, string>? values)
    {
        if (values is null || values.Count == 0)
        {
            return null;
        }

        var cleaned = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in values)
        {
            if (string.IsNullOrWhiteSpace(pair.Key))
            {
                continue;
            }

            var key = pair.Key.Trim();
            if (!cleaned.TryAdd(key, pair.Value))
            {
                throw new ArgumentException($"存在重复键：{key}（不区分大小写）。");
            }
        }

        if (cleaned.Count == 0)
        {
            return null;
        }

        var json = JsonSerializer.Serialize(cleaned, JsonDefaults.Options);
        return secrets.Protect(json);
    }

    private Dictionary<string, string> UnprotectDictionary(string? protectedJson, string label, List<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(protectedJson))
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        if (!secrets.TryUnprotect(protectedJson, out var json, out var error))
        {
            warnings.Add($"{label}解密失败：{error}");
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(json, JsonDefaults.Options);
            if (parsed is null)
            {
                return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }

            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (k, v) in parsed)
            {
                if (!map.TryAdd(k.Trim(), v))
                {
                    warnings.Add($"{label}包含重复键：{k.Trim()}。");
                }
            }

            return map;
        }
        catch (JsonException)
        {
            warnings.Add($"{label}格式损坏，请重新保存。");
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static string Validate(string name, string transport, string? command, string? url)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("MCP 服务名称不能为空。");
        }

        var normalized = transport.Trim().ToLowerInvariant();
        switch (normalized)
        {
            case "stdio":
                if (string.IsNullOrWhiteSpace(command))
                {
                    throw new ArgumentException("stdio 传输必须填写启动命令。");
                }

                return "stdio";

            case "http":
                if (!NetworkGuard.IsHttpOrHttps(url, out _))
                {
                    throw new ArgumentException("HTTP 传输必须填写有效的 http:// 或 https:// 地址。");
                }

                return "http";

            default:
                throw new ArgumentException($"不支持的传输方式：{transport}。");
        }
    }

    private static void EnsureUniqueName(SqliteConnection connection, SqliteTransaction? transaction, string trimmedName, string? excludingId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        if (excludingId is null)
        {
            command.CommandText = "SELECT 1 FROM mcp_servers WHERE name = $name COLLATE NOCASE LIMIT 1";
        }
        else
        {
            command.CommandText = "SELECT 1 FROM mcp_servers WHERE name = $name COLLATE NOCASE AND id <> $id LIMIT 1";
            command.Parameters.AddWithValue("$id", excludingId);
        }

        command.Parameters.AddWithValue("$name", trimmedName);
        if (command.ExecuteScalar() is not null)
        {
            throw new InvalidOperationException("已存在同名的 MCP 服务。");
        }
    }

    private static void EnsureUniqueName(SqliteConnection connection, string trimmedName, string? excludingId)
        => EnsureUniqueName(connection, null, trimmedName, excludingId);

    private static string SerializeList(IEnumerable<string>? items)
    {
        var list = items?.Where(item => !string.IsNullOrWhiteSpace(item)).Select(item => item.Trim()).ToList() ?? [];
        return JsonSerializer.Serialize(list, JsonDefaults.Options);
    }

    private static List<string> DeserializeList(string? json, string label, List<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(json, JsonDefaults.Options) ?? [];
        }
        catch (JsonException)
        {
            warnings.Add($"{label}格式损坏，请重新保存。");
            return [];
        }
    }

    private static void Bind(SqliteCommand command, McpServerRecord record)
    {
        command.Parameters.AddWithValue("$id", record.Id);
        command.Parameters.AddWithValue("$name", record.Name);
        command.Parameters.AddWithValue("$transport", record.Transport);
        command.Parameters.AddWithValue("$command", (object?)record.Command ?? DBNull.Value);
        command.Parameters.AddWithValue("$args", (object?)record.ArgsJson ?? DBNull.Value);
        command.Parameters.AddWithValue("$url", (object?)record.Url ?? DBNull.Value);
        command.Parameters.AddWithValue("$headers", (object?)record.HeadersProtectedJson ?? DBNull.Value);
        command.Parameters.AddWithValue("$env", (object?)record.EnvProtectedJson ?? DBNull.Value);
        command.Parameters.AddWithValue("$auto", (object?)record.AutoAllowToolsJson ?? DBNull.Value);
        command.Parameters.AddWithValue("$enabled", record.Enabled ? 1 : 0);
        command.Parameters.AddWithValue("$created", record.CreatedAt);
    }

    private static McpServerRecord Map(SqliteDataReader reader) => new(
        reader.GetString(0),
        reader.GetString(1),
        reader.GetString(2),
        reader.IsDBNull(3) ? null : reader.GetString(3),
        reader.IsDBNull(4) ? null : reader.GetString(4),
        reader.IsDBNull(5) ? null : reader.GetString(5),
        reader.IsDBNull(6) ? null : reader.GetString(6),
        reader.IsDBNull(7) ? null : reader.GetString(7),
        reader.IsDBNull(8) ? null : reader.GetString(8),
        reader.GetInt64(9) != 0,
        reader.GetInt64(10));
}
