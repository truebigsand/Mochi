using System.Text.Json;
using Mochi.Core.Domain;
using Mochi.Core.Security;

namespace Mochi.Core.Mcp;

public static class McpJsonImporter
{
    public static List<McpImportEntry> Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new ArgumentException("JSON 内容不能为空。");
        }

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException("顶层必须是 JSON 对象。");
        }

        JsonElement serversElement;
        if (root.TryGetProperty("mcpServers", out var wrapped))
        {
            if (wrapped.ValueKind != JsonValueKind.Object)
            {
                throw new ArgumentException("mcpServers 必须是 JSON 对象。");
            }

            serversElement = wrapped;
        }
        else
        {
            serversElement = root;
        }

        var entries = new List<McpImportEntry>();
        foreach (var property in serversElement.EnumerateObject())
        {
            var name = property.Name.Trim();
            if (name.Length == 0)
            {
                throw new ArgumentException("MCP 服务名称不能为空。");
            }

            var value = property.Value;
            if (value.ValueKind != JsonValueKind.Object)
            {
                throw new ArgumentException($"服务「{name}」的配置必须是对象。");
            }

            var command = ReadString(value, "command");
            var url = ReadString(value, "url");
            var rawType = ReadString(value, "type") ?? ReadString(value, "transport");
            string transport;
            if (!string.IsNullOrWhiteSpace(rawType))
            {
                transport = rawType.Trim().ToLowerInvariant() switch
                {
                    "stdio" => "stdio",
                    "http" or "streamable_http" or "streamable-http" => "http",
                    _ => throw new ArgumentException($"服务「{name}」的传输类型不支持：{rawType}。"),
                };
            }
            else if (!string.IsNullOrWhiteSpace(url))
            {
                transport = "http";
            }
            else if (!string.IsNullOrWhiteSpace(command))
            {
                transport = "stdio";
            }
            else
            {
                throw new ArgumentException($"服务「{name}」必须提供 command（stdio）或 url（http）。");
            }

            if (transport == "http" && !NetworkGuard.IsHttpOrHttps(url, out _))
            {
                throw new ArgumentException($"服务「{name}」的 url 必须是有效的 http:// 或 https:// 地址。");
            }

            if (transport == "stdio" && string.IsNullOrWhiteSpace(command))
            {
                throw new ArgumentException($"服务「{name}」缺少启动命令 command。");
            }

            var args = ReadStringList(value, "args");
            var headers = ReadStringMap(value, "headers");
            var env = ReadStringMap(value, "env");
            var autoAllow = ReadStringList(value, "autoAllowTools");
            var enabled = !value.TryGetProperty("disabled", out var disabled) || disabled.ValueKind != JsonValueKind.True;
            if (value.TryGetProperty("enabled", out var enabledEl) && enabledEl.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                enabled = enabledEl.GetBoolean();
            }

            entries.Add(new McpImportEntry(name, transport, command, args, url, headers, env, enabled, autoAllow));
        }

        if (entries.Count == 0)
        {
            throw new ArgumentException("没有找到可导入的 MCP 服务配置。");
        }

        return entries;
    }

    private static string? ReadString(JsonElement obj, string name)
        => obj.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString()?.Trim() : null;

    private static List<string> ReadStringList(JsonElement obj, string name)
    {
        var result = new List<string>();
        if (obj.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in el.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    var text = item.GetString();
                    if (!string.IsNullOrEmpty(text))
                    {
                        result.Add(text);
                    }
                }
            }
        }

        return result;
    }

    private static Dictionary<string, string> ReadStringMap(JsonElement obj, string name)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (obj.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in el.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.Null)
                {
                    continue;
                }

                var key = prop.Name.Trim();
                if (key.Length == 0)
                {
                    continue;
                }

                var val = prop.Value.ValueKind == JsonValueKind.String ? prop.Value.GetString() ?? "" : prop.Value.GetRawText();
                if (!map.TryAdd(key, val))
                {
                    throw new ArgumentException($"{name} 存在重复键：{key}（不区分大小写）。");
                }
            }
        }

        return map;
    }
}
