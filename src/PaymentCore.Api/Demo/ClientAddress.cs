using System.Net;
using System.Net.Sockets;

namespace PaymentCore.Api.Demo;

/// <summary>Works out which visitor a request belongs to, for rate limiting only.</summary>
internal static class ClientAddress
{
    /// <summary>
    /// The visitor's rate-limit key. IPv4 per address. IPv6 per /64, because one
    /// subscriber usually owns a whole /64 and can rotate addresses inside it.
    /// </summary>
    public static string KeyOf(HttpContext context, string header)
    {
        var address = Resolve(context, header);
        if (!IPAddress.TryParse(address, out var ip))
        {
            return address;
        }

        if (ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }

        if (ip.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return ip.ToString();
        }

        var bytes = ip.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return new IPAddress(bytes) + "/64";
    }

    private static string Resolve(HttpContext context, string header)
    {
        if (header.Length > 0
            && context.Request.Headers.TryGetValue(header, out var value)
            && !string.IsNullOrWhiteSpace(value))
        {
            // In a list header such as X-Forwarded-For the last entry is the one
            // the nearest proxy appended; everything before it is client-supplied.
            return value.ToString().Split(',')[^1].Trim();
        }

        return context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    }
}
