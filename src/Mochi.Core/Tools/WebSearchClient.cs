using System.ComponentModel;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Mochi.Core.Domain;
using Mochi.Core.Security;

namespace Mochi.Core.Tools;

public sealed class WebSearchClient
{
    private const int MaxResponseBytes = 1_000_000;
    private static readonly HttpClient Client = CreateClient();
    private readonly string _apiKey;

    public WebSearchClient(SearchConfig config, SecretBox secrets)
    {
        Config = config;
        if (string.IsNullOrEmpty(config.ApiKeyProtected))
        {
            _apiKey = "";
            return;
        }

        if (secrets.TryUnprotect(config.ApiKeyProtected, out var key, out var error))
        {
            _apiKey = key;
        }
        else
        {
            _apiKey = "";
            KeyError = error;
        }
    }

    public SearchConfig Config { get; }
    public bool HasKey => !string.IsNullOrWhiteSpace(_apiKey);
    public string? KeyError { get; }

    public IEnumerable<AIFunction> CreateFunctions()
    {
        yield return AIFunctionFactory.Create(typeof(WebSearchClient).GetMethod(nameof(WebSearch))!, this, "web_search", "使用已配置的联网搜索服务检索网页结果");
    }

    public async Task<string> WebSearch(
        [Description("搜索关键词")] string query,
        [Description("返回条数，1-10")] int maxResults = 5,
        CancellationToken cancellationToken = default)
        => await SearchAsync(query, maxResults, cancellationToken).ConfigureAwait(false);

    public async Task<string> SearchAsync(string query, int maxResults = 5, CancellationToken cancellationToken = default)
    {
        if (KeyError is not null)
        {
            return "错误：搜索 " + KeyError;
        }

        if (!HasKey)
        {
            return "错误：尚未配置搜索 API Key。";
        }

        if (string.IsNullOrWhiteSpace(query))
        {
            return "错误：搜索关键词不能为空。";
        }

        maxResults = Math.Clamp(maxResults, 1, 10);
        try
        {
            return Config.Provider.Trim().ToLowerInvariant() switch
            {
                "tavily" => await TavilyAsync(query, maxResults, cancellationToken).ConfigureAwait(false),
                "brave" => await BraveAsync(query, maxResults, cancellationToken).ConfigureAwait(false),
                "serper" => await SerperAsync(query, maxResults, cancellationToken).ConfigureAwait(false),
                _ => "错误：不支持的搜索提供方：" + Config.Provider,
            };
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return "错误：搜索超时。";
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException)
        {
            return "错误：搜索失败：" + ex.Message;
        }
    }

    private async Task<string> TavilyAsync(string query, int count, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.tavily.com/search");
        request.Content = JsonContent(new Dictionary<string, object?>
        {
            ["api_key"] = _apiKey,
            ["query"] = query,
            ["max_results"] = count,
            ["search_depth"] = "basic",
        });
        using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        var body = await WebTools.ReadLimitedContentAsync(response.Content, MaxResponseBytes, cancellationToken).ConfigureAwait(false);
        if (body is null)
        {
            return "错误：Tavily 响应内容过大。";
        }

        if (!response.IsSuccessStatusCode)
        {
            return DescribeHttpError("Tavily", response, body);
        }

        using var document = JsonDocument.Parse(body);
        var results = new List<string>();
        if (document.RootElement.TryGetProperty("results", out var items) && items.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in items.EnumerateArray().Take(count))
            {
                results.Add(FormatResult(results.Count + 1, GetString(item, "title"), GetString(item, "url"), GetString(item, "content")));
            }
        }

        return FormatResponse("Tavily", query, results);
    }

    private async Task<string> BraveAsync(string query, int count, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.search.brave.com/res/v1/web/search?q={Uri.EscapeDataString(query)}&count={count}");
        request.Headers.TryAddWithoutValidation("X-Subscription-Token", _apiKey);
        request.Headers.Accept.ParseAdd("application/json");
        using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        var body = await WebTools.ReadLimitedContentAsync(response.Content, MaxResponseBytes, cancellationToken).ConfigureAwait(false);
        if (body is null)
        {
            return "错误：Brave 响应内容过大。";
        }

        if (!response.IsSuccessStatusCode)
        {
            return DescribeHttpError("Brave", response, body);
        }

        using var document = JsonDocument.Parse(body);
        var results = new List<string>();
        if (document.RootElement.TryGetProperty("web", out var web)
            && web.TryGetProperty("results", out var items)
            && items.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in items.EnumerateArray().Take(count))
            {
                results.Add(FormatResult(results.Count + 1, GetString(item, "title"), GetString(item, "url"), GetString(item, "description")));
            }
        }

        return FormatResponse("Brave", query, results);
    }

    private async Task<string> SerperAsync(string query, int count, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://google.serper.dev/search");
        request.Headers.TryAddWithoutValidation("X-API-KEY", _apiKey);
        request.Content = JsonContent(new Dictionary<string, object?>
        {
            ["q"] = query,
            ["num"] = count,
        });
        using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        var body = await WebTools.ReadLimitedContentAsync(response.Content, MaxResponseBytes, cancellationToken).ConfigureAwait(false);
        if (body is null)
        {
            return "错误：Serper 响应内容过大。";
        }

        if (!response.IsSuccessStatusCode)
        {
            return DescribeHttpError("Serper", response, body);
        }

        using var document = JsonDocument.Parse(body);
        var results = new List<string>();
        if (document.RootElement.TryGetProperty("organic", out var items) && items.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in items.EnumerateArray().Take(count))
            {
                results.Add(FormatResult(results.Count + 1, GetString(item, "title"), GetString(item, "link"), GetString(item, "snippet")));
            }
        }

        return FormatResponse("Serper", query, results);
    }

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(10),
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mochi/1.0");
        return client;
    }

    private static StringContent JsonContent(object payload)
        => new(JsonSerializer.Serialize(payload, JsonDefaults.Options), Encoding.UTF8, "application/json");

    private static string GetString(JsonElement element, string name)
        => element.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString() ?? ""
            : "";

    private static string FormatResult(int index, string title, string url, string snippet)
        => $"{index}. {title}\n   {url}\n   {ToolText.Truncate(snippet.ReplaceLineEndings(" ").Trim(), 280)}";

    private static string FormatResponse(string provider, string query, List<string> results)
    {
        if (results.Count == 0)
        {
            return $"{provider} 搜索「{query}」无结果。";
        }

        return $"{provider} 搜索「{query}」共 {results.Count} 条：\n\n" + string.Join("\n\n", results);
    }

    private static string DescribeHttpError(string provider, HttpResponseMessage response, string body)
        => $"错误：{provider} 返回 {(int)response.StatusCode} {response.ReasonPhrase}：{ToolText.Truncate(body, 300)}";
}
