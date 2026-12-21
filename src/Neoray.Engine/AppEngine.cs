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
        Services = Branding.ServiceCatalog.Load();
    }

    /// <summary>VPN services this build adds with one code (HMRay, or a white-label list).</summary>
    public Branding.ServiceCatalog Services { get; }

    /// <summary>
    /// Adds a service's subscription from its code alone. Tries each of the service's panel
    /// addresses in turn; the subscription is marked so its servers stay hidden and unshareable.
    /// </summary>
    public async Task<GroupEntity> ImportServiceCodeAsync(Branding.ServiceCode code, CancellationToken cancellationToken = default)
    {
        await EnsureInitAsync(cancellationToken).ConfigureAwait(false);
        var urls = code.Provider.SubscriptionUrls(code.Token).ToList();
        if (urls.Count == 0)
            throw new InvalidOperationException($"{code.Provider.Name} codes aren't set up in this version yet.");

        var groups = await Database.ListGroupsAsync(cancellationToken).ConfigureAwait(false);
        var existing = groups.FirstOrDefault(g => g.Url is not null && urls.Contains(g.Url, StringComparer.OrdinalIgnoreCase));
        var groupId = existing?.Id;
        Exception? last = null;
        foreach (var url in urls)
        {
            try
            {
                var group = await Subscriptions.AddOrUpdateSubscriptionAsync(
                    existing?.Name ?? code.Provider.Name, url, 360, groupId, cancellationToken).ConfigureAwait(false);
                await Database.MarkServiceGroupAsync(group.Id, code.Provider.Id, cancellationToken).ConfigureAwait(false);
                return group;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                last = ex;
                groupId ??= (await Database.ListGroupsAsync(cancellationToken).ConfigureAwait(false))
                    .FirstOrDefault(g => string.Equals(g.Url, url, StringComparison.OrdinalIgnoreCase))?.Id;
            }
        }
        if (existing is null && groupId is not null)
            await Database.DeleteGroupAsync(groupId, cancellationToken).ConfigureAwait(false);
        throw new InvalidOperationException($"Couldn't reach {code.Provider.Name}. Check the code, or try again in a minute.", last);
    }

    /// <summary>
    /// Adds a locked config: it lands in its own group, marked with its expiry, so connecting checks
    /// the date and the PC clock every time and the server's details are never shown.
    /// </summary>
    public async Task<GroupEntity> ImportLockedAsync(Locking.LockedPayload payload, CancellationToken cancellationToken = default)
    {
        await EnsureInitAsync(cancellationToken).ConfigureAwait(false);
        var group = new GroupEntity
        {
            Name = string.IsNullOrWhiteSpace(payload.Name) ? "Locked config" : payload.Name!,
            Type = GroupType.Local,
            Remark = "lock:" + payload.LockId,
        };
        await Database.UpsertGroupAsync(group, cancellationToken).ConfigureAwait(false);
        await Database.MarkServiceGroupAsync(group.Id, Locking.LockPolicy.ProviderFor(payload.ExpiresUtc), cancellationToken).ConfigureAwait(false);
        var added = await Subscriptions.ImportShareLinksAsync(payload.ShareLink, group.Id, cancellationToken).ConfigureAwait(false);
        if (added.Count == 0)
        {
            await Database.DeleteGroupAsync(group.Id, cancellationToken).ConfigureAwait(false);
            throw new InvalidOperationException("The locked config opened, but the server inside isn't supported.");
        }
        // Names come from the lock, never from the links inside (a link's own remark can carry an address).
        // A group lock (0.2.3+) names each server; otherwise every server gets the lock's name.
        var names = payload.Names is { Count: > 0 } list && list.Count == added.Count ? list : null;
        for (var i = 0; i < added.Count; i++)
        {
            var name = names is not null && !string.IsNullOrWhiteSpace(names[i]) ? names[i].Trim()
                : string.IsNullOrWhiteSpace(payload.Name) ? $"Locked server {i + 1}"
                : added.Count == 1 ? payload.Name!.Trim()
                : $"{payload.Name!.Trim()} {i + 1}";
            added[i].Name = name;
            await Database.UpsertProfileAsync(added[i], cancellationToken).ConfigureAwait(false);
        }
        return group;
    }

    /// <summary>Group id → service id for every subscription added by code.</summary>
    public async Task<IReadOnlyDictionary<string, string>> GetServiceGroupsAsync(CancellationToken cancellationToken = default)
    {
        await EnsureInitAsync(cancellationToken).ConfigureAwait(false);
        return await Database.GetServiceGroupsAsync(cancellationToken).ConfigureAwait(false);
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

    private readonly object _initSync = new();
    private Task? _initTask;

    /// <summary>
    /// Safe to call from several places at once (the app shell and the window both do at launch):
    /// they all wait for the one run, so nothing looks for a core before the bundled ones are copied.
    /// </summary>
    public Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_initialized)
            return Task.CompletedTask;
        lock (_initSync)
        {
            if (_initTask is null || _initTask.IsFaulted || _initTask.IsCanceled)
                _initTask = InitializeCoreAsync(cancellationToken);
            return _initTask;
        }
    }

    private async Task InitializeCoreAsync(CancellationToken cancellationToken)
    {
        if (_initialized)
            return;

        Paths.EnsureDirectories();

        // The installer ships the cores: put them in place before anything looks for them.
        try { Assets.InstallBundled(); } catch { /* best effort: the download fallback still works */ }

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

        // Under TUN the tunnel's route sends sing-box.exe / xray.exe traffic direct, so a
        // temporary core reaches its own server instead of looping back into the tunnel.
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
