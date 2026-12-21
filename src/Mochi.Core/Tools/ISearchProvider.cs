using System.Text;
using System.Text.Json;
using Mochi.Core.Domain;

namespace Mochi.Core.Tools;

public interface ISearchProvider
{
    string Id { get; }
    string DisplayName { get; }
    HttpRequestMessage CreateRequest(string query, int count, string apiKey);
    List<string> ParseResults(JsonElement root, int count);
}

internal static class SearchProviders
{
    private static readonly IReadOnlyDictionary<string, ISearchProvider> Map =
        new Dictionary<string, ISearchProvider>(StringComparer.OrdinalIgnoreCase)
        {
            ["tavily"] = new TavilySearchProvider(),
            ["brave"] = new BraveSearchProvider(),
            ["serper"] = new SerperSearchProvider(),
        };

    public static ISearchProvider? Find(string? providerId)
        => string.IsNullOrWhiteSpace(providerId) ? null : Map.GetValueOrDefault(providerId.Trim());

    private static StringContent JsonContent(object payload)
        => new(JsonSerializer.Serialize(payload, JsonDefaults.Options), Encoding.UTF8, "application/json");

    private static string GetString(JsonElement element, string name)
        => element.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString() ?? ""
            : "";

    private static string FormatResult(int index, string title, string url, string snippet)
        => $"{index}. {title}\n   {url}\n   {ToolText.Truncate(snippet.ReplaceLineEndings(" ").Trim(), 280)}";

    private sealed class TavilySearchProvider : ISearchProvider
    {
        public string Id => "tavily";
        public string DisplayName => "Tavily";

        public HttpRequestMessage CreateRequest(string query, int count, string apiKey)
            => new(HttpMethod.Post, "https://api.tavily.com/search")
            {
                Content = JsonContent(new Dictionary<string, object?>
                {
                    ["api_key"] = apiKey,
                    ["query"] = query,
                    ["max_results"] = count,
                    ["search_depth"] = "basic",
                }),
            };

        public List<string> ParseResults(JsonElement root, int count)
        {
            var results = new List<string>();
            if (root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("results", out var items)
                && items.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in items.EnumerateArray().Take(count))
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    results.Add(FormatResult(results.Count + 1, GetString(item, "title"), GetString(item, "url"), GetString(item, "content")));
                }
            }

            return results;
        }
    }

    private sealed class BraveSearchProvider : ISearchProvider
    {
        public string Id => "brave";
        public string DisplayName => "Brave";

        public HttpRequestMessage CreateRequest(string query, int count, string apiKey)
        {
            var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.search.brave.com/res/v1/web/search?q={Uri.EscapeDataString(query)}&count={count}");
            req.Headers.TryAddWithoutValidation("X-Subscription-Token", apiKey);
            req.Headers.Accept.ParseAdd("application/json");
            return req;
        }

        public List<string> ParseResults(JsonElement root, int count)
        {
            var results = new List<string>();
            if (root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("web", out var web)
                && web.ValueKind == JsonValueKind.Object
                && web.TryGetProperty("results", out var items)
                && items.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in items.EnumerateArray().Take(count))
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    results.Add(FormatResult(results.Count + 1, GetString(item, "title"), GetString(item, "url"), GetString(item, "description")));
                }
            }

            return results;
        }
    }

    private sealed class SerperSearchProvider : ISearchProvider
    {
        public string Id => "serper";
        public string DisplayName => "Serper";

        public HttpRequestMessage CreateRequest(string query, int count, string apiKey)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, "https://google.serper.dev/search")
            {
                Content = JsonContent(new Dictionary<string, object?>
                {
                    ["q"] = query,
                    ["num"] = count,
                }),
            };
            req.Headers.TryAddWithoutValidation("X-API-KEY", apiKey);
            return req;
        }

        public List<string> ParseResults(JsonElement root, int count)
        {
            var results = new List<string>();
            if (root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("organic", out var items)
                && items.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in items.EnumerateArray().Take(count))
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    results.Add(FormatResult(results.Count + 1, GetString(item, "title"), GetString(item, "link"), GetString(item, "snippet")));
                }
            }

            return results;
        }
    }
}
