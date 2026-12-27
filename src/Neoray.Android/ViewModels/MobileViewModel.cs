using Neoray.Engine.Locking;
using System.Collections.ObjectModel;
using System.Globalization;
using Neoray.Android.Host;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Neoray.Android.Platform;
using Neoray.Engine;
using Neoray.Engine.Models;
using Neoray.Engine.Safeguard;
using Neoray.Engine.Services;

namespace Neoray.Android.ViewModels;

/// <summary>
/// Everything the phone screens show. Built on Neoray.Core (database, subscriptions, sing-box config,
/// geolocation, leak tests, AI checks); the tunnel is <see cref="TunnelClient"/>. Texts and property
/// names follow Neoray.App's MainViewModel so both apps read the same.
/// </summary>
public sealed partial class MobileViewModel : ObservableObject
{
    private readonly PathsService _paths;
    private readonly DatabaseService _db;
    private readonly SubscriptionService _subs;
    private readonly TunnelClient _tunnel;
    private readonly TrafficMonitor _traffic = new();
    private readonly GeoLocator _geo = new();
    private readonly AiAccessService _ai = new();
    private readonly UiTimer _clock;
    private AppSettings _settings = new();
    private DateTimeOffset? _connectedSince;
    private GeoVerdict? _home;
    private CancellationTokenSource? _reportCts;
    private string? _liveProfileId;
    private List<ProfileRow> _allRows = [];
    private List<GroupEntity> _groups = [];
    private IReadOnlyDictionary<string, string> _serviceGroups = new Dictionary<string, string>();
    private IReadOnlyDictionary<string, UsageSnapshot> _usage = new Dictionary<string, UsageSnapshot>();
    /// <summary>What each provider calls its subscription (the profile-title header), by group.</summary>
    private Dictionary<string, string> _subTitles = [];

    private readonly global::Android.Content.Context _context;

    /// <summary>This phone as a subscription panel sees it (device limits, HWID).</summary>
    private static DeviceIdentity ReadDevice(global::Android.Content.Context context)
    {
        var id = global::Android.Provider.Settings.Secure.GetString(context.ContentResolver, global::Android.Provider.Settings.Secure.AndroidId);
        var version = context.PackageManager?.GetPackageInfo(context.PackageName!, 0)?.VersionName ?? "1.0";
        return new DeviceIdentity(
            string.IsNullOrEmpty(id) ? "" : DeviceIdentity.HashId(id),
            "Android",
            global::Android.OS.Build.VERSION.Release ?? "",
            global::Android.OS.Build.Model ?? "Android",
            version);
    }

    public MobileViewModel(global::Android.Content.Context context)
    {
        _context = context.ApplicationContext ?? context;
        _paths = new PathsService(Path.Combine(context.FilesDir!.AbsolutePath, "neoray"));
        _db = new DatabaseService(_paths);
        _subs = new SubscriptionService(_db) { Device = ReadDevice(context) };
        _tunnel = new TunnelClient(context);
        _tunnel.StateChanged += (state, error) => Ui.Post(() => OnTunnelState(state, error));
        _traffic.Sample += (up, down, totalUp, totalDown) => Ui.Post(() =>
        {
            Rates = (down, up, totalDown, totalUp);
            UpRateText = Rate(up);
            DownRateText = Rate(down);
            UpTotalText = Bytes(totalUp);
            DownTotalText = Bytes(totalDown);
        });
        _subs.UsageUpdated += (_, _) => Ui.Post(() => _ = ReloadAsync());
        _clock = new UiTimer { Interval = TimeSpan.FromSeconds(1) };
        _clock.Tick += (_, _) => OnPropertyChanged(nameof(ElapsedText));
        foreach (var p in ConnectProfiles) p.IsSelected = p.Id == ConnectProfileId;
    }

