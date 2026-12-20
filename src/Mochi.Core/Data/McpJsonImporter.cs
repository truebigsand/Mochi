using System.Text.Json;

namespace Mochi.Core.Data;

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

        if (root.TryGetProperty("mcpServers", out var servers))
        {
            if (servers.ValueKind != JsonValueKind.Object)
            {
                throw new ArgumentException("mcpServers 字段必须是对象。");
            }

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
            var name = GetString(root, "name")?.Trim();
            if (string.IsNullOrEmpty(name))
            {
                throw new ArgumentException("单个 MCP 服务 JSON 需要包含 name 字段。");
            }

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
        var rawType = (GetString(element, "type") ?? GetString(element, "transport"))?.Trim().ToLowerInvariant();
        string transport;
        if (!string.IsNullOrEmpty(rawType))
        {
            transport = rawType switch
            {
                "stdio" => "stdio",
                "http" or "streamablehttp" or "streamable-http" or "streamable_http" => "http",
                _ => throw new ArgumentException($"不支持的 MCP 传输方式：{rawType}"),
            };
        }
        else if (!string.IsNullOrWhiteSpace(command))
        {
            transport = "stdio";
        }
        else if (!string.IsNullOrWhiteSpace(url))
        {
            transport = "http";
        }
        else
        {
            throw new ArgumentException($"MCP 服务「{name}」缺少 command 或 url。");
        }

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
            name.Trim(),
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
