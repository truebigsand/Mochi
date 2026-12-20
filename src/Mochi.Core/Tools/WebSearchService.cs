using System.Text;
using System.Text.Json;
using Mochi.Core.Security;

namespace Mochi.Core.Tools;

public sealed class WebSearchService
{
    private const int MaxResponseBytes = 1_000_000;
    private static readonly HttpClient Client = CreateClient();
    private readonly string _apiKey;
    private readonly string? _keyError;

    public WebSearchService(SearchConfig config)
    {
        Config = config;
        if (string.IsNullOrEmpty(config.ApiKeyProtected))
        {
            _apiKey = "";
            return;
        }

        if (SecretProtector.TryUnprotect(config.ApiKeyProtected, out var key, out var error))
        {
            _apiKey = key;
        }
        else
        {
            _apiKey = "";
            _keyError = error;
        }
    }

    public SearchConfig Config { get; }

    public bool HasKey => !string.IsNullOrWhiteSpace(_apiKey);

    public string? KeyError => _keyError;

    public async Task<string> SearchAsync(string query, int maxResults = 5, CancellationToken cancellationToken = default)
    {
        if (_keyError is not null)
        {
            return "错误：搜索 " + _keyError;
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
        catch (Exception exception) when (exception is HttpRequestException or JsonException)
        {
            return "错误：搜索失败：" + exception.Message;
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
        var body = await WebToolSet.ReadLimitedContentAsync(response.Content, MaxResponseBytes, cancellationToken).ConfigureAwait(false);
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
                var title = GetString(item, "title");
                var url = GetString(item, "url");
                var content = GetString(item, "content");
                results.Add(FormatResult(results.Count + 1, title, url, content));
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
        var body = await WebToolSet.ReadLimitedContentAsync(response.Content, MaxResponseBytes, cancellationToken).ConfigureAwait(false);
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
        if (document.RootElement.TryGetProperty("web", out var web) && web.TryGetProperty("results", out var items) && items.ValueKind == JsonValueKind.Array)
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
        request.Content = JsonContent(new Dictionary<string, object?> { ["q"] = query, ["num"] = count });
        using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        var body = await WebToolSet.ReadLimitedContentAsync(response.Content, MaxResponseBytes, cancellationToken).ConfigureAwait(false);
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

    private static StringContent JsonContent(object payload)
        => new(JsonSerializer.Serialize(payload, JsonDefaults.Options), Encoding.UTF8, "application/json");

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(15) };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mochi/0.1");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        return client;
    }

    private static string? GetString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string FormatResult(int index, string? title, string? url, string? snippet)
    {
        var builder = new StringBuilder();
        builder.AppendLine($"{index}. {title ?? "(无标题)"}");
        if (!string.IsNullOrWhiteSpace(url))
        {
            builder.AppendLine("   " + url);
        }

        if (!string.IsNullOrWhiteSpace(snippet))
        {
            builder.AppendLine("   " + snippet.Replace("\n", " ").Trim());
        }

        return builder.ToString().TrimEnd();
    }

    private static string FormatResponse(string provider, string query, List<string> results)
        => results.Count == 0 ? "没有搜索结果。" : $"搜索：{query}（{provider}）\n\n" + string.Join("\n\n", results);

    private static string DescribeHttpError(string provider, HttpResponseMessage response, string body)
        => $"错误：{provider} 返回 {(int)response.StatusCode} {response.ReasonPhrase}：" + ToolText.Truncate(body, 500);
}
