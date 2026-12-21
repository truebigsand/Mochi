using System.ComponentModel;
using System.Net;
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
    private readonly SearchConfig _config;

    public WebSearchClient(SearchConfig config, SecretBox secrets)
    {
        _config = config;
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

        var provider = SearchProviders.Find(_config.Provider);
        if (provider is null)
        {
            return "错误：不支持的搜索提供方：" + _config.Provider;
        }

        maxResults = Math.Clamp(maxResults, 1, 10);
        try
        {
            using var request = provider.CreateRequest(query, maxResults, _apiKey);
            using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            var body = await WebTools.ReadLimitedContentAsync(response.Content, MaxResponseBytes, cancellationToken).ConfigureAwait(false);
            if (body is null)
            {
                return $"错误：{provider.DisplayName} 响应内容过大。";
            }

            if (!response.IsSuccessStatusCode)
            {
                return $"错误：{provider.DisplayName} 返回 {(int)response.StatusCode} {response.ReasonPhrase}：{ToolText.Truncate(body, 300)}";
            }

            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return $"错误：{provider.DisplayName} 返回了无效的 JSON 响应。";
            }

            var results = provider.ParseResults(document.RootElement, maxResults);
            return results.Count == 0
                ? $"{provider.DisplayName} 搜索「{query}」无结果。"
                : $"{provider.DisplayName} 搜索「{query}」共 {results.Count} 条：\n\n" + string.Join("\n\n", results);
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

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mochi/1.0");
        return client;
    }
}
