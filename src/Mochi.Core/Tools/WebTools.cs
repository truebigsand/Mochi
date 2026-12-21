using System.ComponentModel;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;
using Mochi.Core.Security;

namespace Mochi.Core.Tools;

public sealed class WebTools(bool allowPrivateNetwork = false)
{
    private const int MaxResponseBytes = 1_500_000;
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(2);
    private static readonly HttpClient PublicClient = CreateClient(allowPrivate: false);
    private static readonly HttpClient PrivateAllowedClient = CreateClient(allowPrivate: true);

    public IEnumerable<AIFunction> CreateFunctions()
    {
        yield return AIFunctionFactory.Create(typeof(WebTools).GetMethod(nameof(WebFetch))!, this, "web_fetch", "抓取指定 http/https 网页或文本资源");
    }

    public async Task<string> WebFetch(
        [Description("要抓取的 http/https 网址")] string url,
        [Description("最多返回字符数，500-20000")] int maxChars = 8000,
        CancellationToken cancellationToken = default)
    {
        if (!NetworkGuard.IsHttpOrHttps(url, out var uri) || uri is null)
        {
            return "错误：只支持 http/https 网址。";
        }

        maxChars = Math.Clamp(maxChars, 500, 20000);
        var client = allowPrivateNetwork ? PrivateAllowedClient : PublicClient;
        try
        {
            using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            var contentType = response.Content.Headers.ContentType?.MediaType ?? "";
            if (response.Content.Headers.ContentLength is > MaxResponseBytes)
            {
                return $"错误：响应内容过大（{response.Content.Headers.ContentLength} 字节）。";
            }

            var raw = await ReadLimitedContentAsync(response.Content, MaxResponseBytes, cancellationToken).ConfigureAwait(false);
            if (raw is null)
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
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return "错误：抓取超时。";
        }
        catch (HttpRequestException ex)
        {
            return "错误：抓取失败：" + ex.Message;
        }
    }

    internal static async Task<string?> ReadLimitedContentAsync(HttpContent content, int maxBytes, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var memory = new MemoryStream();
        var buffer = new byte[16 * 1024];
        while (true)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            if (memory.Length + read > maxBytes)
            {
                return null;
            }

            memory.Write(buffer, 0, read);
        }

        return Encoding.UTF8.GetString(memory.GetBuffer(), 0, (int)memory.Length);
    }

    public static string HtmlToText(string html)
    {
        try
        {
            var withoutScripts = Regex.Replace(html, "<(script|style)[^>]*>.*?</\\1>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase, RegexTimeout);
            var withoutTags = Regex.Replace(withoutScripts, "<[^>]+>", " ", RegexOptions.None, RegexTimeout);
            var decoded = WebUtility.HtmlDecode(withoutTags);
            var spaced = Regex.Replace(decoded, "[ \\t\\r\\f\\v]+", " ", RegexOptions.None, RegexTimeout);
            var lines = spaced.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0);
            return string.Join("\n", lines);
        }
        catch (RegexMatchTimeoutException)
        {
            return ToolText.Truncate(html, 8000);
        }
    }

    private static HttpClient CreateClient(bool allowPrivate)
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 5,
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        };
        if (!allowPrivate)
        {
            handler.ConnectCallback = NetworkGuard.ConnectPublicOnlyAsync;
        }

        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mochi/1.0");
        return client;
    }
}
