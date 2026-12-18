using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using Neoray.Protocols.Models;
using ProtocolType = Neoray.Protocols.Models.ProtocolType;

namespace Neoray.Engine.Carriers;

/// <summary>
/// A tunnel that runs outside sing-box (OpenVPN, a Windows VPN) and carries its traffic.
/// It comes up without taking the default route; sing-box then sends the "proxy" traffic out
/// through its adapter. So Proxy and TUN mode, routing rules, the kill switch, traffic stats and
/// Safeguard work the same as for any other server.
/// </summary>
public interface ICarrier : IAsyncDisposable
{
    /// <summary>"OpenVPN", "L2TP/IPsec"…: for messages.</summary>
    string Label { get; }

    Task<CarrierLink> ConnectAsync(ProxyProfile profile, IReadOnlyList<string> serverIps, CancellationToken cancellationToken);

    Task DisconnectAsync();

    /// <summary>Log lines, for the Logs page.</summary>
    event EventHandler<string>? Output;

    /// <summary>The tunnel went down on its own after it was up.</summary>
    event EventHandler<string>? Dropped;
}

/// <param name="InterfaceName">Adapter sing-box binds the proxy outbound to.</param>
/// <param name="ExecutablePath">Process that talks to the server (kill switch, TUN bypass); null for Windows VPNs.</param>
public sealed record CarrierLink(string InterfaceName, int InterfaceIndex, string LocalAddress, string? ExecutablePath);

public static class CarrierFactory
{
    public static ICarrier Create(ProxyProfile profile, Services.PathsService paths) => profile.Type switch
    {
        ProtocolType.OpenVPN => new OpenVpnCarrier(paths),
        ProtocolType.L2TP or ProtocolType.IKEv2 or ProtocolType.SSTP or ProtocolType.PPTP => new WindowsVpnCarrier(),
        _ => throw new NotSupportedException($"{profile.Type} does not run as a separate tunnel."),
    };
}

/// <summary>Adapter lookups, the fallback route, and running small Windows tools.</summary>
internal static class CarrierNet
{
    /// <summary>Route metric for the tunnel's own default route: high enough that nothing uses it unasked.</summary>
    private const int FallbackMetric = 9000;

    public static (string Name, int Index)? FindByAddress(string address)
    {
        if (!IPAddress.TryParse(address, out var ip))
            return null;
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            var props = nic.GetIPProperties();
            if (props.UnicastAddresses.Any(u => u.Address.Equals(ip)))
                return (nic.Name, IndexOf(nic, props));
        }
        return null;
    }

    public static (string Name, int Index, string Address)? FindByName(string name)
    {
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (!nic.Name.Equals(name, StringComparison.OrdinalIgnoreCase) || nic.OperationalStatus != OperationalStatus.Up)
                continue;
            var props = nic.GetIPProperties();
            var v4 = props.UnicastAddresses.FirstOrDefault(u => u.Address.AddressFamily == AddressFamily.InterNetwork);
            if (v4 is not null)
                return (nic.Name, IndexOf(nic, props), v4.Address.ToString());
        }
        return null;
    }

    public static bool IsUp(string name) =>
        NetworkInterface.GetAllNetworkInterfaces().Any(n =>
            n.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && n.OperationalStatus == OperationalStatus.Up);

    private static int IndexOf(NetworkInterface nic, IPInterfaceProperties props)
    {
        try { return props.GetIPv4Properties()?.Index ?? 0; }
        catch (NetworkInformationException) { return 0; }
    }

    /// <summary>
    /// The tunnel came up without a default route (on purpose). Windows only lets a socket bound
    /// to an adapter use that adapter's routes, so give it one, with a metric nothing else picks.
    /// </summary>
    public static async Task AddFallbackRouteAsync(int interfaceIndex, CancellationToken ct)
    {
        if (interfaceIndex <= 0)
            return;
        var (code, output) = await RunAsync("netsh.exe",
            $"interface ipv4 add route 0.0.0.0/0 interface={interfaceIndex} nexthop=0.0.0.0 metric={FallbackMetric} store=active",
            TimeSpan.FromSeconds(10), ct).ConfigureAwait(false);
        // "already exists" is fine (a reconnect on the same adapter).
        if (code != 0 && !output.Contains("exist", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(output.Contains("elevation", StringComparison.OrdinalIgnoreCase)
                                                || output.Contains("administrator", StringComparison.OrdinalIgnoreCase)
                ? "Neoray needs to run as administrator for this kind of server."
                : $"Couldn't route through the tunnel: {output}");
    }

    public static async Task RemoveFallbackRouteAsync(int interfaceIndex)
    {
        if (interfaceIndex <= 0)
            return;
        try
        {
            await RunAsync("netsh.exe", $"interface ipv4 delete route 0.0.0.0/0 interface={interfaceIndex} nexthop=0.0.0.0 store=active",
                TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
            // The adapter is usually gone already, and its routes with it.
        }
    }

    /// <summary>Runs a tool, optionally feeding it <paramref name="stdin"/>; returns exit code and combined output.</summary>
    public static async Task<(int Code, string Output)> RunAsync(string exe, string args, TimeSpan timeout, CancellationToken ct,
        string? stdin = null)
    {
        var psi = new ProcessStartInfo(exe, args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = stdin is not null,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"Could not start {exe}.");
        if (stdin is not null)
        {
            await p.StandardInput.WriteAsync(stdin).ConfigureAwait(false);
            p.StandardInput.Close();
        }
        var outTask = p.StandardOutput.ReadToEndAsync(ct);
        var errTask = p.StandardError.ReadToEndAsync(ct);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            await p.WaitForExitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(entireProcessTree: true); } catch { /* gone */ }
            ct.ThrowIfCancellationRequested();
            throw new TimeoutException($"{Path.GetFileName(exe)} did not finish in {timeout.TotalSeconds:0} s.");
        }
        var text = (await outTask.ConfigureAwait(false)) + (await errTask.ConfigureAwait(false));
        return (p.ExitCode, text.Trim());
    }
}
