using System.Buffers.Binary;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using Neoray.Engine.Models;
using Neoray.Engine.Services;

namespace Neoray.Engine.Safeguard;

/// <summary>
/// Leak probes. Each one looks at what an ordinary app on this machine would do —
/// which interface the OS routes it through, what a STUN server sees, which DNS resolvers
/// actually receive the queries — rather than at Neoray's own configuration.
/// </summary>
public sealed class LeakTester
{
    public sealed record RouteResult(IPAddress? LocalAddress, string? InterfaceName, bool Unreachable);

    /// <summary>
    /// Asks the OS which local address it would use to reach <paramref name="target"/>.
    /// A UDP "connect" only consults the routing table; no packet is sent.
    /// </summary>
    public static RouteResult ProbeRoute(IPAddress target)
    {
        try
        {
            using var s = new Socket(target.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
            s.Connect(new IPEndPoint(target, 53));
            var local = (s.LocalEndPoint as IPEndPoint)?.Address;
            return new RouteResult(local, local is null ? null : FindInterfaceName(local), false);
        }
        catch (SocketException)
        {
            return new RouteResult(null, null, true);
        }
    }

    private static string? FindInterfaceName(IPAddress address)
    {
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            try
            {
                if (nic.GetIPProperties().UnicastAddresses.Any(u => u.Address.Equals(address)))
                    return nic.Name;
            }
            catch
            {
                // skip adapters that refuse to report
            }
        }

        return null;
    }

    /// <summary>True when a physical adapter has a global (internet-routable) IPv6 address.</summary>
    public static bool HasGlobalIpv6(string? excludeInterface)
    {
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up ||
                nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                (excludeInterface is not null && nic.Name.Equals(excludeInterface, StringComparison.OrdinalIgnoreCase)))
                continue;

