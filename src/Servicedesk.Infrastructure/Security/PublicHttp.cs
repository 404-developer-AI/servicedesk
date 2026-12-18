using System.Net;
using System.Net.Sockets;

namespace Servicedesk.Infrastructure.Security;

/// For requests to an address that a user typed. Only public internet
/// addresses on https are reached, never this server or its network.
public static class PublicHttp
{
    /// The check sits on the connection itself: the address that was checked
    /// is the address that is used, so a DNS answer can't change in between.
    /// Redirects are off, the caller checks and follows each one itself.
    public static SocketsHttpHandler CreateHandler() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        AutomaticDecompression = DecompressionMethods.All,
        ConnectTimeout = TimeSpan.FromSeconds(5),
        PooledConnectionLifetime = TimeSpan.FromMinutes(1),
        ConnectCallback = async (context, ct) =>
        {
            var found = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, ct);
            // One internal address among them is reason enough to refuse.
            if (found.Length == 0 || !found.All(IsPublic)) throw new HttpRequestException("This address is not on the public internet.");
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(found, context.DnsEndPoint.Port, ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        },
    };

    public static bool IsAllowed(Uri uri)
        => uri is { IsAbsoluteUri: true, Scheme: "https", IsDefaultPort: true, UserInfo.Length: 0 } && uri.Host.Length > 0
           && (!IPAddress.TryParse(uri.Host.Trim('[', ']'), out var ip) || IsPublic(ip));

    public static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
            return Global6.Contains(address) && !Reserved6.Any(n => n.Contains(address));
        return address.AddressFamily == AddressFamily.InterNetwork && !Reserved4.Any(n => n.Contains(address));
    }

    private static readonly IPNetwork[] Reserved4 = new[]
    {
        "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16", "172.16.0.0/12", "192.0.0.0/24", "192.0.2.0/24",
        "192.88.99.0/24", "192.168.0.0/16", "198.18.0.0/15", "198.51.100.0/24", "203.0.113.0/24", "224.0.0.0/4", "240.0.0.0/4",
    }.Select(n => IPNetwork.Parse(n)).ToArray();

    private static readonly IPNetwork Global6 = IPNetwork.Parse("2000::/3");

    // Documentation, and the tunnels that carry an IPv4 address inside.
    private static readonly IPNetwork[] Reserved6 = new[] { "2001::/23", "2001:db8::/32", "2002::/16", "3fff::/20" }
        .Select(n => IPNetwork.Parse(n)).ToArray();
}
