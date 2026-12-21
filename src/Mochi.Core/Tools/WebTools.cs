using System.ComponentModel;
using System.Net;
using System.Runtime.InteropServices;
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
            var contentTypeHeader = response.Content.Headers.ContentType;
            var contentType = contentTypeHeader?.MediaType ?? "";
            if (!IsTextMediaType(contentType))
            {
                var lengthNote = response.Content.Headers.ContentLength is { } len ? $"，大小 {len} 字节" : "";
                return $"错误：不支持读取非文本内容（{contentType}{lengthNote}）。";
            }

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

        var bytes = memory.ToArray();
        return DecodeBytes(bytes, content.Headers.ContentType?.CharSet);
    }

    private static bool IsTextMediaType(string mediaType)
    {
        if (string.IsNullOrWhiteSpace(mediaType))
        {
            return true;
        }

        if (mediaType.StartsWith("text/", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return mediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase)
               || mediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase)
               || mediaType.Equals("application/xml", StringComparison.OrdinalIgnoreCase)
               || mediaType.EndsWith("+xml", StringComparison.OrdinalIgnoreCase)
               || mediaType.Equals("application/javascript", StringComparison.OrdinalIgnoreCase)
               || mediaType.Equals("application/x-javascript", StringComparison.OrdinalIgnoreCase)
               || mediaType.Equals("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase);
    }

    private static string DecodeBytes(byte[] bytes, string? charSet)
    {
        if (bytes.Length == 0)
        {
            return "";
        }

        var normalized = (charSet ?? "").Trim().Trim('"').ToLowerInvariant();
        if (normalized.Length > 0)
        {
            var codePage = normalized switch
            {
                "gbk" or "gb2312" or "cp936" or "ms936" or "csgb2312" => 936u,
                "gb18030" => 54936u,
                "big5" or "cp950" or "csbig5" => 950u,
                "shift_jis" or "shift-jis" or "sjis" or "cp932" => 932u,
                "euc-kr" or "ks_c_5601-1987" or "cp949" => 949u,
                _ => 0u,
            };
            if (codePage != 0)
            {
                var decoded = DecodeWindowsCodePage(bytes, codePage);
                if (decoded is not null)
                {
                    return decoded;
                }
            }

            try
            {
                return Encoding.GetEncoding(normalized).GetString(bytes);
            }
            catch (ArgumentException)
            {
            }
        }

        return Encoding.UTF8.GetString(bytes);
    }

    private static string? DecodeWindowsCodePage(byte[] bytes, uint codePage)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        var charCount = MultiByteToWideChar(codePage, 0, bytes, bytes.Length, null, 0);
        if (charCount <= 0)
        {
            return null;
        }

        var buffer = new char[charCount];
        var written = MultiByteToWideChar(codePage, 0, bytes, bytes.Length, buffer, charCount);
        return written > 0 ? new string(buffer, 0, written) : null;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int MultiByteToWideChar(uint codePage, uint dwFlags, byte[] lpMultiByteStr, int cbMultiByte, char[]? lpWideCharStr, int cchWideChar);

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
            handler.UseProxy = false;
            handler.ConnectCallback = NetworkGuard.ConnectPublicOnlyAsync;
        }

        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mochi/1.0");
        return client;
    }
}
