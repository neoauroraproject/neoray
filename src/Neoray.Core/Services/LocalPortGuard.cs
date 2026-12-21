using System.Net;
using System.Net.Sockets;
using Neoray.Engine.Models;

namespace Neoray.Engine.Services;

/// <summary>
/// Moves Neoray's local listening ports off ports Windows will not let it open. Hyper-V, WSL and
/// Docker reserve whole TCP ranges (see "netsh int ipv4 show excludedportrange protocol=tcp"),
/// and those ranges move after a reboot; a reserved port fails with "access forbidden" and the
/// core exits before it is ready.
/// </summary>
public static class LocalPortGuard
{
    /// <summary>Where a replacement port search starts (the v2rayN-style 10808 block).</summary>
    private const int SearchFrom = 10808;

    /// <summary>
    /// Checks the mixed, HTTP, SOCKS and Clash API ports and replaces each one that cannot be bound.
    /// A port that is merely busy is left alone while <paramref name="ownCoreRunning"/> (it is
    /// ours: the core being replaced still holds it). Returns "old→new" for each moved port.
    /// </summary>
    public static IReadOnlyList<string> EnsureBindable(AppSettings settings, bool ownCoreRunning)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var address = settings.AllowLan ? IPAddress.Any : IPAddress.Loopback;
        var moved = new List<string>();
        var taken = new HashSet<int>();

        int Check(int port, string name)
        {
            if (port <= 0)
                return port;
            var state = Probe(address, port);
            var usable = state == PortState.Free || state == PortState.Busy && ownCoreRunning;
            if (usable && taken.Add(port))
                return port;

            var replacement = FindFree(address, taken);
            taken.Add(replacement);
            moved.Add($"{name} {port}→{replacement}");
            return replacement;
        }

        settings.MixedPort = Check(settings.MixedPort, "mixed");
        settings.HttpPort = Check(settings.HttpPort, "http");
        settings.SocksPort = Check(settings.SocksPort, "socks");
        if (settings.ClashApiPort > 0)
            settings.ClashApiPort = Check(settings.ClashApiPort, "api");
        return moved;
    }

    private enum PortState { Free, Busy, Forbidden }

    private static PortState Probe(IPAddress address, int port)
    {
        try
        {
            var listener = new TcpListener(address, port);
            listener.Start();
            listener.Stop();
            return PortState.Free;
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AddressAlreadyInUse)
        {
            return PortState.Busy;
        }
        catch (SocketException)
        {
            // AccessDenied (WSAEACCES): inside an excluded range, or blocked by policy.
            return PortState.Forbidden;
        }
    }

    private static int FindFree(IPAddress address, HashSet<int> taken)
    {
        for (var port = SearchFrom; port < SearchFrom + 2000; port++)
        {
            if (!taken.Contains(port) && Probe(address, port) == PortState.Free)
                return port;
        }

        // Every port in the block is reserved or busy: let Windows pick one.
        var l = new TcpListener(address, 0);
        l.Start();
        try { return ((IPEndPoint)l.LocalEndpoint).Port; }
        finally { l.Stop(); }
    }
}
