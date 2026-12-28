using System.Net;
using System.Net.Sockets;
using Neoray.Protocols.Models;

namespace Neoray.Engine.Services;

/// <summary>
/// The server's IP, looked up before the tunnel exists: once it is up, a chained Xray's lookup of its
/// own server would have to travel through itself.
/// </summary>
public static class ServerAddress
{
    public static async Task<IReadOnlyList<string>> ResolveAsync(string host, CancellationToken ct = default)
    {
        if (IPAddress.TryParse(host.Trim('[', ']'), out var literal))
            return [literal.ToString()];

        IPAddress[] addrs;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(8));
            addrs = await Dns.GetHostAddressesAsync(host, cts.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new InvalidOperationException($"Could not resolve server address '{host}'.", ex);
        }

        // IPv4 first: the tunnel rejects IPv6 unless IPv6 tunneling is on.
        var list = addrs.OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1)
            .Select(a => a.ToString()).Distinct().ToList();
        if (list.Count == 0)
            throw new InvalidOperationException($"Server address '{host}' has no IP.");
        return list;
    }

    /// <summary>Dial the resolved IP but keep presenting the original name (SNI, Host header).</summary>
    public static void Pin(ProxyProfile profile, IReadOnlyList<string> ips)
    {
        var host = profile.Address;
        if (IPAddress.TryParse(host.Trim('[', ']'), out _))
            return;
        if (string.IsNullOrWhiteSpace(profile.Sni))
            profile.Sni = host;
        var net = (profile.Network ?? "tcp").ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(profile.Host) && net is "ws" or "websocket" or "h2" or "http" or "xhttp" or "splithttp" or "httpupgrade")
            profile.Host = host;
        profile.Address = ips[0];
    }

    /// <summary>
    /// A loopback port free for TCP and UDP: Xray's SOCKS port opens both, and one that only TCP can
    /// have (5353, taken by mDNS) keeps Xray from starting.
    /// </summary>
    public static int FreeLoopbackPort()
    {
        for (var attempt = 0; ; attempt++)
        {
            var tcp = new TcpListener(IPAddress.Loopback, 0);
            tcp.Start();
            try
            {
                var port = ((IPEndPoint)tcp.LocalEndpoint).Port;
                using var udp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, System.Net.Sockets.ProtocolType.Udp);
                udp.Bind(new IPEndPoint(IPAddress.Loopback, port));
                return port;
            }
            catch (SocketException) when (attempt < 20)
            {
                // the UDP side is taken: another one
            }
            finally
            {
                tcp.Stop();
            }
        }
    }
}
