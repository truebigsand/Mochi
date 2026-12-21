using System.Net;
using System.Net.Sockets;

namespace Mochi.Core.Security;

public static class NetworkGuard
{
    public static async ValueTask<Stream> ConnectPublicOnlyAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var host = context.DnsEndPoint.Host;
        var addresses = await Dns.GetHostAddressesAsync(host, cancellationToken).ConfigureAwait(false);
        if (addresses.Length == 0)
        {
            throw new HttpRequestException($"无法解析主机：{host}");
        }

        foreach (var address in addresses)
        {
            if (IsDisallowedAddress(address))
            {
                throw new HttpRequestException($"已阻止访问非公网地址：{address}");
            }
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

    public static bool IsDisallowedAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address))
        {
            return true;
        }

        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return bytes[0] switch
            {
                0 => true,
                10 => true,
                100 => bytes[1] >= 64 && bytes[1] <= 127,
                127 => true,
                169 => bytes[1] == 254,
                172 => bytes[1] >= 16 && bytes[1] <= 31,
                192 => bytes[1] == 168 || (bytes[1] == 0 && bytes[2] == 0) || (bytes[1] == 0 && bytes[2] == 2),
                198 => bytes[1] is 18 or 19 || (bytes[1] == 51 && bytes[2] == 100),
                203 => bytes[1] == 0 && bytes[2] == 113,
                >= 224 => true,
                _ => false,
            };
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (address.Equals(IPAddress.IPv6Any) || address.Equals(IPAddress.IPv6Loopback))
            {
                return true;
            }

            if (address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.IsIPv6Multicast)
            {
                return true;
            }

            // IPv4-compatible ::/96、Teredo 2001::/32、Benchmarking 2001:2::/48、ORCHID 2001:10::/28 & 2001:20::/28
            if (bytes[0] == 0 && bytes[1] == 0 && bytes[2] == 0 && bytes[3] == 0
                && bytes[4] == 0 && bytes[5] == 0 && bytes[6] == 0 && bytes[7] == 0
                && bytes[8] == 0 && bytes[9] == 0 && bytes[10] == 0 && bytes[11] == 0)
            {
                return true;
            }

            if (bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] == 0x00
                && (bytes[3] == 0x00
                    || (bytes[3] == 0x02 && bytes[4] == 0x00 && bytes[5] == 0x00)
                    || (bytes[3] & 0xF0) == 0x10
                    || (bytes[3] & 0xF0) == 0x20))
            {
                return true;
            }

            // IPv6 ULA fc00::/7、NAT64 64:ff9b::/96 & 64:ff9b:1::/48、6to4 2002::/16、文档 2001:db8::/32、discard 100::/64
            if ((bytes[0] & 0xFE) == 0xFC)
            {
                return true;
            }

            if (bytes[0] == 0x00 && bytes[1] == 0x64 && bytes[2] == 0xFF && bytes[3] == 0x9B)
            {
                if (bytes[4] == 0x00 && bytes[5] == 0x01)
                {
                    return true;
                }

                var isWellKnownPrefix = true;
                for (var i = 4; i < 12; i++)
                {
                    if (bytes[i] != 0)
                    {
                        isWellKnownPrefix = false;
                        break;
                    }
                }

                if (isWellKnownPrefix)
                {
                    return true;
                }
            }

            if (bytes[0] == 0x20 && bytes[1] == 0x02)
            {
                return true;
            }

            if (bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] == 0x0D && bytes[3] == 0xB8)
            {
                return true;
            }

            if (bytes[0] == 0x01 && bytes[1] == 0x00
                && bytes[2] == 0 && bytes[3] == 0 && bytes[4] == 0 && bytes[5] == 0 && bytes[6] == 0 && bytes[7] == 0)
            {
                return true;
            }

            return false;
        }

        return true;
    }

    public static bool IsHttpOrHttps(string? raw, out Uri? uri)
    {
        if (Uri.TryCreate(raw?.Trim(), UriKind.Absolute, out var parsed)
            && parsed.Scheme is "http" or "https")
        {
            uri = parsed;
            return true;
        }

        uri = null;
        return false;
    }
}
