using System.Net;
using Neoray.Engine.Models;
using Neoray.Engine.Services;

namespace Neoray.Engine.Safeguard;

/// <summary>
/// Safeguard: after a connection comes up, find out where the tunnel really exits, make Windows
/// agree with that location, prove nothing leaks around the tunnel, and keep watching.
/// Every system change is journaled and undone on disconnect (or on the next start after a crash).
/// </summary>
public sealed class SafeguardService : IAsyncDisposable
{
    private static readonly TimeSpan HomeCacheTtl = TimeSpan.FromMinutes(15);

    private readonly GeoLocator _geo;
    private readonly SafeguardJournal _journal;
    private readonly SystemGeoSync? _sync;
    private readonly KillSwitch? _killSwitch;
    private readonly SemaphoreSlim _runGate = new(1, 1);

    /// <summary>Guards system changes, the monitor and the two fields below.</summary>
    private readonly object _sessionLock = new();

    /// <summary>
    /// Changes on every connect and disconnect. A pass that started in an earlier session must not
    /// touch the system any more: it would undo the restore that disconnecting just did.
    /// </summary>
    private int _session;

    /// <summary>Exit time zone (IANA) the monitor keeps in place; null when not synced.</summary>
    private string? _heldTimeZone;

    private CancellationTokenSource? _monitorCts;
    private GeoVerdict? _home;
    private DateTimeOffset _homeAt;

    public SafeguardService(PathsService paths, GeoLocator geo)
    {
        _geo = geo;
        _journal = new SafeguardJournal(Path.Combine(paths.Data, "safeguard-journal.json"));
        if (OperatingSystem.IsWindows())
        {
            _sync = new SystemGeoSync(_journal);
            _killSwitch = new KillSwitch();
        }
    }

    public SafeguardReport? LastReport { get; private set; }

    public bool KillSwitchActive => _killSwitch?.IsActive == true;

    /// <summary>Fresh report (after a run, or after the monitor re-checked).</summary>
    public event EventHandler<SafeguardReport>? ReportUpdated;

    /// <summary>Something changed that the user must know about right away.</summary>
    public event EventHandler<string>? Alert;

    /// <summary>Undo leftovers from a session that ended in a crash. Call once at startup.</summary>
    public void RecoverFromCrash()
    {
        if (OperatingSystem.IsWindows())
            _sync!.Restore();
    }

    /// <summary>The real (pre-tunnel) connection as last measured, if known.</summary>
    public GeoVerdict? Home => _home;

    /// <summary>
    /// Measures the real connection now (startup / while disconnected) and caches it for the
    /// leak comparisons. Never call while a tunnel is up: it would measure the tunnel.
    /// </summary>
    public async Task<GeoVerdict> DetectHomeAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        var home = await _geo.LocateAsync(settings, throughCore: false, TimeSpan.FromSeconds(6), cancellationToken)
            .ConfigureAwait(false);
        if (home.Success)
        {
            _home = home;
            _homeAt = DateTimeOffset.UtcNow;
        }

