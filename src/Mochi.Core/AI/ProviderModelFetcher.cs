using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Mochi.Core.Domain;
using Mochi.Core.Security;

namespace Mochi.Core.AI;

public static class ProviderModelFetcher
{
    private const string AnthropicVersion = "2023-06-01";
    private const string DefaultAnthropicBaseUrl = "https://api.anthropic.com";
    private const string DefaultGeminiBaseUrl = "https://generativelanguage.googleapis.com";

    public static async Task<IReadOnlyList<string>> FetchModelsAsync(
        ProviderKind kind,
        string? baseUrl,
        string? apiKey,
        HttpClient? httpClient = null,
        CancellationToken cancellationToken = default)
    {
        var key = (apiKey ?? "").Trim();
        var rawBase = ProviderPresets.NormalizeUrl(baseUrl);

        if (kind == ProviderKind.AzureOpenAI)
        {
            throw new NotSupportedException("Azure OpenAI 请直接填写已创建的部署名称。");
        }

        if (kind is ProviderKind.Anthropic or ProviderKind.Gemini && key.Length == 0)
        {
            throw new InvalidOperationException("请先填写 API Key。");
        }

        var effectiveBase = kind switch
        {
            ProviderKind.Anthropic => rawBase.Length == 0 ? DefaultAnthropicBaseUrl : rawBase,
            ProviderKind.Gemini => rawBase.Length == 0 ? DefaultGeminiBaseUrl : rawBase,
            _ => rawBase,
        };

        if (!NetworkGuard.IsHttpOrHttps(effectiveBase, out var baseUri) || baseUri is null)
        {
            throw new InvalidOperationException("Base URL 必须是有效的 http:// 或 https:// 地址。");
        }

        using var ownedClient = httpClient is null ? new HttpClient { Timeout = TimeSpan.FromSeconds(15) } : null;
        var client = httpClient ?? ownedClient!;

        var cleanBase = baseUri.ToString().TrimEnd('/');
        return kind switch
        {
            ProviderKind.OpenAICompatible => await FetchOpenAiCompatibleAsync(client, cleanBase, key, cancellationToken).ConfigureAwait(false),
            ProviderKind.Anthropic => await FetchAnthropicAsync(client, cleanBase, key, cancellationToken).ConfigureAwait(false),
            ProviderKind.Gemini => await FetchGeminiAsync(client, cleanBase, key, cancellationToken).ConfigureAwait(false),
            ProviderKind.Ollama => await FetchOllamaAsync(client, cleanBase, cancellationToken).ConfigureAwait(false),
            _ => throw new NotSupportedException($"暂不支持为该类型获取模型列表：{kind}"),
        };
    }

    private static async Task<IReadOnlyList<string>> FetchOpenAiCompatibleAsync(
        HttpClient client,
        string baseUrl,
        string apiKey,
        CancellationToken cancellationToken)
    {
        var primaryUrl = baseUrl + "/models";
        using var response = await SendGetAsync(client, primaryUrl, req =>
        {
            if (apiKey.Length > 0)
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            }
        }, cancellationToken).ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.NotFound && !baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
        {
            using var fallbackResponse = await SendGetAsync(client, baseUrl + "/v1/models", req =>
            {
                if (apiKey.Length > 0)
                {
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
                }
            }, cancellationToken).ConfigureAwait(false);
            return await ParseDataIdListAsync(fallbackResponse, cancellationToken).ConfigureAwait(false);
        }

        return await ParseDataIdListAsync(response, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<string>> FetchAnthropicAsync(
        HttpClient client,
        string baseUrl,
        string apiKey,
        CancellationToken cancellationToken)
    {
        var url = baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
            ? baseUrl + "/models"
            : baseUrl + "/v1/models";

        using var response = await SendGetAsync(client, url, req =>
        {
            req.Headers.TryAddWithoutValidation("x-api-key", apiKey);
            req.Headers.TryAddWithoutValidation("anthropic-version", AnthropicVersion);
        }, cancellationToken).ConfigureAwait(false);

        return await ParseDataIdListAsync(response, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<string>> FetchGeminiAsync(
        HttpClient client,
        string baseUrl,
        string apiKey,
        CancellationToken cancellationToken)
    {
        var url = baseUrl.EndsWith("/v1beta", StringComparison.OrdinalIgnoreCase) || baseUrl.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)
            ? baseUrl + "/models"
            : baseUrl + "/v1beta/models";

        using var response = await SendGetAsync(client, url, req =>
        {
            req.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey);
        }, cancellationToken).ConfigureAwait(false);

        var body = await ReadCheckedBodyAsync(response, cancellationToken).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(body);
        var list = new List<string>();
        if (doc.RootElement.TryGetProperty("models", out var models) && models.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in models.EnumerateArray())
            {
                if (item.TryGetProperty("supportedGenerationMethods", out var methods) && methods.ValueKind == JsonValueKind.Array)
                {
                    var supportsGenerate = false;
                    foreach (var m in methods.EnumerateArray())
                    {
                        if (string.Equals(m.GetString(), "generateContent", StringComparison.Ordinal))
                        {
                            supportsGenerate = true;
                            break;
                        }
                    }

                    if (!supportsGenerate)
                    {
                        continue;
                    }
                }

                if (item.TryGetProperty("name", out var nameEl) && nameEl.GetString() is { Length: > 0 } rawName)
                {
                    var trimmed = rawName.StartsWith("models/", StringComparison.Ordinal) ? rawName["models/".Length..] : rawName;
                    list.Add(trimmed);
                }
            }
        }

        return NormalizeModelList(list);
    }

    private static async Task<IReadOnlyList<string>> FetchOllamaAsync(
        HttpClient client,
        string baseUrl,
        CancellationToken cancellationToken)
    {
        using var response = await SendGetAsync(client, baseUrl + "/api/tags", null, cancellationToken).ConfigureAwait(false);
        var body = await ReadCheckedBodyAsync(response, cancellationToken).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(body);
        var list = new List<string>();
        if (doc.RootElement.TryGetProperty("models", out var models) && models.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in models.EnumerateArray())
            {
                if (item.TryGetProperty("name", out var nameEl) && nameEl.GetString() is { Length: > 0 } name)
                {
                    list.Add(name);
                }
            }
        }

        return NormalizeModelList(list);
    }

    private static async Task<IReadOnlyList<string>> ParseDataIdListAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var body = await ReadCheckedBodyAsync(response, cancellationToken).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(body);
        var list = new List<string>();
        if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in data.EnumerateArray())
            {
                if (item.TryGetProperty("id", out var idEl) && idEl.GetString() is { Length: > 0 } id)
                {
                    list.Add(id);
                }
            }
        }

        return NormalizeModelList(list);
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
        return await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string> ReadCheckedBodyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (response.IsSuccessStatusCode)
        {
            return body;
        }

        var code = (int)response.StatusCode;
        throw response.StatusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => new InvalidOperationException($"获取模型列表失败（HTTP {code}）：API Key 无效或无权限。"),
            HttpStatusCode.NotFound => new InvalidOperationException($"获取模型列表失败（HTTP {code}）：接口不支持或 Base URL 不正确。"),
            _ => new InvalidOperationException($"获取模型列表失败（HTTP {code}）。"),
        };
    }

    private static IReadOnlyList<string> NormalizeModelList(List<string> raw)
        => raw
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.Ordinal)
            .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
            .ToList();
}