    public async Task InitializeAsync()
    {
        try
        {
            _paths.EnsureDirectories();
            await _db.InitializeAsync();
            try { await LockedGroup.MergeOldGroupsAsync(_db); } catch { /* old lock groups keep working */ }
            _settings = await _db.GetSettingsAsync();
            ApplyAndroidDefaults(_settings);
            LoadSettingsIntoVm();
            await ReloadAsync();
            await LoadRulesAsync();
            await _subs.StartSchedulersAsync();
            if (_settings.RoutingMode == RoutingMode.Smart && !HasRuleSets()) _ = DownloadRuleSetsAsync(false);
        }
        catch (Exception ex)
        {
            Notify("Couldn't open your servers", ex.Message);
        }

        OnTunnelState(_tunnel.State, null);
        _loaded.TrySetResult();
        StateWriter.Schedule();
        if (_tunnel.State == TunnelState.Stopped)
            _ = DetectHomeAsync();
    }

    /// <summary>A phone always runs as a VPN: every app through the tunnel, no LAN listeners.</summary>
    private static void ApplyAndroidDefaults(AppSettings s)
    {
        // Global or Smart (the direct countries skip the tunnel); "everything direct" is no VPN at all.
        if (s.RoutingMode == RoutingMode.Direct) s.RoutingMode = RoutingMode.Global;
        s.AllowLan = false;
        if (s.TunStack is not ("mixed" or "system" or "gvisor")) s.TunStack = "mixed";
        if (s.TunMtu <= 0) s.TunMtu = 9000;
    }