        return home;
    }

    /// <summary>
    /// Records the real (pre-tunnel) IP and location so later checks can tell "exit IP" from
    /// "my own IP". Must run before the core starts. Best effort: failures are not fatal.
    /// </summary>
    public async Task CaptureHomeAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        if (!settings.SafeguardEnabled)
            return;
        if (_home is { Success: true } && DateTimeOffset.UtcNow - _homeAt < HomeCacheTtl)
            return;

        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(5));
            var home = await _geo.LocateAsync(settings, throughCore: false, TimeSpan.FromSeconds(4), cts.Token)
                .ConfigureAwait(false);
            if (home.Success)
            {
                _home = home;
                _homeAt = DateTimeOffset.UtcNow;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // timed out: keep whatever we had
        }
    }

    /// <summary>
    /// Called at the start of every connect: stops the previous session's monitor and, for a
    /// PROXY connection, drops a kill switch left from an earlier TUN session.
    /// </summary>
    private IReadOnlyList<string>? _tunCoreExes;
    private IReadOnlyList<string> _allowedServers = [];

    public void PrepareForConnect(bool tun)
    {
        EndSession(restore: false);
        if (!tun)
            _killSwitch?.Release();
    }

    /// <summary>TUN only. Installs the kill switch once the tunnel adapter exists.</summary>
    public bool EngageKillSwitch(AppSettings settings, string coreExePath) =>
        EngageKillSwitch(settings, [coreExePath]);

    /// <summary>TUN only, every core that dials the server (sing-box, plus Xray when chained).</summary>
    public bool EngageKillSwitch(AppSettings settings, IReadOnlyList<string> coreExePaths,
        IReadOnlyList<string>? allowedServers = null)
    {
        _tunCoreExes = coreExePaths;
        _allowedServers = allowedServers ?? [];
        if (!settings.SafeguardEnabled || !settings.SafeguardKillSwitch || !OperatingSystem.IsWindows())
            return false;

        var ok = _killSwitch!.Engage(coreExePaths, settings.TunInterfaceName, settings.AllowLan || !settings.TunDisablePrivateBypass,
            _allowedServers);
        if (!ok)
            Alert?.Invoke(this, $"Kill switch could not be enabled: {_killSwitch.LastError}");
        return ok;
    }

    /// <summary>
    /// Turns the kill switch on or off for a running TUN session (the quick toggle on Home).
    /// Returns whether it is active afterwards.
    /// </summary>
    public bool SetKillSwitchLive(bool on, AppSettings settings, string coreExePath, bool tunConnected)
    {
        if (!on)
        {
            _killSwitch?.Release();
            return false;
        }

        // The live session may run a chained Xray next to sing-box; keep it allowed.
        var exes = _tunCoreExes is { } known && known.Contains(coreExePath, StringComparer.OrdinalIgnoreCase)
            ? known
            : [coreExePath];
        return tunConnected && EngageKillSwitch(settings, exes, _allowedServers);
    }

    /// <summary>
    /// Full pass: locate exit, sync the system, run leak tests, publish the report and start
    /// the monitor. Safe to call again (the monitor calls it when the exit IP changes).
    /// </summary>
    public async Task<SafeguardReport?> RunAsync(AppSettings settings, bool tun, CancellationToken cancellationToken = default)
    {
        if (!settings.SafeguardEnabled)
            return null;

        var session = Volatile.Read(ref _session);
        await _runGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var report = await BuildReportAsync(settings, tun, session, cancellationToken).ConfigureAwait(false);
            lock (_sessionLock)
            {
                if (report is null || session != _session)
                    return null;
                LastReport = report;
                StartMonitor(settings, tun);
            }

            ReportUpdated?.Invoke(this, report);

            if (report.Checks.FirstOrDefault(c => c.Id == "exit-ip") is { Status: CheckStatus.Fail } leak)
                Alert?.Invoke(this, leak.Detail);

            return report;
        }
        finally
        {
            _runGate.Release();
        }
    }

    /// <summary>Normal disconnect: stop watching, drop the kill switch, restore the system.</summary>
    public Task DeactivateAsync()
    {
        _killSwitch?.Release();
        EndSession(restore: true);
        return Task.CompletedTask;
    }

    private void EndSession(bool restore)
    {
        lock (_sessionLock)
        {
            _session++;
            _heldTimeZone = null;
            StopMonitor();
            if (!restore)
                return;
            if (OperatingSystem.IsWindows())
                _sync!.Restore();
            LastReport = null;
        }
    }

    /// <summary>
    /// The core died on its own. The kill switch deliberately stays up so nothing falls back to
    /// the real connection; the user restores traffic by reconnecting or disconnecting.
    /// </summary>
    public void OnCoreCrashed()
    {
        StopMonitor();
        if (KillSwitchActive)
            Alert?.Invoke(this, "Connection dropped. Kill switch is blocking internet traffic so your real IP is not exposed. Reconnect, or Disconnect to restore normal internet.");
    }

    // ── Report ───────────────────────────────────────────────────────────────

    /// <summary>Null when the session ended while the exit was being located.</summary>
    private async Task<SafeguardReport?> BuildReportAsync(AppSettings settings, bool tun, int session, CancellationToken ct)
    {
        var checks = new List<SafeguardCheck>();
        var exit = await _geo.LocateAsync(settings, throughCore: true, cancellationToken: ct).ConfigureAwait(false);
        var home = _home;

        AddExitChecks(checks, exit, home);

        // System sync. Only when the exit location is trustworthy: syncing to a wrong guess
        // would create the very inconsistency we are trying to remove.
        string? appliedTz = null;
        var trusted = exit.Success && exit.Confidence >= 0.6 && !IsIran(exit.CountryCode);
        if (OperatingSystem.IsWindows())
        {
            lock (_sessionLock)
            {
                if (session != _session)
                    return null;

                var sync = _sync!;
                if (!settings.SafeguardSyncTimezone)
                    _heldTimeZone = null;
                var exitTzWin = SystemGeoSync.ToWindowsTimeZone(exit.TimeZone);

                if (settings.SafeguardSyncTimezone && trusted && exitTzWin is not null)
                {
                    appliedTz = sync.ApplyTimeZone(exit.TimeZone);
                    _heldTimeZone = exit.TimeZone;
                    checks.Add(appliedTz is not null
                        ? new("timezone", "Time zone", CheckStatus.Pass, $"System time zone set to {appliedTz} ({exit.TimeZone}).")
                        : new("timezone", "Time zone", CheckStatus.Warn, $"Could not switch time zone to {exit.TimeZone}. Websites can compare your clock with your IP."));
                }
                else if (exitTzWin is not null)
                {
                    var current = SystemGeoSync.CurrentTimeZoneId;
                    checks.Add(string.Equals(current, exitTzWin, StringComparison.OrdinalIgnoreCase)
                        ? new("timezone", "Time zone", CheckStatus.Pass, $"System time zone matches the exit ({current}).")
                        : new("timezone", "Time zone", CheckStatus.Warn, $"System time zone {current} does not match the exit ({exit.TimeZone}). Websites can compare the two."));
                }
                else
                {
                    checks.Add(new("timezone", "Time zone", CheckStatus.Info, "Exit time zone unknown; time zone left unchanged."));
                }

                if (settings.SafeguardSyncRegion && trusted)
                {
                    var ok = sync.ApplyRegion(exit.CountryCode);
                    checks.Add(new("region", "Windows region", ok ? CheckStatus.Pass : CheckStatus.Info,
                        ok ? $"Windows home region set to {exit.CountryCode}." : "Windows home region left unchanged."));
                }

                if (settings.SafeguardBlockLocation)
                    sync.BlockLocation();
                checks.Add(SystemGeoSync.IsLocationBlocked()
                    ? new("location", "Location services", CheckStatus.Pass, "Windows Location Services are off; apps cannot read GPS/Wi-Fi position.")
                    : new("location", "Location services", CheckStatus.Warn, "Windows Location Services are on. Apps and browsers can get your real position from nearby Wi-Fi networks."));
            }
        }

        AddRouteChecks(checks, settings, tun);

        var stun = await LeakTester.StunMappedAddressAsync(ct).ConfigureAwait(false);
        checks.Add(EvaluateStun(stun, exit, home, tun));

        if (settings.SafeguardDnsLeakTest)
        {
            var dns = await LeakTester.DnsLeakTestAsync(settings, ct).ConfigureAwait(false);
            checks.Add(EvaluateDns(dns, home, tun));
        }

        if (tun)
        {
            checks.Add(KillSwitchActive
                ? new("kill-switch", "Kill switch", CheckStatus.Pass, "Active: if the tunnel drops, traffic is blocked instead of leaking.")
                : settings.SafeguardKillSwitch
                    ? new("kill-switch", "Kill switch", CheckStatus.Fail, $"Enabled but not active: {_killSwitch?.LastError ?? "unsupported"}")
                    : new("kill-switch", "Kill switch", CheckStatus.Warn, "Off: if the tunnel drops, apps fall back to your real connection."));
        }
        else
        {
            checks.Add(new("mode", "Connection mode", CheckStatus.Warn,
                "PROXY mode: games and apps that ignore the system proxy connect directly with your real IP. Use TUN for full protection."));
        }

        return new SafeguardReport(DateTimeOffset.Now, SafeguardReport.ComputeScore(checks), exit, home,
            KillSwitchActive, appliedTz, checks);
    }

    internal static void AddExitChecks(List<SafeguardCheck> checks, GeoVerdict exit, GeoVerdict? home)
    {
        if (!exit.Success)
        {
            checks.Add(new("exit-ip", "Exit IP", CheckStatus.Fail, "Could not determine the exit IP through the tunnel."));
            return;
        }

        if (home is { Success: true } && exit.Ip == home.Ip)
        {
            checks.Add(new("exit-ip", "Exit IP", CheckStatus.Fail,
                $"Traffic is leaving with your real IP ({exit.Ip}). The tunnel is not in the path."));
        }
        else
        {
            checks.Add(new("exit-ip", "Exit IP", CheckStatus.Pass, $"Exit IP {exit.Ip} ({exit.Isp ?? "unknown ISP"})."));
        }

        if (IsIran(exit.CountryCode))
        {
            checks.Add(new("exit-country", "Exit country", CheckStatus.Fail,
                "The exit is inside Iran. This server only relays domestically; it does not hide your location."));
        }
        else if (home is { Success: true } && exit.CountryCode is not null &&
                 string.Equals(exit.CountryCode, home.CountryCode, StringComparison.OrdinalIgnoreCase))
        {
            checks.Add(new("exit-country", "Exit country", CheckStatus.Warn,
                $"The exit is in the same country as you ({exit.CountryCode})."));
        }
        else
        {
            checks.Add(new("exit-country", "Exit country", CheckStatus.Pass, $"Exit location: {exit.Display}."));
        }

        if (exit.Confidence < 0.6)
        {
            var seen = string.Join(", ", exit.Samples.Where(s => s.Success).Select(s => $"{s.Provider}={s.CountryCode ?? "?"}"));
            checks.Add(new("geo-consistency", "Location consistency", CheckStatus.Warn,
                $"Geolocation services disagree about this IP ({seen}). Sites may place you in different countries."));
        }
        else
        {
            checks.Add(new("geo-consistency", "Location consistency", CheckStatus.Pass,
                $"{exit.Responded} services agree on {exit.CountryCode} ({exit.Confidence:P0})."));
        }
    }

    private static void AddRouteChecks(List<SafeguardCheck> checks, AppSettings settings, bool tun)
    {
        if (tun)
        {
            var v4 = LeakTester.ProbeRoute(IPAddress.Parse("1.1.1.1"));
            checks.Add(string.Equals(v4.InterfaceName, settings.TunInterfaceName, StringComparison.OrdinalIgnoreCase)
                ? new("route-v4", "IPv4 routing", CheckStatus.Pass, "Internet IPv4 traffic is routed into the tunnel.")
                : new("route-v4", "IPv4 routing", CheckStatus.Fail, $"Internet IPv4 traffic is routed via '{v4.InterfaceName ?? "unknown"}', not the tunnel."));

            var v6 = LeakTester.ProbeRoute(IPAddress.Parse("2001:4860:4860::8888"));
            checks.Add(v6.Unreachable || string.Equals(v6.InterfaceName, settings.TunInterfaceName, StringComparison.OrdinalIgnoreCase)
                ? new("route-v6", "IPv6 leak", CheckStatus.Pass, v6.Unreachable ? "No IPv6 route outside the tunnel." : "IPv6 traffic is captured by the tunnel.")
                : new("route-v6", "IPv6 leak", CheckStatus.Fail, $"IPv6 traffic bypasses the tunnel via '{v6.InterfaceName}' and exposes your real IPv6 address."));
        }
        else
        {
            checks.Add(LeakTester.HasGlobalIpv6(null)
                ? new("route-v6", "IPv6 leak", CheckStatus.Warn, "Your network has public IPv6; apps outside the proxy can use it directly.")
                : new("route-v6", "IPv6 leak", CheckStatus.Pass, "No public IPv6 on this network."));
        }
    }

    internal static SafeguardCheck EvaluateStun(IPAddress? mapped, GeoVerdict exit, GeoVerdict? home, bool tun)
    {
        const string id = "webrtc";
        const string title = "WebRTC / UDP leak";
        if (mapped is null)
            return new(id, title, CheckStatus.Pass, "STUN did not get a reply; WebRTC cannot reveal an address over UDP.");

        var ip = mapped.ToString();
        if (home is { Success: true } && ip == home.Ip)
        {
            return new(id, title, CheckStatus.Fail, tun
                ? $"UDP traffic leaves with your real IP ({ip}). WebRTC in browsers will expose it."
                : $"UDP bypasses the proxy: WebRTC in browsers will expose your real IP ({ip}). Use TUN, or disable WebRTC in the browser.");
        }

        if (exit.Success && ip == exit.Ip)
            return new(id, title, CheckStatus.Pass, $"STUN sees the exit IP ({ip}).");

        return new(id, title, CheckStatus.Warn, $"STUN sees {ip}, which is neither the exit IP nor a known real IP.");
    }

    internal static SafeguardCheck EvaluateDns(LeakTester.DnsLeakResult dns, GeoVerdict? home, bool tun)
    {
        const string id = "dns-leak";
        const string title = "DNS leak";
        if (!dns.Ran)
            return new(id, title, CheckStatus.Info, $"DNS leak test unavailable: {dns.Error}");
        if (dns.Resolvers.Count == 0)
            return new(id, title, CheckStatus.Pass, "No resolver outside the tunnel received the test queries.");

        var leaking = dns.Resolvers.Where(r =>
                IsIran(r.CountryCode) ||
                (home?.CountryCode is { } hc && string.Equals(r.CountryCode, hc, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        var list = string.Join(", ", dns.Resolvers.Take(4).Select(r => $"{r.Ip} ({r.CountryCode ?? "?"})"));
        if (leaking.Count == 0)
            return new(id, title, CheckStatus.Pass, $"Queries were answered by resolvers abroad: {list}.");

        return new(id, title, tun ? CheckStatus.Fail : CheckStatus.Warn,
            $"Your ISP's / local resolvers saw your DNS queries: {list}. They can log which sites you visit.");
    }

    private static bool IsIran(string? countryCode) =>
        string.Equals(countryCode, "IR", StringComparison.OrdinalIgnoreCase);

    // ── Monitor ──────────────────────────────────────────────────────────────

    private void StartMonitor(AppSettings settings, bool tun)
    {
        if (settings.SafeguardMonitorSeconds <= 0 || _monitorCts is not null)
            return;

        var cts = new CancellationTokenSource();
        _monitorCts = cts;
        var interval = TimeSpan.FromSeconds(Math.Max(30, settings.SafeguardMonitorSeconds));
        _ = Task.Run(() => MonitorLoopAsync(settings, tun, interval, cts.Token));
    }

    private void StopMonitor()
    {
        var cts = Interlocked.Exchange(ref _monitorCts, null);
        if (cts is null)
            return;
        cts.Cancel();
        cts.Dispose();
    }

    private async Task MonitorLoopAsync(AppSettings settings, bool tun, TimeSpan interval, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(interval);
        try
        {
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                HoldTimeZone(ct);

                var ip = await _geo.QuickIpAsync(settings, ct).ConfigureAwait(false);
                if (ip is null || ip == LastReport?.Exit?.Ip)
                    continue;

                if (_home is { Success: true } && ip == _home.Ip)
                    Alert?.Invoke(this, $"Traffic is now leaving with your real IP ({ip})!");
                else
                    Alert?.Invoke(this, $"Exit IP changed to {ip}. Re-checking location…");

                await RunAsync(settings, tun, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // stopped
        }
        catch (Exception ex)
        {
            Alert?.Invoke(this, $"Safeguard monitor stopped: {ex.Message}");
        }
    }

    /// <summary>Puts the exit time zone back if Windows or another program changed it.</summary>
    private void HoldTimeZone(CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows())
            return;
        lock (_sessionLock)
        {
            if (!ct.IsCancellationRequested && _heldTimeZone is { } zone)
                _sync!.ApplyTimeZone(zone);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await DeactivateAsync().ConfigureAwait(false);
        _killSwitch?.Dispose();
        _runGate.Dispose();
    }
}
