using Neoray.Engine.Models;
using Neoray.Engine.Safeguard;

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
    private readonly SystemProxyService _proxy;
    private readonly TunService _tun;
    private readonly ConnectivityService _connectivity;
    private readonly SafeguardService _safeguard;
    private readonly TrafficMonitor _traffic;
    private readonly SemaphoreSlim _gate = new(1, 1);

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
    }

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

            var profile = ProfileMapper.ToProxyProfile(entity);
            var rules = await _db.ListRouteRulesAsync(cancellationToken).ConfigureAwait(false);
            var core = _selector.Select(profile, settings);
            var exe = _selector.ResolveExecutable(core, _paths, settings);

            if (!File.Exists(exe))
                throw new FileNotFoundException(
                    $"Core binary missing: {exe}. Use AssetDownloader to fetch sing-box/xray.", exe);

            _paths.EnsureDirectories();

            // Measure the real connection before the tunnel exists, so Safeguard can later tell
            // "exit IP" apart from "my own IP". Skipped when a session is already up (its
            // routes would make this measure the old tunnel, not the real connection).
            if (_core.IsRunning is false)
                await _safeguard.CaptureHomeAsync(settings, cancellationToken).ConfigureAwait(false);

            var useTun = settings.ConnectionMode == ConnectionMode.Tun;
            _safeguard.PrepareForConnect(useTun);
            string json;
            if (core == CoreKind.SingBox)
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

                    // A tunnel left over from a crashed core still owns the default route.
                    await _tun.CleanupStaleAsync(settings.TunInterfaceName, cancellationToken).ConfigureAwait(false);
                }
                else
                    _tun.Disable();

                json = _singBox.Build(profile, settings, rules, includeTun: useTun);
            }
            else
            {
                if (useTun)
                    throw new InvalidOperationException("TUN mode requires sing-box. Switch CorePreference or ConnectionMode.");

                _tun.Disable();
                json = _xray.Build(profile, settings, rules);
            }

            var configPath = _paths.CoreConfigPath(core);
            await File.WriteAllTextAsync(configPath, json, cancellationToken).ConfigureAwait(false);

            await _core.StopAsync(cancellationToken).ConfigureAwait(false);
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
                _safeguard.EngageKillSwitch(settings, exe);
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
            if (core == CoreKind.SingBox && settings.ClashApiPort > 0)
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

        if (wasTun)
            await _tun.CleanupStaleAsync(tunName).ConfigureAwait(false);
    }

    private void OnCoreExited(object? sender, int? exitCode)
    {
        if (State is ConnectionState.Disconnected or ConnectionState.Connecting)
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
    }

    public async ValueTask DisposeAsync()
    {
        _core.Exited -= OnCoreExited;
        try
        {
            await DisconnectAsync().ConfigureAwait(false);
        }
        catch
        {
            // ignore
        }

        await _core.DisposeAsync().ConfigureAwait(false);
        _gate.Dispose();
    }
}
