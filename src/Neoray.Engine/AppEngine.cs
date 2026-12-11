using Neoray.Engine.Models;
using Neoray.Engine.Safeguard;
using Neoray.Engine.Services;

namespace Neoray.Engine;

/// <summary>
/// Facade that owns all engine services for the UI layer.
/// </summary>
public sealed class AppEngine : IAsyncDisposable
{
    private bool _initialized;

    public AppEngine(string? dataRootOverride = null)
    {
        Paths = new PathsService(dataRootOverride);
        Database = new DatabaseService(Paths);
        CoreHost = new CoreHost();
        CoreSelector = new CoreSelector();
        SingBoxConfig = new SingBoxConfigBuilder { RuleSetDir = Paths.Geo };
        XrayConfig = new XrayConfigBuilder { GeoDir = Paths.Bin };
        GeoRules = new GeoRuleService(Paths);
        SystemProxy = new SystemProxyService();
        Tun = new TunService();
        Connectivity = new ConnectivityService();
        Safeguard = new SafeguardService(Paths, new GeoLocator());
        Traffic = new TrafficMonitor();
        Connection = new ConnectionService(
            Paths, Database, CoreSelector, SingBoxConfig, XrayConfig, CoreHost, SystemProxy, Tun, Connectivity, Safeguard, Traffic, GeoRules);
        Subscriptions = new SubscriptionService(Database);
        Accounting = new TrafficAccountant(Database, Traffic, Connection);
        Assets = new AssetDownloader(Paths);
        SpeedTest = new SpeedTestService(Paths);
        Ookla = new OoklaSpeedTestService(Paths);
        Smart = new SmartConnectService(SpeedTest, Connection);
        AiAccess = new AiAccessService();
        Updates = new AppUpdateService(Paths);
    }

    public PathsService Paths { get; }
    public GeoRuleService GeoRules { get; }
    public DatabaseService Database { get; }
    public CoreHost CoreHost { get; }
    public CoreSelector CoreSelector { get; }
    public SingBoxConfigBuilder SingBoxConfig { get; }
    public XrayConfigBuilder XrayConfig { get; }
    public SystemProxyService SystemProxy { get; }
    public TunService Tun { get; }
    public ConnectivityService Connectivity { get; }
    public ConnectionService Connection { get; }
    public SafeguardService Safeguard { get; }
    public TrafficMonitor Traffic { get; }
    public SubscriptionService Subscriptions { get; }
    public TrafficAccountant Accounting { get; }
    public AssetDownloader Assets { get; }
    public SpeedTestService SpeedTest { get; }
    public OoklaSpeedTestService Ookla { get; }
    public SmartConnectService Smart { get; }
    public AiAccessService AiAccess { get; }
    public AppUpdateService Updates { get; }

