using System.Net;
using System.Net.Sockets;
using Neoray.Engine.Carriers;
using Neoray.Engine.Models;
using Neoray.Engine.Safeguard;
using Neoray.Protocols.Models;

namespace Neoray.Engine.Services;

/// <summary>
/// Orchestrates core selection, config build, process start, and system proxy / TUN.
/// </summary>
public sealed class ConnectionService : IAsyncDisposable
{
    private readonly PathsService _paths;
    private readonly DatabaseService _db;
    private readonly CoreSelector _selector;
    private readonly SingBoxConfigBuilder _singBox;
    private readonly XrayConfigBuilder _xray;
    private readonly CoreHost _core;
    // Second process for TUN on an Xray-only server: sing-box owns the tunnel, Xray dials the server.
    private readonly CoreHost _chain = new();
    private readonly SystemProxyService _proxy;
    private readonly TunService _tun;
    private readonly ConnectivityService _connectivity;
    private readonly SafeguardService _safeguard;
    private readonly TrafficMonitor _traffic;
    private readonly SemaphoreSlim _gate = new(1, 1);
    // OpenVPN or a Windows VPN under sing-box, while such a server is connected.
    private ICarrier? _carrier;

    private ConnectionState _state = ConnectionState.Disconnected;
    private string? _lastError;
    private CoreKind? _activeCore;
    private string? _activeProfileId;
    private readonly GeoRuleService? _geoRules;

    public ConnectionService(
        PathsService paths,
        DatabaseService db,
        CoreSelector selector,
        SingBoxConfigBuilder singBox,
        XrayConfigBuilder xray,
        CoreHost core,
        SystemProxyService proxy,
        TunService tun,
        ConnectivityService connectivity,
        SafeguardService safeguard,
        TrafficMonitor traffic,
        GeoRuleService? geoRules = null)
    {
        _geoRules = geoRules;
        _paths = paths;
        _db = db;
        _selector = selector;
        _singBox = singBox;
        _xray = xray;
        _core = core;
        _proxy = proxy;
        _tun = tun;
        _connectivity = connectivity;
        _safeguard = safeguard;
        _traffic = traffic;

        _core.Exited += OnCoreExited;
        _chain.Exited += OnCoreExited;
        _chain.Output += (s, line) => _core.RaiseOutput("[xray] " + line);
        _core.Output += (_, line) => RememberOutput(line);
    }

    // The core's last lines, so a crash can say why it happened.
    private readonly Queue<string> _recentOutput = new();

    private void RememberOutput(string line)
    {
        lock (_recentOutput)
        {
            _recentOutput.Enqueue(line);
            while (_recentOutput.Count > 12)
                _recentOutput.Dequeue();
        }
    }

    private string RecentOutput()
    {
        lock (_recentOutput)
            return string.Join(Environment.NewLine, _recentOutput);
    }

    /// <summary>
    /// The connection fell over on its own (core exit, carrier drop), not because the app stopped it.
    /// Carries the reason with the core's last output lines. Raised after State becomes Error.
    /// </summary>
    public event EventHandler<string>? Dropped;

    /// <summary>True while a connect or disconnect holds the gate: a core exiting then was asked to.</summary>
    private bool Busy => _gate.CurrentCount == 0;

    public ConnectionState State
    {
        get => _state;
        private set
        {
            if (_state == value)
                return;
            _state = value;
            StateChanged?.Invoke(this, value);
        }
    }

    public string? LastError => _lastError;

    public CoreKind? ActiveCore => _activeCore;

    public string? ActiveProfileId => _activeProfileId;

    /// <summary>When the current session reached Connected; null while not connected.</summary>
    public DateTimeOffset? ConnectedSince { get; private set; }

    /// <summary>Round-trip of the post-connect egress probe, in milliseconds.</summary>
    public int? EgressLatencyMs { get; private set; }

    public event EventHandler<ConnectionState>? StateChanged;

    /// <summary>Local ports were moved because Windows refused them ("mixed 2080→10808", …).</summary>
    public event EventHandler<IReadOnlyList<string>>? PortsMoved;

    public event EventHandler<string>? CoreOutput
    {
        add => _core.Output += value;
        remove => _core.Output -= value;
    }

