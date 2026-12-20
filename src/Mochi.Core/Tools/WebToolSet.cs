using System.ComponentModel;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;

namespace Mochi.Core.Tools;

public sealed class WebToolSet(bool allowPrivateNetwork = false)
{
    private const int MaxResponseBytes = 2_000_000;
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);
    private static readonly HttpClient PublicClient = CreateClient(allowPrivateNetwork: false);
    private static readonly HttpClient PrivateAllowedClient = CreateClient(allowPrivateNetwork: true);

    public IEnumerable<AIFunction> CreateFunctions()
    {
        yield return AIFunctionFactory.Create(typeof(WebToolSet).GetMethod(nameof(WebFetch))!, this, "web_fetch", "抓取网页或文本 URL 的内容（只读，自动放行）");
    }

    private static HttpClient CreateClient(bool allowPrivateNetwork)
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(15),
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 5,
            ConnectCallback = allowPrivateNetwork ? null : SafeConnectAsync,
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mochi/0.1");
        client.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/xhtml+xml,text/plain;q=0.9,application/json;q=0.8,*/*;q=0.5");
        return client;
    }

    private static async ValueTask<Stream> SafeConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var host = context.DnsEndPoint.Host;
        var addresses = await Dns.GetHostAddressesAsync(host, cancellationToken).ConfigureAwait(false);
        foreach (var address in addresses)
        {
            if (IsDisallowedAddress(address))
            {
                throw new HttpRequestException($"已阻止访问非公网地址：{address}");
            }
        }

        if (addresses.Length == 0)
        {
            throw new HttpRequestException($"无法解析主机：{host}");
        }

        Exception? lastError = null;
        foreach (var address in addresses)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), cancellationToken).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (Exception ex)
            {
                socket.Dispose();
                lastError = ex;
            }
        }

        throw lastError ?? new HttpRequestException($"无法连接到主机：{host}");
    }

    internal static bool IsDisallowedAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address))
        {
            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = address.GetAddressBytes();
            return bytes[0] switch
            {
                0 => true,
                10 => true,
                100 => bytes[1] is >= 64 and <= 127,
                127 => true,
                169 => bytes[1] == 254,
                172 => bytes[1] is >= 16 and <= 31,
                192 => bytes[1] == 168,
                _ => false,
            };
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (address.Equals(IPAddress.IPv6Any) || address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6Multicast)
            {
                return true;
            }

            var bytes = address.GetAddressBytes();
            // fc00::/7 unique local addresses
            return (bytes[0] & 0xFE) == 0xFC;
        }

        return true;
    }

    public async Task<string> WebFetch([Description("要抓取的 http/https 网址")] string url, [Description("最多返回字符数，500-20000")] int maxChars = 8000, CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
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
        catch (HttpRequestException exception)
        {
            return "错误：抓取失败：" + exception.Message;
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
}
