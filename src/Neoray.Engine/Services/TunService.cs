using System.Net.NetworkInformation;
using System.Runtime.Versioning;
using Neoray.Engine.Models;

namespace Neoray.Engine.Services;

/// <summary>
/// TUN mode helpers: elevation check and post-connect interface verification.
/// Actual tunnel bring-up is performed by sing-box (WinTun + auto_route).
/// </summary>
public sealed class TunService
{
    public bool IsSupported => OperatingSystem.IsWindows();

    /// <summary>
    /// True when the connection mode requested TUN and config includes a tun inbound.
    /// </summary>
    public bool IsEnabled { get; private set; }

    public string? LastInterfaceName { get; private set; }

    public bool IsElevated()
    {
        if (!OperatingSystem.IsWindows())
            return false;

        return IsElevatedWindows();
    }

    [SupportedOSPlatform("windows")]
    private static bool IsElevatedWindows()
    {
        try
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            var principal = new System.Security.Principal.WindowsPrincipal(identity);
            return principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Marks TUN as requested. Throws if not Windows or not elevated.
    /// </summary>
    public bool Enable(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException(
                "TUN mode is only implemented for Windows. WinTun + Administrator elevation are required.");

        if (!IsElevated())
            throw new UnauthorizedAccessException(
                "TUN mode requires Administrator privileges. Restart Neoray as Administrator.");

        LastInterfaceName = string.IsNullOrWhiteSpace(settings.TunInterfaceName)
            ? "neoray-tun"
            : settings.TunInterfaceName;
        IsEnabled = true;
        return true;
    }

    public void Disable()
    {
        IsEnabled = false;
        LastInterfaceName = null;
    }

    /// <summary>
    /// Removes routes/adapters left behind by a sing-box instance that was killed rather than
    /// shut down. A stale WinTun adapter keeps the default route and blackholes all traffic.
    /// </summary>
    public async Task CleanupStaleAsync(string? interfaceName = null, CancellationToken cancellationToken = default)
    {
        if (!OperatingSystem.IsWindows())
            return;

        var name = string.IsNullOrWhiteSpace(interfaceName) ? "neoray-tun" : interfaceName;

        // A core that just shut down cleanly removes its adapter within a moment.
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(3);
        while (FindTunInterface(name, exactOnly: true) is not null && DateTime.UtcNow < deadline)
            await Task.Delay(150, cancellationToken).ConfigureAwait(false);

        if (FindTunInterface(name, exactOnly: true) is null)
            return;

        // Only the routes go. The adapter is never disabled: the next sing-box reopens an adapter
        // with this name, and a disabled one makes it hang ("open interface take too much time").
        await RunNetshAsync($"interface ipv4 delete route 0.0.0.0/0 \"{name}\"", cancellationToken).ConfigureAwait(false);
        await RunNetshAsync($"interface ipv6 delete route ::/0 \"{name}\"", cancellationToken).ConfigureAwait(false);
    }

    private static async Task RunNetshAsync(string arguments, CancellationToken cancellationToken)
    {
        try
        {
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "netsh",
                Arguments = arguments,
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });

            if (process is null)
                return;

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch
        {
            // Best-effort cleanup only.
        }
    }

    /// <summary>
    /// Verifies the TUN adapter appeared after sing-box start.
    /// Retries for a short window because WinTun bring-up can take a moment.
    /// </summary>
    public async Task VerifyInterfaceAsync(
        string? interfaceName = null,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        var name = interfaceName ?? LastInterfaceName ?? "neoray-tun";
        timeout ??= TimeSpan.FromSeconds(12);
        var deadline = DateTime.UtcNow + timeout.Value;

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (FindTunInterface(name) is not null)
                return;

            await Task.Delay(200, cancellationToken).ConfigureAwait(false);
        }

        throw new InvalidOperationException(
            $"TUN interface '{name}' did not come up. Ensure wintun.dll is next to sing-box.exe " +
            "and the process is running as Administrator. Check Tools → Logs for sing-box errors.");
    }

    /// <summary>
    /// Finds our tunnel adapter. Matching is by exact name so an unrelated WinTun adapter
    /// (WireGuard, another client) can never be mistaken for a working Neoray tunnel.
    /// </summary>
    public static NetworkInterface? FindTunInterface(string interfaceName, bool exactOnly = true)
    {
        try
        {
            var all = NetworkInterface.GetAllNetworkInterfaces();
            var exact = all.FirstOrDefault(n =>
                n.OperationalStatus == OperationalStatus.Up &&
                (n.Name.Equals(interfaceName, StringComparison.OrdinalIgnoreCase) ||
                 n.Description.Equals(interfaceName, StringComparison.OrdinalIgnoreCase)));

            if (exact is not null || exactOnly)
                return exact;

            return all.FirstOrDefault(n =>
                n.OperationalStatus == OperationalStatus.Up &&
                n.Description.Contains(interfaceName, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return null;
        }
    }

    public string GetElevationHint() =>
        "TUN mode requires Administrator privileges and wintun.dll beside sing-box.exe.";
}
