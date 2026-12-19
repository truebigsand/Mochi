using System.ComponentModel;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;

namespace Mochi.Core.Tools;

public sealed class WebToolSet
{
    private static readonly HttpClient Client = CreateClient();

    public IEnumerable<AIFunction> CreateFunctions()
    {
        yield return AIFunctionFactory.Create(typeof(WebToolSet).GetMethod(nameof(WebFetch))!, this, "web_fetch", "抓取网页或文本 URL 的内容（只读，自动放行）");
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mochi/0.1");
        client.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/xhtml+xml,text/plain;q=0.9,application/json;q=0.8,*/*;q=0.5");
        return client;
    }

    public async Task<string> WebFetch([Description("要抓取的 http/https 网址")] string url, [Description("最多返回字符数，500-20000")] int maxChars = 8000, CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            return "错误：只支持 http/https 网址。";
        }

        maxChars = Math.Clamp(maxChars, 500, 20000);
        try
        {
            using var response = await Client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            var contentType = response.Content.Headers.ContentType?.MediaType ?? "";
            if (response.Content.Headers.ContentLength is > 2_000_000)
            {
                return $"错误：响应内容过大（{response.Content.Headers.ContentLength} 字节）。";
            }

            var raw = await response.Content.ReadAsStringAsync(cancellationToken);
            if (raw.Length > 2_000_000)
            {
                return "错误：响应内容过大。";
            }

            var isHtml = contentType.Contains("html", StringComparison.OrdinalIgnoreCase);
            var text = isHtml ? HtmlToText(raw) : raw;
            text = ToolText.Truncate(text.Trim(), maxChars);
            var builder = new StringBuilder();
            builder.AppendLine($"网址：{response.RequestMessage?.RequestUri ?? uri}");
            builder.AppendLine($"状态码：{(int)response.StatusCode} {response.ReasonPhrase}");
            builder.AppendLine("内容类型：" + (string.IsNullOrEmpty(contentType) ? "未知" : contentType));
            builder.AppendLine("---");
            builder.AppendLine(string.IsNullOrWhiteSpace(text) ? "（空内容）" : text);
            return builder.ToString().TrimEnd();
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            return "错误：抓取失败：" + exception.Message;
        }
    }

    public static string HtmlToText(string html)
    {
        var withoutScripts = Regex.Replace(html, "<(script|style)[^>]*>.*?</\\1>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        var withoutTags = Regex.Replace(withoutScripts, "<[^>]+>", " ");
        var decoded = WebUtility.HtmlDecode(withoutTags);
        var spaced = Regex.Replace(decoded, "[ \\t\\r\\f\\v]+", " ");
        var lines = spaced.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0);
        return string.Join("\n", lines);
    }
}
