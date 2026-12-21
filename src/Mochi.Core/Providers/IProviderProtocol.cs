using System.ClientModel;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Anthropic;
using Anthropic.Core;
using Azure;
using Azure.AI.OpenAI;
using Google.GenAI;
using Google.GenAI.Types;
using Microsoft.Extensions.AI;
using Mochi.Core.Domain;
using Mochi.Core.Security;
using OllamaSharp;
using OpenAI;

namespace Mochi.Core.Providers;

public interface IProviderProtocol
{
    ProviderKind Kind { get; }
    bool RequiresApiKey { get; }
    IChatClient CreateChatClient(ProviderProfile profile, string apiKey);
    Task<IReadOnlyList<string>> FetchModelsAsync(HttpClient client, string? baseUrl, string apiKey, CancellationToken cancellationToken);
}

public static class ProviderProtocols
{
    internal const int MaxModelListBytes = 2 * 1024 * 1024;
    private const string AnthropicVersion = "2023-06-01";
    private const string DefaultAnthropicBaseUrl = "https://api.anthropic.com";
    private const string DefaultGeminiBaseUrl = "https://generativelanguage.googleapis.com";

    internal static readonly HttpClient SharedHttpClient = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
    })
    {
        Timeout = TimeSpan.FromSeconds(15),
    };

    private static readonly IReadOnlyDictionary<ProviderKind, IProviderProtocol> Protocols =
        new Dictionary<ProviderKind, IProviderProtocol>
        {
            [ProviderKind.OpenAICompatible] = new OpenAiCompatibleProtocol(),
            [ProviderKind.AzureOpenAI] = new AzureOpenAiProtocol(),
            [ProviderKind.Anthropic] = new AnthropicProtocol(),
            [ProviderKind.Gemini] = new GeminiProtocol(),
            [ProviderKind.Ollama] = new OllamaProtocol(),
        };

    public static IProviderProtocol Get(ProviderKind kind)
        => Protocols.TryGetValue(kind, out var protocol)
            ? protocol
            : throw new NotSupportedException($"暂不支持的模型提供方类型：{kind}");

    internal static Uri RequireHttpUri(string? value, string name)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException($"模型配置缺少{name}。");
        }

        if (!NetworkGuard.IsHttpOrHttps(value, out var uri) || uri is null)
        {
            throw new InvalidOperationException($"模型配置的{name}必须是有效的 http 或 https 地址。");
        }

        return uri;
    }

    internal static void Require(string? value, string name)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException($"模型配置缺少{name}。");
        }
    }

    private static string ResolveCleanBaseUrl(string? rawBaseUrl, string? fallback)
    {
        var normalized = ProviderPresets.NormalizeUrl(rawBaseUrl);
        var effective = normalized.Length == 0 && fallback is not null ? fallback : normalized;
        if (!NetworkGuard.IsHttpOrHttps(effective, out var uri) || uri is null)
        {
            throw new InvalidOperationException("Base URL 必须是有效的 http:// 或 https:// 地址。");
        }

        return uri.ToString().TrimEnd('/');
    }

    private static string AppendPath(string baseUrl, string suffix)
    {
        var builder = new UriBuilder(baseUrl);
        var path = builder.Path.TrimEnd('/');
        builder.Path = path + suffix;
        return builder.Uri.ToString();
    }

    private static (string CleanBaseUrl, string? VersionSegment) StripTrailingPathSegments(string baseUrl, params string[] segments)
    {
        var builder = new UriBuilder(baseUrl);
        var path = builder.Path.TrimEnd('/');
        foreach (var seg in segments)
        {
            if (path.EndsWith(seg, StringComparison.OrdinalIgnoreCase))
            {
                builder.Path = path[..^seg.Length].TrimEnd('/');
                return (builder.Uri.ToString().TrimEnd('/'), seg.TrimStart('/'));
            }
        }

        builder.Path = path;
        return (builder.Uri.ToString().TrimEnd('/'), null);
    }

    private static bool PathEndsWithSegment(string baseUrl, string segment)
    {
        var path = new UriBuilder(baseUrl).Path.TrimEnd('/');
        return path.EndsWith(segment, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<HttpResponseMessage> SendGetAsync(
        HttpClient client,
        string url,
        Action<HttpRequestMessage>? configure,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        configure?.Invoke(request);
        return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string> ReadCheckedBodyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            var code = (int)response.StatusCode;
            throw response.StatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => new InvalidOperationException($"获取模型列表失败（HTTP {code}）：API Key 无效或无权限。"),
                HttpStatusCode.NotFound => new InvalidOperationException($"获取模型列表失败（HTTP {code}）：接口不支持或 Base URL 不正确。"),
                _ => new InvalidOperationException($"获取模型列表失败（HTTP {code}）。"),
            };
        }

        return await ReadLimitedStringAsync(response.Content, MaxModelListBytes, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string> ReadLimitedStringAsync(HttpContent content, int maxBytes, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        var total = 0;
        while (true)
        {
            var read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
            if (total > maxBytes)
            {
                throw new InvalidOperationException($"模型列表响应超出限制（{maxBytes / (1024 * 1024)} MB）。");
            }

            buffer.Write(chunk, 0, read);
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    private static async Task<IReadOnlyList<string>> ParseStringFieldListAsync(
        HttpResponseMessage response,
        string arrayProperty,
        string itemProperty,
        Func<JsonElement, bool>? filter,
        Func<string, string>? transform,
        CancellationToken cancellationToken)
    {
        var body = await ReadCheckedBodyAsync(response, cancellationToken).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(body);
        var list = new List<string>();
        if (doc.RootElement.ValueKind == JsonValueKind.Object
            && doc.RootElement.TryGetProperty(arrayProperty, out var array)
            && array.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in array.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                if (filter is not null && !filter(item))
                {
                    continue;
                }

                if (item.TryGetProperty(itemProperty, out var valEl)
                    && valEl.ValueKind == JsonValueKind.String
                    && valEl.GetString() is { Length: > 0 } raw)
                {
                    list.Add(transform is null ? raw : transform(raw));
                }
            }
        }

        return list
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private sealed class OpenAiCompatibleProtocol : IProviderProtocol
    {
        public ProviderKind Kind => ProviderKind.OpenAICompatible;
        public bool RequiresApiKey => false;

        public IChatClient CreateChatClient(ProviderProfile profile, string apiKey)
        {
            Require(profile.Model, "模型名称");
            var uri = RequireHttpUri(profile.BaseUrl, "Base URL");
            var client = new OpenAIClient(
                new ApiKeyCredential(string.IsNullOrEmpty(apiKey) ? "none" : apiKey),
                new OpenAIClientOptions { Endpoint = uri });
            return client.GetChatClient(profile.Model).AsIChatClient();
        }

        public async Task<IReadOnlyList<string>> FetchModelsAsync(HttpClient client, string? baseUrl, string apiKey, CancellationToken cancellationToken)
        {
            var cleanBase = ResolveCleanBaseUrl(baseUrl, null);
            void ApplyAuth(HttpRequestMessage req)
            {
                if (apiKey.Length > 0)
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                }
            }

            using var response = await SendGetAsync(client, AppendPath(cleanBase, "/models"), ApplyAuth, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound && !PathEndsWithSegment(cleanBase, "/v1"))
            {
                using var fallback = await SendGetAsync(client, AppendPath(cleanBase, "/v1/models"), ApplyAuth, cancellationToken).ConfigureAwait(false);
                return await ParseStringFieldListAsync(fallback, "data", "id", null, null, cancellationToken).ConfigureAwait(false);
            }

            return await ParseStringFieldListAsync(response, "data", "id", null, null, cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed class AzureOpenAiProtocol : IProviderProtocol
    {
        public ProviderKind Kind => ProviderKind.AzureOpenAI;
        public bool RequiresApiKey => true;

        public IChatClient CreateChatClient(ProviderProfile profile, string apiKey)
        {
            Require(profile.Model, "部署名称");
            Require(apiKey, "API Key");
            var uri = RequireHttpUri(profile.BaseUrl, "Azure 端点");
            return new AzureOpenAIClient(uri, new AzureKeyCredential(apiKey)).GetChatClient(profile.Model).AsIChatClient();
        }

        public Task<IReadOnlyList<string>> FetchModelsAsync(HttpClient client, string? baseUrl, string apiKey, CancellationToken cancellationToken)
            => throw new NotSupportedException("Azure OpenAI 请直接填写已创建的部署名称。");
    }

    private sealed class AnthropicProtocol : IProviderProtocol
    {
        public ProviderKind Kind => ProviderKind.Anthropic;
        public bool RequiresApiKey => true;

        public IChatClient CreateChatClient(ProviderProfile profile, string apiKey)
        {
            Require(profile.Model, "模型名称");
            Require(apiKey, "API Key");
            var options = new Anthropic.Core.ClientOptions { ApiKey = apiKey };
            if (!string.IsNullOrWhiteSpace(profile.BaseUrl))
            {
                var rawBase = RequireHttpUri(profile.BaseUrl, "Base URL").ToString().TrimEnd('/');
                var (stripped, _) = StripTrailingPathSegments(rawBase, "/v1");
                options.BaseUrl = stripped;
            }

            return new AnthropicClient(options).AsIChatClient(profile.Model);
        }

        public async Task<IReadOnlyList<string>> FetchModelsAsync(HttpClient client, string? baseUrl, string apiKey, CancellationToken cancellationToken)
        {
            Require(apiKey, "API Key");
            var cleanBase = ResolveCleanBaseUrl(baseUrl, DefaultAnthropicBaseUrl);
            var url = PathEndsWithSegment(cleanBase, "/v1")
                ? AppendPath(cleanBase, "/models")
                : AppendPath(cleanBase, "/v1/models");
            using var response = await SendGetAsync(client, url, req =>
            {
                req.Headers.TryAddWithoutValidation("x-api-key", apiKey);
                req.Headers.TryAddWithoutValidation("anthropic-version", AnthropicVersion);
            }, cancellationToken).ConfigureAwait(false);
            return await ParseStringFieldListAsync(response, "data", "id", null, null, cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed class GeminiProtocol : IProviderProtocol
    {
        public ProviderKind Kind => ProviderKind.Gemini;
        public bool RequiresApiKey => true;

        public IChatClient CreateChatClient(ProviderProfile profile, string apiKey)
        {
            Require(profile.Model, "模型名称");
            Require(apiKey, "API Key");
            HttpOptions? httpOptions = null;
            if (!string.IsNullOrWhiteSpace(profile.BaseUrl))
            {
                var rawBase = RequireHttpUri(profile.BaseUrl, "Base URL").ToString().TrimEnd('/');
                var (stripped, version) = StripTrailingPathSegments(rawBase, "/v1beta", "/v1");
                if (!string.Equals(stripped, DefaultGeminiBaseUrl, StringComparison.OrdinalIgnoreCase) || version is not null)
                {
                    httpOptions = new HttpOptions
                    {
                        BaseUrl = stripped,
                        ApiVersion = version,
                    };
                }
            }

            return new Client(apiKey: apiKey, httpOptions: httpOptions).AsIChatClient(profile.Model);
        }

        public async Task<IReadOnlyList<string>> FetchModelsAsync(HttpClient client, string? baseUrl, string apiKey, CancellationToken cancellationToken)
        {
            Require(apiKey, "API Key");
            var cleanBase = ResolveCleanBaseUrl(baseUrl, DefaultGeminiBaseUrl);
            var url = PathEndsWithSegment(cleanBase, "/v1beta") || PathEndsWithSegment(cleanBase, "/v1")
                ? AppendPath(cleanBase, "/models")
                : AppendPath(cleanBase, "/v1beta/models");
            using var response = await SendGetAsync(client, url, req =>
            {
                req.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey);
            }, cancellationToken).ConfigureAwait(false);
            return await ParseStringFieldListAsync(
                response,
                "models",
                "name",
                SupportsGenerateContent,
                name => name.StartsWith("models/", StringComparison.Ordinal) ? name["models/".Length..] : name,
                cancellationToken).ConfigureAwait(false);
        }

        private static bool SupportsGenerateContent(JsonElement item)
        {
            if (!item.TryGetProperty("supportedGenerationMethods", out var methods) || methods.ValueKind != JsonValueKind.Array)
            {
                return true;
            }

            foreach (var m in methods.EnumerateArray())
            {
                if (m.ValueKind == JsonValueKind.String && string.Equals(m.GetString(), "generateContent", StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }
    }

    private sealed class OllamaProtocol : IProviderProtocol
    {
        public ProviderKind Kind => ProviderKind.Ollama;
        public bool RequiresApiKey => false;

        public IChatClient CreateChatClient(ProviderProfile profile, string apiKey)
        {
            Require(profile.Model, "模型名称");
            return new OllamaApiClient(RequireHttpUri(profile.BaseUrl, "Ollama 地址"), profile.Model);
        }

        public async Task<IReadOnlyList<string>> FetchModelsAsync(HttpClient client, string? baseUrl, string apiKey, CancellationToken cancellationToken)
        {
            var cleanBase = ResolveCleanBaseUrl(baseUrl, null);
            using var response = await SendGetAsync(client, AppendPath(cleanBase, "/api/tags"), null, cancellationToken).ConfigureAwait(false);
            return await ParseStringFieldListAsync(response, "models", "name", null, null, cancellationToken).ConfigureAwait(false);
        }
    }
}