            try
            {
                if (nic.GetIPProperties().UnicastAddresses.Any(u =>
                        u.Address.AddressFamily == AddressFamily.InterNetworkV6 &&
                        !u.Address.IsIPv6LinkLocal && !u.Address.IsIPv6SiteLocal &&
                        !u.Address.IsIPv6UniqueLocal && !IPAddress.IsLoopback(u.Address)))
                    return true;
            }
            catch
            {
                // ignore
            }
        }

        return false;
    }

    /// <summary>
    /// STUN binding request from a plain OS socket — the same path a browser's WebRTC takes.
    /// Returns the public IP the STUN server saw, or null if UDP did not get through.
    /// </summary>
    public static async Task<IPAddress?> StunMappedAddressAsync(CancellationToken cancellationToken = default)
    {
        foreach (var (host, port) in new[] { ("stun.l.google.com", 19302), ("stun.cloudflare.com", 3478) })
        {
            try
            {
                var addresses = await Dns.GetHostAddressesAsync(host, AddressFamily.InterNetwork, cancellationToken)
                    .ConfigureAwait(false);
                if (addresses.Length == 0)
                    continue;

                using var udp = new UdpClient(AddressFamily.InterNetwork);
                var request = BuildStunRequest(out var txId);
                await udp.SendAsync(request, new IPEndPoint(addresses[0], port), cancellationToken).ConfigureAwait(false);

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(3));
                var response = await udp.ReceiveAsync(timeout.Token).ConfigureAwait(false);
                var mapped = ParseStunResponse(response.Buffer, txId);
                if (mapped is not null)
                    return mapped;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // try next server
            }
        }

        return null;
    }

    public static byte[] BuildStunRequest(out byte[] transactionId)
    {
        var msg = new byte[20];
        BinaryPrimitives.WriteUInt16BigEndian(msg.AsSpan(0), 0x0001); // Binding Request
        BinaryPrimitives.WriteUInt16BigEndian(msg.AsSpan(2), 0);      // length
        BinaryPrimitives.WriteUInt32BigEndian(msg.AsSpan(4), 0x2112A442); // magic cookie
        transactionId = RandomNumberGenerator.GetBytes(12);
        transactionId.CopyTo(msg, 8);
        return msg;
    }

    /// <summary>Extracts XOR-MAPPED-ADDRESS (or MAPPED-ADDRESS) from a Binding Success Response.</summary>
    public static IPAddress? ParseStunResponse(byte[] data, byte[] transactionId)
    {
        if (data.Length < 20 || BinaryPrimitives.ReadUInt16BigEndian(data) != 0x0101)
            return null;
        if (!data.AsSpan(8, 12).SequenceEqual(transactionId))
            return null;

        var length = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(2));
        var end = Math.Min(data.Length, 20 + length);
        var offset = 20;
        IPAddress? plain = null;

        while (offset + 4 <= end)
        {
            var type = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset));
            var len = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset + 2));
            var value = offset + 4;
            if (value + len > end)
                break;

            // value: reserved(1) family(1) port(2) address(4|16)
            if (len >= 8 && data[value + 1] == 0x01)
            {
                var addr = data.AsSpan(value + 4, 4).ToArray();
                if (type == 0x0020) // XOR-MAPPED-ADDRESS
                {
                    addr[0] ^= 0x21; addr[1] ^= 0x12; addr[2] ^= 0xA4; addr[3] ^= 0x42;
                    return new IPAddress(addr);
                }

                if (type == 0x0001) // MAPPED-ADDRESS
                    plain = new IPAddress(addr);
            }

            offset = value + ((len + 3) & ~3);
        }

        return plain;
    }

    public sealed record DnsLeakResult(bool Ran, IReadOnlyList<(string Ip, string? CountryCode, string? Isp)> Resolvers, string? Error);

    /// <summary>
    /// Makes the system resolver look up unique names under bash.ws, then asks bash.ws which
    /// resolvers it saw. The lookups go through the OS exactly like any app's would.
    /// </summary>
    public static async Task<DnsLeakResult> DnsLeakTestAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        try
        {
            using var client = ConnectivityService.CreateClient(settings, throughCore: true, TimeSpan.FromSeconds(10));
            var id = (await client.GetStringAsync("https://bash.ws/id", cancellationToken).ConfigureAwait(false)).Trim();
            if (string.IsNullOrEmpty(id) || id.Any(ch => !char.IsLetterOrDigit(ch)))
                return new DnsLeakResult(false, [], "bash.ws returned no test id");

            var lookups = Enumerable.Range(1, 6).Select(async i =>
            {
                try
                {
                    await Dns.GetHostAddressesAsync($"{i}.{id}.bash.ws", cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    // NXDOMAIN is expected: the query reaching bash.ws is what matters.
                }
            });
            await Task.WhenAll(lookups).ConfigureAwait(false);
            await Task.Delay(1000, cancellationToken).ConfigureAwait(false);

            var json = await client.GetStringAsync($"https://bash.ws/dnsleak/test/{id}?json", cancellationToken)
                .ConfigureAwait(false);
            return new DnsLeakResult(true, ParseBashWs(json), null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new DnsLeakResult(false, [], ConnectivityService.Unwrap(ex).Message);
        }
    }

    public static IReadOnlyList<(string Ip, string? CountryCode, string? Isp)> ParseBashWs(string json)
    {
        var list = new List<(string, string?, string?)>();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
            return list;

        foreach (var e in doc.RootElement.EnumerateArray())
        {
            if (!e.TryGetProperty("type", out var t) || t.GetString() != "dns")
                continue;
            var ip = e.TryGetProperty("ip", out var i) ? i.GetString() : null;
            if (string.IsNullOrEmpty(ip))
                continue;
            var cc = e.TryGetProperty("country", out var c) ? c.GetString() : null;
            var isp = e.TryGetProperty("asn", out var a) ? a.GetString() : null;
            list.Add((ip, cc?.ToUpperInvariant(), isp));
        }

        return list;
    }
}