    public async Task ConnectAsync(string? profileId = null, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            State = ConnectionState.Connecting;
            _lastError = null;

            var settings = await _db.GetSettingsAsync(cancellationToken).ConfigureAwait(false);
            profileId ??= settings.SelectedProfileId
                          ?? throw new InvalidOperationException("No profile selected.");

            var entity = await _db.GetProfileAsync(profileId, cancellationToken).ConfigureAwait(false)
                         ?? throw new InvalidOperationException($"Profile '{profileId}' not found.");
            await Locking.LockPolicy.EnsureUsableAsync(_db, _paths, entity.GroupId, entity.Id, cancellationToken).ConfigureAwait(false);

            // Windows may have reserved the local ports since they were chosen (Hyper-V / WSL /
            // Docker ranges move after a reboot); a core that cannot bind exits at once.
            var movedPorts = LocalPortGuard.EnsureBindable(settings, ownCoreRunning: _core.IsRunning || _chain.IsRunning);
            if (movedPorts.Count > 0)
            {
                await _db.SaveSettingsAsync(settings, cancellationToken).ConfigureAwait(false);
                PortsMoved?.Invoke(this, movedPorts);
            }

            var profile = ProfileMapper.ToProxyProfile(entity);
            var rules = await _db.ListRouteRulesAsync(cancellationToken).ConfigureAwait(false);
            var core = _selector.Select(profile, settings);
            var isCarrier = Neoray.Protocols.Parsing.VpnConfigParser.IsCarrier(profile.Type);
            var useTun = settings.ConnectionMode == ConnectionMode.Tun;

            // TUN always runs on sing-box; an Xray-only server is reached through a local Xray hop.
            var chained = useTun && core == CoreKind.Xray;
            var mainCore = chained ? CoreKind.SingBox : core;
            var exe = _selector.ResolveExecutable(mainCore, _paths, settings);
            var xrayExe = chained ? _selector.ResolveExecutable(CoreKind.Xray, _paths, settings) : null;

            foreach (var bin in new[] { exe, xrayExe }.OfType<string>())
            {
                if (!File.Exists(bin))
                    throw new FileNotFoundException(
                        $"Core binary missing: {bin}. Use Tools → Download cores & geo.", bin);
            }

            _paths.EnsureDirectories();

            // Measure the real connection before the tunnel exists, so Safeguard can later tell
            // "exit IP" apart from "my own IP". Skipped when a session is already up (its
            // routes would make this measure the old tunnel, not the real connection).
            if (_core.IsRunning is false)
                await _safeguard.CaptureHomeAsync(settings, cancellationToken).ConfigureAwait(false);

            _safeguard.PrepareForConnect(useTun);

            if (core == CoreKind.Xray)
                await InsecureCertPin.ApplyAsync(profile, cancellationToken).ConfigureAwait(false);

            ChainHop? hop = null;
            if (chained)
            {
                // Resolved now, before the tunnel exists: once it is up, Xray's lookup of its own
                // server would have to travel through itself.
                var ips = await ResolveServerAsync(profile.Address, cancellationToken).ConfigureAwait(false);
                PinServerAddress(profile, ips);
                hop = new ChainHop(FreeLoopbackPort(), Path.GetFileName(xrayExe!), ips);
            }

            // OpenVPN / Windows VPN: bring that tunnel up first (without taking the PC's routes),
            // then sing-box sends the traffic through it.
            CarrierHop? carrierHop = null;
            string? carrierExe = null;
            IReadOnlyList<string> carrierIps = [];
            if (_carrier is not null || isCarrier)
            {
                // Its sing-box and its old tunnel go first: the new tunnel must dial the real network.
                await _core.StopAsync(cancellationToken).ConfigureAwait(false);
                await _chain.StopAsync(cancellationToken).ConfigureAwait(false);
                await StopCarrierAsync().ConfigureAwait(false);
                if (_tun.IsEnabled)
                    await _tun.CleanupStaleAsync(settings.TunInterfaceName, cancellationToken).ConfigureAwait(false);
            }
            if (isCarrier)
            {
                carrierIps = await ResolveServerAsync(profile.Address, cancellationToken).ConfigureAwait(false);
                var carrier = CarrierFactory.Create(profile, _paths);
                carrier.Output += (_, line) => _core.RaiseOutput(line);
                carrier.Dropped += OnCarrierDropped;
                _carrier = carrier;
                var link = await carrier.ConnectAsync(profile, carrierIps, cancellationToken).ConfigureAwait(false);
                carrierExe = link.ExecutablePath;
                carrierHop = new CarrierHop(link.InterfaceName, carrierExe is null ? null : Path.GetFileName(carrierExe), carrierIps);
            }

            string json;
            if (mainCore == CoreKind.SingBox)
            {
                // First use of a direct country: one quick try to fetch its rule sets. Never fatal;
                // the app refreshes them through the tunnel once connected.
                if (_geoRules is not null && settings.RoutingMode == RoutingMode.Smart
                    && _geoRules.HasMissing(settings.DirectCountries) && !_core.IsRunning)
                {
                    await _geoRules.EnsureAsync(settings.DirectCountries, timeout: TimeSpan.FromSeconds(6),
                        cancellationToken: cancellationToken).ConfigureAwait(false);
                }

                if (useTun)
                {
                    _tun.Enable(settings);
                    var wintun = Path.Combine(_paths.Bin, "wintun.dll");
                    if (!File.Exists(wintun))
                        throw new FileNotFoundException(
                            "wintun.dll is missing next to sing-box.exe. Use Tools → Download cores & geo (includes WinTun).",
                            wintun);

                    // Switching servers: the running core owns the adapter, so it must be gone
                    // before the leftover check, or the live tunnel is the one being cleaned.
                    await _core.StopAsync(cancellationToken).ConfigureAwait(false);
                    await _chain.StopAsync(cancellationToken).ConfigureAwait(false);

                    // A tunnel left over from a crashed core still owns the default route.
                    await _tun.CleanupStaleAsync(settings.TunInterfaceName, cancellationToken).ConfigureAwait(false);
                }
                else
                    _tun.Disable();

                json = _singBox.Build(profile, settings, rules, includeTun: useTun, chain: hop, carrier: carrierHop);
            }
            else
            {
                if (useTun)
                    throw new InvalidOperationException("TUN mode requires sing-box. Switch CorePreference or ConnectionMode.");

                _tun.Disable();
                json = _xray.Build(profile, settings, rules);
            }

            var configPath = _paths.CoreConfigPath(mainCore);
            await File.WriteAllTextAsync(configPath, json, cancellationToken).ConfigureAwait(false);

            await _core.StopAsync(cancellationToken).ConfigureAwait(false);
            await _chain.StopAsync(cancellationToken).ConfigureAwait(false);

            if (hop is not null)
            {
                var chainPath = _paths.CoreConfigPath(CoreKind.Xray);
                await File.WriteAllTextAsync(chainPath, _xray.BuildChainHelper(profile, hop.SocksPort), cancellationToken)
                    .ConfigureAwait(false);
                await _chain.StartAsync(xrayExe!, chainPath, Path.GetDirectoryName(xrayExe),
                    readyPort: hop.SocksPort, cancellationToken).ConfigureAwait(false);
            }

            await _core.StartAsync(
                    exe,
                    configPath,
                    Path.GetDirectoryName(exe),
                    readyPort: settings.MixedPort,
                    cancellationToken)
                .ConfigureAwait(false);

            if (useTun)
            {
                // System proxy should not fight TUN.
                _proxy.TryRevert();
                await _tun.VerifyInterfaceAsync(settings.TunInterfaceName, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);

                // Before anything is reported as connected: from here on, traffic either goes
                // through the tunnel or nowhere.
                _safeguard.EngageKillSwitch(settings, new[] { exe, xrayExe, carrierExe }.OfType<string>().ToList(), carrierIps);
            }
            else if (_proxy.IsSupported &&
                     !settings.SystemProxyMode.Equals("Off", StringComparison.OrdinalIgnoreCase))
            {
                _proxy.Apply("127.0.0.1", settings.MixedPort, settings.ProxyBypass);
            }

            // Only report Connected once real traffic has left through the core.
            var probe = await _connectivity.ProbeEgressAsync(settings, cancellationToken).ConfigureAwait(false);
            if (!probe.Success)
                throw new InvalidOperationException(
                    $"Core started but no traffic could leave through it: {probe.Error}");
            EgressLatencyMs = probe.LatencyMs;

            settings.SelectedProfileId = profileId;
            await _db.SaveSettingsAsync(settings, cancellationToken).ConfigureAwait(false);

            _activeCore = core;
            _activeProfileId = profileId;
            ConnectedSince = DateTimeOffset.Now;
            if (mainCore == CoreKind.SingBox && settings.ClashApiPort > 0)
                _traffic.Start(settings.ClashApiPort);
            State = ConnectionState.Connected;

            // Location checks, system sync and leak tests take several seconds; they run after
            // the user is online and publish their result through SafeguardService.ReportUpdated.
            _ = RunSafeguardAsync(settings, useTun);
        }
        catch (Exception ex)
        {
            _lastError = ex.Message;
            State = ConnectionState.Error;
            try { await SafeCleanupAsync().ConfigureAwait(false); } catch { /* ignore */ }
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await SafeCleanupAsync().ConfigureAwait(false);
            _activeCore = null;
            _activeProfileId = null;
            _lastError = null;
            State = ConnectionState.Disconnected;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task RunSafeguardAsync(AppSettings settings, bool tun)
    {
        try
        {
            await _safeguard.RunAsync(settings, tun).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            SafeguardError?.Invoke(this, ex.Message);
        }
    }

    /// <summary>Raised when the post-connect Safeguard pass itself failed to run.</summary>
    public event EventHandler<string>? SafeguardError;

    private async Task SafeCleanupAsync()
    {
        await _safeguard.DeactivateAsync().ConfigureAwait(false);
        _traffic.Stop();
        ConnectedSince = null;
        _proxy.TryRevert();
        var tunName = _tun.LastInterfaceName;
        var wasTun = _tun.IsEnabled;
        _tun.Disable();
        EgressLatencyMs = null;
        await _core.StopAsync().ConfigureAwait(false);
        await _chain.StopAsync().ConfigureAwait(false);
        await StopCarrierAsync().ConfigureAwait(false);

        if (wasTun)
            await _tun.CleanupStaleAsync(tunName).ConfigureAwait(false);
    }

    private async Task StopCarrierAsync()
    {
        var carrier = _carrier;
        _carrier = null;
        if (carrier is null)
            return;
        carrier.Dropped -= OnCarrierDropped;
        try { await carrier.DisposeAsync().ConfigureAwait(false); }
        catch { /* best effort */ }
    }

    /// <summary>OpenVPN or the Windows VPN went down: same as the core crashing.</summary>
    private void OnCarrierDropped(object? sender, string message)
    {
        if (State is ConnectionState.Disconnected or ConnectionState.Connecting || Busy)
            return;
        _ = Task.Run(async () =>
        {
            await _core.StopAsync().ConfigureAwait(false);
            _proxy.TryRevert();
            _tun.Disable();
            _safeguard.OnCoreCrashed();
            _traffic.Stop();
            ConnectedSince = null;
            _lastError = message;
            _activeCore = null;
            State = ConnectionState.Error;
            Dropped?.Invoke(this, message);
        });
    }

    private static async Task<IReadOnlyList<string>> ResolveServerAsync(string host, CancellationToken ct)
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
    private static void PinServerAddress(ProxyProfile profile, IReadOnlyList<string> ips)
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

    private static int FreeLoopbackPort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        try { return ((IPEndPoint)l.LocalEndpoint).Port; }
        finally { l.Stop(); }
    }

    private void OnCoreExited(object? sender, int? exitCode)
    {
        // A disconnect or a server switch stops the core on purpose: that is not a crash.
        if (State is ConnectionState.Disconnected or ConnectionState.Connecting || Busy)
            return;

        _proxy.TryRevert();
        _tun.Disable();
        // Kill switch intentionally stays engaged; see SafeguardService.OnCoreCrashed.
        _safeguard.OnCoreCrashed();
        _traffic.Stop();
        ConnectedSince = null;
        _lastError = $"Core exited unexpectedly (code={exitCode}).";
        _activeCore = null;
        State = ConnectionState.Error;
        var tail = RecentOutput();
        Dropped?.Invoke(this, string.IsNullOrEmpty(tail) ? _lastError : _lastError + Environment.NewLine + tail);
    }

    public async ValueTask DisposeAsync()
    {
        _core.Exited -= OnCoreExited;
        _chain.Exited -= OnCoreExited;
        try
        {
            await DisconnectAsync().ConfigureAwait(false);
        }
        catch
        {
            // ignore
        }

        await _core.DisposeAsync().ConfigureAwait(false);
        await _chain.DisposeAsync().ConfigureAwait(false);
        _gate.Dispose();
    }
}