    // ══════════════════════════════ Navigation ══════════════════════════════

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHomeVisible), nameof(IsServersVisible), nameof(IsUsageVisible),
        nameof(IsShieldVisible), nameof(IsSettingsVisible))]
    private string _selectedTab = "Home";

    public bool IsHomeVisible => SelectedTab == "Home";
    public bool IsServersVisible => SelectedTab == "Servers";
    public bool IsUsageVisible => SelectedTab == "Usage";
    public bool IsShieldVisible => SelectedTab == "Shield";
    public bool IsSettingsVisible => SelectedTab == "Settings";

    [RelayCommand]
    private void GoTab(string tab)
    {
        // Ping lives on Home; on a phone there is no separate speed page, so it tests the server.
        if (tab == "Speed")
        {
            if (SelectedRow is { } row) _ = PingRowsAsync([row]);
            return;
        }
        SelectedTab = tab;
        CloseSheets();
    }

    /// <summary>Android's back button: close a sheet, then go Home, then leave the app.</summary>
    public bool HandleBack()
    {
        if (IsAddSheetOpen || IsDetailSheetOpen)
        {
            CloseSheets();
            return true;
        }
        if (SelectedTab != "Home")
        {
            SelectedTab = "Home";
            return true;
        }
        return false;
    }

    // ══════════════════════════════ Connection ══════════════════════════════

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConnected), nameof(IsConnecting), nameof(IsErrorState), nameof(HomeTitle),
        nameof(HomeSubtitle), nameof(BadgeText), nameof(ScoreNote), nameof(ElapsedText), nameof(ConnectButtonText),
        nameof(ViewedConnectText), nameof(ViewedStatusText), nameof(ProtectionCaption), nameof(ScoreText))]
    private ConnectionState _connectionState = ConnectionState.Disconnected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HomeSubtitle))]
    private string _statusMessage = "";

    public bool IsConnected => ConnectionState == ConnectionState.Connected;
    public bool IsConnecting => ConnectionState == ConnectionState.Connecting;
    public bool IsErrorState => ConnectionState == ConnectionState.Error;

    public string HomeTitle => ConnectionState switch
    {
        ConnectionState.Connected => "You're protected",
        ConnectionState.Connecting => "Connecting…",
        ConnectionState.Error => "Couldn't connect",
        _ => "Not connected",
    };

    public string HomeSubtitle => ConnectionState switch
    {
        ConnectionState.Connected => !string.IsNullOrWhiteSpace(ExitCountry) && ExitCountry != "—"
            ? $"Websites see you in {ExitCountry}"
            : "Finding where websites see you…",
        ConnectionState.Connecting => "Starting the tunnel",
        ConnectionState.Error => string.IsNullOrWhiteSpace(StatusMessage) ? "Try another server" : StatusMessage,
        _ => "Press the button to connect",
    };

    public string BadgeText => ConnectionState switch
    {
        ConnectionState.Connected => "Protected",
        ConnectionState.Connecting => "Connecting",
        ConnectionState.Error => "Not connected",
        _ => "Off",
    };

    public string ConnectButtonText => IsConnected ? "Disconnect" : IsConnecting ? "Cancel" : "Connect";

    public string ElapsedText => _connectedSince is { } since && IsConnected
        ? (DateTimeOffset.Now - since).ToString(@"hh\:mm\:ss", CultureInfo.InvariantCulture)
        : "";

    [RelayCommand]
    private Task ConnectToggle() =>
        ConnectionState is ConnectionState.Connected or ConnectionState.Connecting
            ? DisconnectAsync()
            : ConnectAsync(null);

    /// <summary>The power button on a server row: connect to it, or disconnect when it is the live one.</summary>
    [RelayCommand]
    private async Task ConnectProfile(string id)
    {
        if (_liveProfileId == id && ConnectionState is ConnectionState.Connected or ConnectionState.Connecting)
        {
            await DisconnectAsync();
            return;
        }
        if (ConnectProfileId is "Smart" or "Gaming")
            ConnectProfileId = "Manual"; // picking a server by hand means Manual
        await SelectServerAsync(id);
        if (ConnectionState is ConnectionState.Connected or ConnectionState.Connecting)
            await DisconnectAsync(waitStopped: true);
        await ConnectAsync(id);
    }

    private async Task ConnectAsync(string? profileId)
    {
        var generation = ++_connectGeneration;
        StatusMessage = "";
        SetStage("prepare");
        try
        {
            profileId ??= UsesAutoServer ? await PickFastestAsync() : SelectedProfileId ?? _allRows.FirstOrDefault()?.Id;
            if (profileId is null)
            {
                Notify("Add a server first", "Paste a link or a subscription from Telegram or your browser.");
                SelectedTab = "Servers";
                SetStage("");
                return;
            }

            var entity = await _db.GetProfileAsync(profileId) ?? throw new InvalidOperationException("That server is gone.");
            await Engine.Locking.LockPolicy.EnsureUsableAsync(_db, _paths, entity.GroupId, entity.Id, CancellationToken.None);

            // The screens ask for the VPN permission before calling connect; this only double-checks.
            if (global::Android.Net.VpnService.Prepare(_context) is not null)
            {
                Notify("Neoray needs to be your VPN", "Accept Android's connection request to connect.");
                SetStage("");
                return;
            }

            var settings = EffectiveSettings();
            var config = new SingBoxConfigBuilder { RuleSetDir = _paths.Geo }
                .Build(ProfileMapper.ToProxyProfile(entity), settings, PhoneRules(), includeTun: true);
            config = WithTimeZoneBlockRule(config);
            if (generation != _connectGeneration)
            {
                SetStage(""); // disconnected while a server was being chosen
                return;
            }
            _stopping = _wantOff = false;
            _liveProfileId = profileId;
            if (profileId != SelectedProfileId) await SelectServerAsync(profileId);
            MarkLive();
            ConnectionState = ConnectionState.Connecting;
            SetStage("tunnel");
            _tunnel.Start(config, ProfileRow.StripFlags(entity.Name) is { Length: > 0 } n ? n : "Neoray");
        }
        catch (Exception ex)
        {
            _liveProfileId = null;
            MarkLive();
            SetStage("");
            StatusMessage = ex.Message;
            ConnectionState = ConnectionState.Error;
        }
    }

    private async Task DisconnectAsync(bool waitStopped = false)
    {
        _connectGeneration++;
        _wantOff = true;
        StopStayingConnected();
        _stopping = _tunnel.State != TunnelState.Stopped;
        StateWriter.Schedule();
        _tunnel.Stop();
        if (!waitStopped) return;
        for (var i = 0; i < 50 && _tunnel.State != TunnelState.Stopped; i++)
            await Task.Delay(100);
    }

    /// <summary>What the current connection was started with, whatever the settings say by now.</summary>
    private AppRoutingMode _liveAppRouting;

    /// <summary>Settings for this connection: the profile's preset over the saved settings.</summary>
    private AppSettings EffectiveSettings()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(_settings);
        var s = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json)!;
        ApplyAndroidDefaults(s);
        if (ConnectProfileId == "Gaming")
        {
            s.MuxEnabled = false;
            s.FragmentEnabled = false;
        }
        if (ConnectProfileId == "Privacy")
        {
            // Privacy: everything through the VPN
            s.RoutingMode = RoutingMode.Global;
            s.AppRouting = AppRoutingMode.Off;
        }
        _liveAppRouting = (s.RoutedPackages ?? []).Count > 0 ? s.AppRouting : AppRoutingMode.Off;
        return s;
    }

    private void OnTunnelState(TunnelState state, string? error)
    {
        switch (state)
        {
            case TunnelState.Started:
                _liveProfileId ??= SelectedProfileId;
                _connectedSince ??= DateTimeOffset.Now;
                if (ConnectionState != ConnectionState.Connected)
                {
                    Rates = (0, 0, 0, 0);
                    _traffic.Start(_settings.ClashApiPort);
                    _ = VerifyAsync();
                }
                break;
            case TunnelState.Starting:
                ConnectionState = ConnectionState.Connecting;
                if (_stage is "" or "prepare") SetStage("tunnel");
                break;
            case TunnelState.Stopping:
                break;
            default:
                _verifyCts?.Cancel();
                _verifyCts = null;
                SetStage("");
                _clock.Stop();
                _traffic.Stop();
                _reportCts?.Cancel();
                _connectedSince = null;
                _liveProfileId = null;
                UpRateText = DownRateText = "0 B/s";
                Rates = (0, 0, Rates.DownTotal, Rates.UpTotal);
                ExitCountry = "—";
                ExitIp = "";
                ExitIsp = "";
                ExitTimeZone = "";
                ExitCity = "";
                ExitFlag = null;
                _tzBlocked = false;
                _lastChecks = [];
                HasSafeguardReport = false;
                SafeguardChecks.Clear();
                if (!string.IsNullOrEmpty(error))
                {
                    StatusMessage = error;
                    ConnectionState = ConnectionState.Error;
                }
                else
                {
                    ConnectionState = ConnectionState.Disconnected;
                }
                if (_home is null) _ = DetectHomeAsync();
                OnTunnelStoppedForReconnect();
                break;
        }
        MarkLive();
    }

    private void MarkLive()
    {
        var live = ConnectionState is ConnectionState.Connected ? _liveProfileId : null;
        var dialing = ConnectionState is ConnectionState.Connecting ? _liveProfileId : null;
        foreach (var r in _allRows)
        {
            r.IsLive = r.Id == live;
            r.IsDialing = r.Id == dialing;
        }
        OnPropertyChanged(nameof(ViewedIsLive));
        OnPropertyChanged(nameof(ViewedStatusText));
        OnPropertyChanged(nameof(ViewedConnectText));
    }

    // ══════════════════════════════ Traffic ══════════════════════════════

    /// <summary>Bytes per second and totals since connecting, for the screens.</summary>
    [ObservableProperty] private (long Down, long Up, long DownTotal, long UpTotal) _rates;

    [ObservableProperty] private string _downRateText = "0 B/s";
    [ObservableProperty] private string _upRateText = "0 B/s";
    [ObservableProperty] private string _downTotalText = "0 B";
    [ObservableProperty] private string _upTotalText = "0 B";

    // ══════════════════════════════ Connection profiles ══════════════════════════════

    public IReadOnlyList<ConnectProfileOption> ConnectProfiles { get; } =
    [
        new("Manual", "Manual", "The server you pick, your own settings.", "IcPin"),
        new("Smart", "Smart", "Finds the fastest working server.", "IcSparkle"),
        new("Gaming", "Gaming", "Lowest ping, no extra latency (no mux, no fragmenting).", "IcGamepad"),
        new("Privacy", "Privacy", "Everything through the VPN, leak tests on.", "IcLock"),
    ];

    public ObservableCollection<LocationOption> SmartLocations { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsesAutoServer), nameof(ConnectTargetText))]
    private string _connectProfileId = "Manual";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SmartLocationLabel), nameof(ConnectTargetText))]
    private string _smartLocation = "";

    public bool UsesAutoServer => ConnectProfileId is "Smart" or "Gaming";

    public string SmartLocationLabel => SmartLocations.FirstOrDefault(l => l.Code == SmartLocation)?.Label ?? "Any location";

    partial void OnConnectProfileIdChanged(string value)
    {
        foreach (var p in ConnectProfiles) p.IsSelected = p.Id == value;
        if (value == "Privacy") SafeguardDnsLeakTest = true;
        _settings.ConnectionProfile = value;
        _ = SaveSettingsAsync();
    }

    partial void OnSmartLocationChanged(string value)
    {
        foreach (var l in SmartLocations) l.IsSelected = l.Code == value;
        _settings.SmartLocation = value;
        _ = SaveSettingsAsync();
    }

    [RelayCommand]
    private void SelectConnectProfile(string id) => ConnectProfileId = id;

    [RelayCommand]
    private void SelectSmartLocation(string code) => SmartLocation = code;

    private void RebuildLocations()
    {
        var codes = _allRows.Select(r => r.FlagCode).Where(c => !string.IsNullOrEmpty(c))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(c => CountryName(c!)).ToList();
        SmartLocations.Clear();
        SmartLocations.Add(new LocationOption("", "Any location", null));
        foreach (var c in codes)
            SmartLocations.Add(new LocationOption(c!, CountryName(c!), c));
        foreach (var l in SmartLocations) l.IsSelected = l.Code == SmartLocation;
        OnPropertyChanged(nameof(SmartLocationLabel));
    }

    /// <summary>Smart and Gaming: ping the candidates, take the fastest that answered.</summary>
    private async Task<string?> PickFastestAsync(string? exclude = null, string? location = null)
    {
        var where = location ?? SmartLocation;
        var candidates = _allRows.Where(r => string.IsNullOrEmpty(where) ||
                                             string.Equals(r.FlagCode, where, StringComparison.OrdinalIgnoreCase)).ToList();
        // Skip the server that just failed, unless it is the only one there is.
        if (exclude is not null && candidates.Count > 1)
            candidates.RemoveAll(r => r.Id == exclude);
        if (candidates.Count == 0) return null;
        await PingRowsAsync(candidates);
        return candidates.Where(r => r.LatencyMs is > 0).OrderBy(r => r.LatencyMs).FirstOrDefault()?.Id
               ?? candidates[0].Id;
    }

    // ══════════════════════════════ Settings ══════════════════════════════

    [ObservableProperty] private bool _safeguardDnsLeakTest = true;
    [ObservableProperty] private bool _muxEnabled;
    [ObservableProperty] private bool _fragmentEnabled;
    [ObservableProperty] private bool _sniffingEnabled = true;
    [ObservableProperty] private bool _tunIpv6;
    [ObservableProperty] private string _remoteDns = "";
    [ObservableProperty] private string _directDns = "";

    public string AppVersion =>
        typeof(MobileViewModel).Assembly.GetName().Version is { } v ? $"Version {v.Major}.{v.Minor}.{v.Build}" : "";

    private bool _loadingSettings;

    private void LoadSettingsIntoVm()
    {
        _loadingSettings = true;
        SafeguardDnsLeakTest = _settings.SafeguardDnsLeakTest;
        MuxEnabled = _settings.MuxEnabled;
        FragmentEnabled = _settings.FragmentEnabled;
        SniffingEnabled = _settings.SniffingEnabled;
        TunIpv6 = _settings.TunIpv6;
        RemoteDns = _settings.RemoteDns;
        DirectDns = _settings.DirectDns;
        ConnectProfileId = ConnectProfiles.Any(p => p.Id == _settings.ConnectionProfile) ? _settings.ConnectionProfile : "Manual";
        SmartLocation = _settings.SmartLocation ?? "";
        SelectedProfileId = _settings.SelectedProfileId;
        _loadingSettings = false;
    }

    partial void OnSafeguardDnsLeakTestChanged(bool value) { _settings.SafeguardDnsLeakTest = value; _ = SaveSettingsAsync(); }
    partial void OnMuxEnabledChanged(bool value) { _settings.MuxEnabled = value; _ = SaveSettingsAsync(); }
    partial void OnFragmentEnabledChanged(bool value) { _settings.FragmentEnabled = value; _ = SaveSettingsAsync(); }
    partial void OnSniffingEnabledChanged(bool value) { _settings.SniffingEnabled = value; _ = SaveSettingsAsync(); }
    partial void OnTunIpv6Changed(bool value) { _settings.TunIpv6 = value; _ = SaveSettingsAsync(); }
    partial void OnRemoteDnsChanged(string value) { if (!string.IsNullOrWhiteSpace(value)) { _settings.RemoteDns = value.Trim(); _ = SaveSettingsAsync(); } }
    partial void OnDirectDnsChanged(string value) { if (!string.IsNullOrWhiteSpace(value)) { _settings.DirectDns = value.Trim(); _ = SaveSettingsAsync(); } }

    private async Task SaveSettingsAsync()
    {
        if (_loadingSettings) return;
        try { await _db.SaveSettingsAsync(_settings); }
        catch { /* the next change saves again */ }
    }

    /// <summary>
    /// Android owns the kill switch: "Always-on VPN" plus "Block connections without VPN" in its VPN
    /// settings. This opens that screen.
    /// </summary>
    [RelayCommand]
    private void OpenVpnSettings()
    {
        try
        {
            var intent = new global::Android.Content.Intent(global::Android.Provider.Settings.ActionVpnSettings);
            intent.AddFlags(global::Android.Content.ActivityFlags.NewTask);
            global::Android.App.Application.Context.StartActivity(intent);
        }
        catch (Exception ex)
        {
            Notify("Couldn't open VPN settings", ex.Message);
        }
    }

    [RelayCommand]
    private void OpenLink(string url)
    {
        try
        {
            var intent = new global::Android.Content.Intent(global::Android.Content.Intent.ActionView, global::Android.Net.Uri.Parse(url));
            intent.AddFlags(global::Android.Content.ActivityFlags.NewTask);
            global::Android.App.Application.Context.StartActivity(intent);
        }
        catch { /* no browser */ }
    }

    // ══════════════════════════════ Messages ══════════════════════════════

    /// <summary>A message for the user: the screens show it as a snackbar.</summary>
    public void Notify(string title, string body = "") => Host.StateWriter.Notice(title, body);

    // ══════════════════════════════ Formatting ══════════════════════════════

    public static string Bytes(long bytes) => bytes switch
    {
        >= 1L << 40 => $"{bytes / (double)(1L << 40):0.##} TB",
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.##} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0.#} MB",
        >= 1L << 10 => $"{bytes / 1024.0:0.#} KB",
        _ => $"{bytes} B",
    };

    public static string Rate(long bytesPerSecond) => Bytes(bytesPerSecond) + "/s";

    public static string CountryName(string code)
    {
        try { return new RegionInfo(code).EnglishName; }
        catch { return code.ToUpperInvariant(); }
    }

    public static string Ago(DateTimeOffset when)
    {
        var d = DateTimeOffset.UtcNow - when;
        return d.TotalMinutes < 1 ? "just now"
            : d.TotalHours < 1 ? $"{(int)d.TotalMinutes} min ago"
            : d.TotalDays < 1 ? $"{(int)d.TotalHours}h ago"
            : $"{(int)d.TotalDays}d ago";
    }
}