    public ConnectionState State => Connection.State;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_initialized)
            return;

        Paths.EnsureDirectories();

        // A previous session that crashed may have left the time zone / region / location
        // switched, or the system proxy pointing at a core that no longer runs.
        try { Safeguard.RecoverFromCrash(); } catch { /* best effort */ }

        await Database.InitializeAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var settings = await Database.GetSettingsAsync(cancellationToken).ConfigureAwait(false);
            SystemProxy.ClearIfStale("127.0.0.1", settings.MixedPort);
        }
        catch
        {
            // best effort
        }
        await Subscriptions.StartSchedulersAsync(cancellationToken).ConfigureAwait(false);
        _initialized = true;
    }

    /// <summary>
    /// Connect using the given profile id, or the last selected profile from settings.
    /// </summary>
    public Task ConnectAsync(string? profileId = null, CancellationToken cancellationToken = default) =>
        Connection.ConnectAsync(profileId, cancellationToken);

    public Task DisconnectAsync(CancellationToken cancellationToken = default) =>
        Connection.DisconnectAsync(cancellationToken);

    /// <summary>
    /// Import share links (clipboard) into a group. Creates/uses Local group when groupId is null.
    /// </summary>
    public async Task<IReadOnlyList<ProfileEntity>> ImportAsync(
        string shareText,
        string? groupId = null,
        CancellationToken cancellationToken = default)
    {
        await EnsureInitAsync(cancellationToken).ConfigureAwait(false);
        groupId ??= await ResolveLocalGroupIdAsync(cancellationToken).ConfigureAwait(false);
        return await Subscriptions.ImportShareLinksAsync(shareText, groupId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Add a subscription URL and fetch nodes.
    /// </summary>
    public async Task<GroupEntity> ImportSubscriptionAsync(
        string name,
        string url,
        int autoUpdateMinutes = 360,
        CancellationToken cancellationToken = default)
    {
        await EnsureInitAsync(cancellationToken).ConfigureAwait(false);
        return await Subscriptions.AddOrUpdateSubscriptionAsync(name, url, autoUpdateMinutes, cancellationToken: cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<AppSettings> GetSettingsAsync(CancellationToken cancellationToken = default)
    {
        await EnsureInitAsync(cancellationToken).ConfigureAwait(false);
        var settings = await Database.GetSettingsAsync(cancellationToken).ConfigureAwait(false);
        // Early builds pointed updates at a placeholder repo.
        if (string.IsNullOrWhiteSpace(settings.UpdateRepo) || settings.UpdateRepo == "neo-studio/Neoray")
            settings.UpdateRepo = "neoauroraproject/neoray";
        return settings;
    }

    public async Task SaveSettingsAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        await EnsureInitAsync(cancellationToken).ConfigureAwait(false);
        await Database.SaveSettingsAsync(settings, cancellationToken).ConfigureAwait(false);
    }

    public async Task SelectProfileAsync(string profileId, CancellationToken cancellationToken = default)
    {
        await EnsureInitAsync(cancellationToken).ConfigureAwait(false);
        var settings = await Database.GetSettingsAsync(cancellationToken).ConfigureAwait(false);
        settings.SelectedProfileId = profileId;
        await Database.SaveSettingsAsync(settings, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Per-node download speed test (spins a temporary sing-box for this single profile).</summary>
    public async Task<ProfileSpeedResult> MeasureProfileSpeedAsync(string profileId, CancellationToken cancellationToken = default)
    {
        await EnsureInitAsync(cancellationToken).ConfigureAwait(false);

        // A temporary core cannot dial out while the active tunnel owns the default route:
        // its traffic would loop back into the tunnel and time out.
        if (Tun.IsEnabled && Connection.State == ConnectionState.Connected)
            return ProfileSpeedResult.Fail("Per-node speed test is unavailable while TUN is connected. Disconnect or switch to PROXY mode.");

        var entity = await Database.GetProfileAsync(profileId, cancellationToken).ConfigureAwait(false)
                     ?? throw new InvalidOperationException($"Profile '{profileId}' not found.");
        var profile = ProfileMapper.ToProxyProfile(entity);
        var settings = await GetSettingsAsync(cancellationToken).ConfigureAwait(false);
        return await SpeedTest.MeasureDownloadForProfileAsync(profile, settings, cancellationToken).ConfigureAwait(false);
    }

    private async Task EnsureInitAsync(CancellationToken cancellationToken)
    {
        if (!_initialized)
            await InitializeAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<string> ResolveLocalGroupIdAsync(CancellationToken cancellationToken)
    {
        var groups = await Database.ListGroupsAsync(cancellationToken).ConfigureAwait(false);
        var local = groups.FirstOrDefault(g => g.Type == GroupType.Local);
        if (local is not null)
            return local.Id;

        var created = new GroupEntity { Name = "Local", Type = GroupType.Local };
        await Database.UpsertGroupAsync(created, cancellationToken).ConfigureAwait(false);
        return created.Id;
    }

    public async ValueTask DisposeAsync()
    {
        await Connection.DisposeAsync().ConfigureAwait(false);
        try { await Accounting.DisposeAsync().ConfigureAwait(false); } catch { /* best effort: last few seconds of traffic */ }
        await Safeguard.DisposeAsync().ConfigureAwait(false);
        await Subscriptions.DisposeAsync().ConfigureAwait(false);
        Assets.Dispose();
        Updates.Dispose();
        await Database.DisposeAsync().ConfigureAwait(false);
    }
}
