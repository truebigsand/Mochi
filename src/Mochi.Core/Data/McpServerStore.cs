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
    IReadOnlyList<string> AutoAllowTools);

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
        Validate(name, transport, command, url);
        var now = SessionStore.NowMs();
        var record = new McpServerRecord(
            Guid.NewGuid().ToString("N"),
            name.Trim(),
            NormalizeTransport(transport),
            string.IsNullOrWhiteSpace(command) ? null : command.Trim(),
            SerializeList(args),
            string.IsNullOrWhiteSpace(url) ? null : url.Trim(),
            ProtectDictionary(headers),
            ProtectDictionary(env),
            enabled,
            SerializeList(autoAllowTools),
            now);
        using var connection = db.Open();
        using var command2 = connection.CreateCommand();
        command2.CommandText = "INSERT INTO mcp_servers (Id, Name, Transport, Command, ArgsJson, Url, HeadersProtectedJson, EnvProtectedJson, Enabled, AutoAllowToolsJson, CreatedAt) VALUES ($id, $name, $transport, $command, $args, $url, $headers, $env, $enabled, $auto, $created)";
        Bind(command2, record);
        command2.ExecuteNonQuery();
        return record;
    }

    public void Update(string id, string name, string transport, string? command, IEnumerable<string>? args, string? url, IReadOnlyDictionary<string, string>? headers, IReadOnlyDictionary<string, string>? env, bool enabled, IEnumerable<string>? autoAllowTools)
    {
        Validate(name, transport, command, url);
        var existing = Get(id) ?? throw new InvalidOperationException("MCP 服务不存在");
        var record = new McpServerRecord(
            id,
            name.Trim(),
            NormalizeTransport(transport),
            string.IsNullOrWhiteSpace(command) ? null : command.Trim(),
            SerializeList(args),
            string.IsNullOrWhiteSpace(url) ? null : url.Trim(),
            ProtectDictionary(headers),
            ProtectDictionary(env),
            enabled,
            SerializeList(autoAllowTools),
            existing.CreatedAt);
        using var connection = db.Open();
        using var command2 = connection.CreateCommand();
        command2.CommandText = "UPDATE mcp_servers SET Name = $name, Transport = $transport, Command = $command, ArgsJson = $args, Url = $url, HeadersProtectedJson = $headers, EnvProtectedJson = $env, Enabled = $enabled, AutoAllowToolsJson = $auto WHERE Id = $id";
        Bind(command2, record);
        command2.ExecuteNonQuery();
    }

    public void Delete(string id)
    {
        using var connection = db.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM mcp_servers WHERE Id = $id";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }

    public McpConnectionConfig Resolve(McpServerRecord record) => new(
        record.Id,
        record.Name,
        record.Transport,
        record.Command,
        DecodeList(record.ArgsJson),
        record.Url,
        DecodeDictionary(record.HeadersProtectedJson),
        DecodeDictionary(record.EnvProtectedJson),
        record.Enabled,
        DecodeList(record.AutoAllowToolsJson));

    public static string SerializeList(IEnumerable<string>? values)
        => JsonSerializer.Serialize(values?.Where(value => !string.IsNullOrWhiteSpace(value)).Select(value => value.Trim()).ToList() ?? [], JsonDefaults.Options);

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

    private static Dictionary<string, string> DecodeDictionary(string? protectedJson)
    {
        if (string.IsNullOrWhiteSpace(protectedJson))
        {
            return new Dictionary<string, string>();
        }

        try
        {
            var json = SecretProtector.Unprotect(protectedJson);
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json, JsonDefaults.Options) ?? new Dictionary<string, string>();
        }
        catch (Exception exception) when (exception is JsonException or FormatException or System.Security.Cryptography.CryptographicException)
        {
            return new Dictionary<string, string>();
        }
    }

    private static void Validate(string name, string transport, string? command, string? url)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("MCP 服务名称不能为空。");
        }

        if (NormalizeTransport(transport) == "stdio" && string.IsNullOrWhiteSpace(command))
        {
            throw new ArgumentException("stdio 类型需要填写命令。");
        }

        if (NormalizeTransport(transport) == "http" && string.IsNullOrWhiteSpace(url))
        {
            throw new ArgumentException("HTTP 类型需要填写 URL。");
        }
    }

    private static string NormalizeTransport(string transport)
    {
        var normalized = transport.Trim().ToLowerInvariant();
        if (normalized is "stdio" or "http" or "streamablehttp")
        {
            return normalized is "stdio" ? "stdio" : "http";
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

public static class McpJsonImporter
{
    public static List<McpImportEntry> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var entries = new List<McpImportEntry>();
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException("MCP JSON 必须是对象。");
        }

        if (root.TryGetProperty("mcpServers", out var servers) && servers.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in servers.EnumerateObject())
            {
                if (property.Value.ValueKind == JsonValueKind.Object)
                {
                    entries.Add(ParseEntry(property.Name, property.Value));
                }
            }
        }
        else if (root.TryGetProperty("command", out _) || root.TryGetProperty("url", out _))
        {
            var name = root.TryGetProperty("name", out var nameElement) && nameElement.ValueKind == JsonValueKind.String
                ? nameElement.GetString() ?? "imported"
                : "imported";
            entries.Add(ParseEntry(name, root));
        }
        else
        {
            foreach (var property in root.EnumerateObject())
            {
                if (property.Value.ValueKind == JsonValueKind.Object)
                {
                    entries.Add(ParseEntry(property.Name, property.Value));
                }
            }
        }

        if (entries.Count == 0)
        {
            throw new ArgumentException("JSON 中没有找到 MCP 服务。");
        }

        return entries;
    }

    private static McpImportEntry ParseEntry(string name, JsonElement element)
    {
        var command = GetString(element, "command");
        var url = GetString(element, "url");
        var type = GetString(element, "type") ?? GetString(element, "transport");
        var transport = !string.IsNullOrWhiteSpace(command) || type == "stdio" ? "stdio" : "http";
        var args = new List<string>();
        if (element.TryGetProperty("args", out var argsElement) && argsElement.ValueKind == JsonValueKind.Array)
        {
            args.AddRange(argsElement.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.String).Select(item => item.GetString() ?? ""));
        }

        var disabled = element.TryGetProperty("disabled", out var disabledElement) && disabledElement.ValueKind is JsonValueKind.True;
        var autoAllow = new List<string>();
        if (element.TryGetProperty("autoAllowTools", out var autoElement) && autoElement.ValueKind == JsonValueKind.Array)
        {
            autoAllow.AddRange(autoElement.EnumerateArray().Where(item => item.ValueKind == JsonValueKind.String).Select(item => item.GetString() ?? ""));
        }

        return new McpImportEntry(
            name,
            transport,
            command,
            args,
            url,
            GetStringMap(element, "headers"),
            GetStringMap(element, "env"),
            !disabled,
            autoAllow);
    }

    private static string? GetString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static Dictionary<string, string> GetStringMap(JsonElement element, string name)
    {
        var map = new Dictionary<string, string>();
        if (element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in value.EnumerateObject())
            {
                if (property.Value.ValueKind == JsonValueKind.String)
                {
                    map[property.Name] = property.Value.GetString() ?? "";
                }
            }
        }

        return map;
    }
}
