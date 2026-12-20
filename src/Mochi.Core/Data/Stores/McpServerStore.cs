using System.Text.Json;
using Mochi.Core.Security;
using Microsoft.Data.Sqlite;

namespace Mochi.Core.Data;

public sealed record McpConnectionConfig(
    string Id,
    string Name,
    string Transport,
    string? Command,
    IReadOnlyList<string> Args,
    string? Url,
    IReadOnlyDictionary<string, string> Headers,
    IReadOnlyDictionary<string, string> Env,
    bool Enabled,
    IReadOnlyList<string> AutoAllowTools,
    IReadOnlyList<string>? Warnings = null);

public sealed record McpImportEntry(
    string Name,
    string Transport,
    string? Command,
    List<string> Args,
    string? Url,
    Dictionary<string, string> Headers,
    Dictionary<string, string> Env,
    bool Enabled,
    List<string> AutoAllowTools);

public sealed class McpServerStore(MochiDb db)
{
    public List<McpServerRecord> List()
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Id, Name, Transport, Command, ArgsJson, Url, HeadersProtectedJson, EnvProtectedJson, Enabled, AutoAllowToolsJson, CreatedAt FROM mcp_servers ORDER BY Name";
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
        command.CommandText = "SELECT Id, Name, Transport, Command, ArgsJson, Url, HeadersProtectedJson, EnvProtectedJson, Enabled, AutoAllowToolsJson, CreatedAt FROM mcp_servers WHERE Id = $id";
        command.Parameters.AddWithValue("$id", id);
        using var reader = command.ExecuteReader();
        return reader.Read() ? Map(reader) : null;
    }

    public McpServerRecord Add(string name, string transport, string? command, IEnumerable<string>? args, string? url, IReadOnlyDictionary<string, string>? headers, IReadOnlyDictionary<string, string>? env, bool enabled, IEnumerable<string>? autoAllowTools)
    {
        var normalizedTransport = Validate(name, transport, command, url);
        var trimmedName = name.Trim();
        using var connection = db.Open();
        EnsureUniqueName(connection, trimmedName, null);
        var now = SqliteUtil.NowMs();
        var record = new McpServerRecord(
            Guid.NewGuid().ToString("N"),
            trimmedName,
            normalizedTransport,
            normalizedTransport == "stdio" ? NormalizeOptional(command) : null,
            normalizedTransport == "stdio" ? SerializeList(args) : "[]",
            normalizedTransport == "http" ? NormalizeOptional(url) : null,
            normalizedTransport == "http" ? ProtectDictionary(headers) : null,
            normalizedTransport == "stdio" ? ProtectDictionary(env) : null,
            enabled,
            SerializeList(autoAllowTools),
            now);
        using var insert = connection.CreateCommand();
        insert.CommandText = "INSERT INTO mcp_servers (Id, Name, Transport, Command, ArgsJson, Url, HeadersProtectedJson, EnvProtectedJson, Enabled, AutoAllowToolsJson, CreatedAt) VALUES ($id, $name, $transport, $command, $args, $url, $headers, $env, $enabled, $auto, $created)";
        Bind(insert, record);
        insert.ExecuteNonQuery();
        return record;
    }

    public void Update(string id, string name, string transport, string? command, IEnumerable<string>? args, string? url, IReadOnlyDictionary<string, string>? headers, IReadOnlyDictionary<string, string>? env, bool enabled, IEnumerable<string>? autoAllowTools)
    {
        var normalizedTransport = Validate(name, transport, command, url);
        var trimmedName = name.Trim();
        using var connection = db.Open();
        EnsureUniqueName(connection, trimmedName, id);
        var record = new McpServerRecord(
            id,
            trimmedName,
            normalizedTransport,
            normalizedTransport == "stdio" ? NormalizeOptional(command) : null,
            normalizedTransport == "stdio" ? SerializeList(args) : "[]",
            normalizedTransport == "http" ? NormalizeOptional(url) : null,
            normalizedTransport == "http" ? ProtectDictionary(headers) : null,
            normalizedTransport == "stdio" ? ProtectDictionary(env) : null,
            enabled,
            SerializeList(autoAllowTools),
            0);
        using var update = connection.CreateCommand();
        update.CommandText = "UPDATE mcp_servers SET Name = $name, Transport = $transport, Command = $command, ArgsJson = $args, Url = $url, HeadersProtectedJson = $headers, EnvProtectedJson = $env, Enabled = $enabled, AutoAllowToolsJson = $auto WHERE Id = $id";
        Bind(update, record);
        if (update.ExecuteNonQuery() == 0)
        {
            throw new InvalidOperationException("MCP 服务不存在。");
        }
    }

    public void Delete(string id)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM mcp_servers WHERE Id = $id";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    public McpConnectionConfig Resolve(McpServerRecord record)
    {
        var warnings = new List<string>();
        var headers = DecodeDictionary(record.HeadersProtectedJson, "请求头", warnings);
        var env = DecodeDictionary(record.EnvProtectedJson, "环境变量", warnings);
        return new McpConnectionConfig(
            record.Id,
            record.Name,
            record.Transport,
            record.Command,
            DecodeList(record.ArgsJson),
            record.Url,
            headers,
            env,
            record.Enabled,
            DecodeList(record.AutoAllowToolsJson),
            warnings);
    }

    public static string SerializeList(IEnumerable<string>? values)
        => JsonSerializer.Serialize(values?.Where(value => !string.IsNullOrWhiteSpace(value)).Select(value => value.Trim()).ToList() ?? [], JsonDefaults.Options);

    private static void EnsureUniqueName(SqliteConnection connection, string trimmedName, string? excludingId)
    {
        using var check = connection.CreateCommand();
        if (excludingId is null)
        {
            check.CommandText = "SELECT 1 FROM mcp_servers WHERE Name = $name COLLATE NOCASE LIMIT 1";
        }
        else
        {
            check.CommandText = "SELECT 1 FROM mcp_servers WHERE Name = $name COLLATE NOCASE AND Id <> $id LIMIT 1";
            check.Parameters.AddWithValue("$id", excludingId);
        }

        check.Parameters.AddWithValue("$name", trimmedName);
        if (check.ExecuteScalar() is not null)
        {
            throw new InvalidOperationException($"已存在同名的 MCP 服务：{trimmedName}");
        }
    }

    private static string? NormalizeOptional(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? ProtectDictionary(IReadOnlyDictionary<string, string>? values)
    {
        if (values is null || values.Count == 0)
        {
            return null;
        }

        return SecretProtector.Protect(JsonSerializer.Serialize(values, JsonDefaults.Options));
    }

    private static List<string> DecodeList(string? json)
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
            return [];
        }
    }

    private static Dictionary<string, string> DecodeDictionary(string? protectedJson, string fieldLabel, List<string> warnings)
    {
        if (string.IsNullOrWhiteSpace(protectedJson))
        {
            return new Dictionary<string, string>();
        }

        if (!SecretProtector.TryUnprotect(protectedJson, out var json, out var error))
        {
            warnings.Add($"{fieldLabel}{error}");
            return new Dictionary<string, string>();
        }

        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json, JsonDefaults.Options) ?? new Dictionary<string, string>();
        }
        catch (JsonException)
        {
            warnings.Add($"{fieldLabel}格式损坏，请重新填写并保存。");
            return new Dictionary<string, string>();
        }
    }

    private static string Validate(string name, string transport, string? command, string? url)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("MCP 服务名称不能为空。");
        }

        var normalized = NormalizeTransport(transport);
        if (normalized == "stdio" && string.IsNullOrWhiteSpace(command))
        {
            throw new ArgumentException("stdio 类型需要填写命令。");
        }

        if (normalized == "http")
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                throw new ArgumentException("HTTP 类型需要填写 URL。");
            }

            if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            {
                throw new ArgumentException("MCP 服务 URL 必须是有效的 http 或 https 地址。");
            }
        }

        return normalized;
    }

    private static string NormalizeTransport(string transport)
    {
        var normalized = transport.Trim().ToLowerInvariant();
        if (normalized is "stdio")
        {
            return "stdio";
        }

        if (normalized is "http" or "streamablehttp" or "streamable-http" or "streamable_http")
        {
            return "http";
        }

        throw new ArgumentException("MCP 传输方式只支持 stdio 或 http。");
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
        command.Parameters.AddWithValue("$enabled", record.Enabled ? 1 : 0);
        command.Parameters.AddWithValue("$auto", (object?)record.AutoAllowToolsJson ?? DBNull.Value);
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
        reader.GetInt64(8) != 0,
        reader.IsDBNull(9) ? null : reader.GetString(9),
        reader.GetInt64(10));
}
