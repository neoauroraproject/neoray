using Neoray.Engine.Models;
using Neoray.Protocols.Models;
using Neoray.Protocols.Parsing;

namespace Neoray.Engine.Services;

/// <summary>
/// Fetches subscription URLs, parses nodes via Neoray.Protocols, and schedules auto-updates.
/// </summary>
public sealed class SubscriptionService : IAsyncDisposable
{
    private readonly DatabaseService _db;
    private readonly HttpClient _http;
    private readonly Dictionary<string, CancellationTokenSource> _timers = new(StringComparer.Ordinal);
    private readonly object _sync = new();
    private bool _ownsHttp;

    public SubscriptionService(DatabaseService db, HttpClient? httpClient = null)
    {
        _db = db;
        if (httpClient is null)
        {
            _http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("Neoray/1.0");
            _ownsHttp = true;
        }
        else
        {
            _http = httpClient;
        }
    }

    /// <summary>This device as panels see it (User-Agent and the HWID headers). Null in tests: nothing extra is sent.</summary>
    public DeviceIdentity? Device { get; set; }

    public event EventHandler<SubscriptionUpdatedEventArgs>? Updated;

    public event EventHandler<SubscriptionErrorEventArgs>? Error;

    /// <summary>
    /// Imports a single share link or multi-link clipboard text into a local group.
    /// </summary>
    public async Task<IReadOnlyList<ProfileEntity>> ImportShareLinksAsync(
        string text,
        string groupId,
        CancellationToken cancellationToken = default)
    {
        // Links, a WireGuard / OpenVPN file, or an Xray / sing-box JSON config.
        var profiles = SubscriptionBodyParser.Parse(text);
        if (profiles.Count == 0)
            return [];

        var entities = profiles.Select(p => ProfileMapper.FromProxyProfile(p, groupId)).ToList();
        await _db.UpsertProfilesAsync(entities, cancellationToken).ConfigureAwait(false);
        return entities;
    }

    /// <summary>
    /// Creates or updates a subscription group and fetches nodes once. A new group whose first
    /// fetch fails is removed again.
    /// </summary>
    public async Task<GroupEntity> AddOrUpdateSubscriptionAsync(
        string name,
        string url,
        int autoUpdateMinutes = 360,
        string? existingGroupId = null,
        CancellationToken cancellationToken = default)
    {
        var group = new GroupEntity
        {
            Id = existingGroupId ?? Guid.NewGuid().ToString("N"),
            Name = name,
            Type = GroupType.Subscription,
            Url = url,
            AutoUpdateMinutes = autoUpdateMinutes,
        };
        await _db.UpsertGroupAsync(group, cancellationToken).ConfigureAwait(false);
        try
        {
            await RefreshAsync(group.Id, cancellationToken).ConfigureAwait(false);
        }
        catch when (existingGroupId is null)
        {
            // A link that never worked must not stay behind as an empty subscription.
            await DeleteAsync(group.Id, CancellationToken.None).ConfigureAwait(false);
            throw;
        }
        ScheduleAutoUpdate(group);
        return group;
    }

    public Task<int> RefreshAsync(string groupId, CancellationToken cancellationToken = default) =>
        RefreshAsync(groupId, SubscriptionFetchMode.Direct, null, cancellationToken);

    /// <summary>
    /// Fetches a subscription either directly (ignoring any system proxy) or through the
    /// running core. Fetching via the tunnel falls back to direct when the core is not
    /// reachable, mirroring v2rayN's behaviour so a broken tunnel never blocks updates.
    /// </summary>
    public async Task<int> RefreshAsync(
        string groupId,
        SubscriptionFetchMode mode,
        AppSettings? settings,
        CancellationToken cancellationToken = default)
    {
        var group = await _db.GetGroupAsync(groupId, cancellationToken).ConfigureAwait(false)
                    ?? throw new InvalidOperationException($"Group '{groupId}' not found.");

        if (string.IsNullOrWhiteSpace(group.Url))
            throw new InvalidOperationException("Subscription group has no URL.");

        settings ??= await _db.GetSettingsAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var (bytes, contentType, headers) = await FetchAsync(group.Url, mode, settings, cancellationToken)
                .ConfigureAwait(false);

            List<ProxyProfile> profiles;
            try
            {
                profiles = SubscriptionBodyParser.Parse(bytes, contentType);
            }
            catch
            {
                var text = System.Text.Encoding.UTF8.GetString(bytes);
                profiles = ShareLinkParser.ParseMany(text);
            }

            await _db.ReplaceGroupProfilesAsync(groupId, profiles, cancellationToken).ConfigureAwait(false);
            group.LastUpdatedUtc = DateTimeOffset.UtcNow;
            await _db.UpsertGroupAsync(group, cancellationToken).ConfigureAwait(false);
            await SaveHeadersAsync(groupId, headers, cancellationToken).ConfigureAwait(false);

            Updated?.Invoke(this, new SubscriptionUpdatedEventArgs(groupId, profiles.Count));
            if (headers.UserInfo is not null)
                UsageUpdated?.Invoke(this, groupId);
            return profiles.Count;
        }
        catch (Exception ex)
        {
            Error?.Invoke(this, new SubscriptionErrorEventArgs(groupId, ex));
            throw;
        }
    }

    /// <summary>
    /// Reads only the quota (<c>subscription-userinfo</c>) of a subscription: the server list
    /// stays as it is, so the selected server and its ping results survive. Returns null when
    /// the panel does not report a quota.
    /// </summary>
    public async Task<SubscriptionUserInfo?> RefreshUsageAsync(
        string groupId,
        SubscriptionFetchMode mode,
        AppSettings? settings,
        CancellationToken cancellationToken = default)
    {
        var group = await _db.GetGroupAsync(groupId, cancellationToken).ConfigureAwait(false)
                    ?? throw new InvalidOperationException($"Group '{groupId}' not found.");
        if (string.IsNullOrWhiteSpace(group.Url))
            return null;

        settings ??= await _db.GetSettingsAsync(cancellationToken).ConfigureAwait(false);
        var (_, _, headers) = await FetchAsync(group.Url, mode, settings, cancellationToken).ConfigureAwait(false);
        await SaveHeadersAsync(groupId, headers, cancellationToken).ConfigureAwait(false);
        if (headers.UserInfo is not null)
            UsageUpdated?.Invoke(this, groupId);
        return headers.UserInfo;
    }

    /// <summary>Raised after a quota reading was saved (group id). May fire on a background thread.</summary>
    public event EventHandler<string>? UsageUpdated;

    private async Task SaveHeadersAsync(string groupId, SubscriptionHeaders headers, CancellationToken cancellationToken)
    {
        try
        {
            if (headers.UserInfo is not null)
                await _db.AddUsageSnapshotAsync(groupId, headers.UserInfo, cancellationToken).ConfigureAwait(false);
            if (headers.Title is not null || headers.WebPageUrl is not null || headers.SupportUrl is not null || headers.UpdateIntervalHours is not null)
            {
                await _db.UpsertSubscriptionMetaAsync(
                    new SubscriptionMeta(groupId, headers.Title, headers.WebPageUrl, headers.SupportUrl, headers.UpdateIntervalHours),
                    cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Quota is extra information: never fail a server update because of it.
        }
    }

    private async Task<(byte[] Body, string? ContentType, SubscriptionHeaders Headers)> FetchAsync(
        string url,
        SubscriptionFetchMode mode,
        AppSettings? settings,
        CancellationToken cancellationToken)
    {
        var sendDevice = settings?.SendDeviceId ?? true;
        if (mode == SubscriptionFetchMode.ThroughCore && settings is not null)
        {
            try
            {
                using var viaCore = ConnectivityService.CreateClient(settings, throughCore: true, TimeSpan.FromSeconds(45));
                return await GetAsync(viaCore, url, sendDevice, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (SubscriptionDeviceException)
            {
                throw; // the panel answered; asking again directly gets the same answer
            }
            catch
            {
                // Fail open: a dead tunnel must not stop the user from refreshing.
            }
        }

        if (settings is not null)
        {
            using var direct = ConnectivityService.CreateClient(settings, throughCore: false, TimeSpan.FromSeconds(45));
            return await GetAsync(direct, url, sendDevice, cancellationToken).ConfigureAwait(false);
        }

        return await GetAsync(_http, url, sendDevice, cancellationToken).ConfigureAwait(false);
    }

    private async Task<(byte[] Body, string? ContentType, SubscriptionHeaders Headers)> GetAsync(
        HttpClient client,
        string url,
        bool sendDevice,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        Device?.Apply(request, sendDevice);
        using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        ThrowIfDeviceRefused(response);
        response.EnsureSuccessStatusCode();
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        return (bytes, response.Content.Headers.ContentType?.MediaType, SubscriptionHeaders.From(response));
    }

    /// <summary>
    /// Panels with a device limit say so in headers, on an error page or beside a list of fake servers.
    /// Either way the servers already here stay, and the user gets the real reason.
    /// </summary>
    private static void ThrowIfDeviceRefused(HttpResponseMessage response)
    {
        bool Says(string name) => response.Headers.TryGetValues(name, out var v)
                                  && v.Any(x => x.Trim().Equals("true", StringComparison.OrdinalIgnoreCase));
        if (Says("x-hwid-max-devices-reached") || Says("x-hwid-limit"))
            throw new SubscriptionDeviceException("This subscription has reached its device limit. Ask your provider to remove an old device.");
        if (Says("x-hwid-not-supported"))
            throw new SubscriptionDeviceException("This subscription needs a device ID. Turn on Settings → Send device ID to subscriptions.");
    }

    /// <summary>
    /// Starts PeriodicTimer loops for all subscription groups with AutoUpdateMinutes &gt; 0.
    /// </summary>
    public async Task StartSchedulersAsync(CancellationToken cancellationToken = default)
    {
        var groups = await _db.ListGroupsAsync(cancellationToken).ConfigureAwait(false);
        foreach (var g in groups.Where(g => g.Type == GroupType.Subscription && g.AutoUpdateMinutes > 0))
            ScheduleAutoUpdate(g);
    }

    /// <summary>
    /// Removes a subscription (or any group) and every server in it: its auto-update loop stops
    /// first so a running timer cannot re-create servers for a group that no longer exists.
    /// </summary>
    public async Task DeleteAsync(string groupId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(groupId);
        StopScheduler(groupId);
        await _db.DeleteGroupAsync(groupId, cancellationToken).ConfigureAwait(false);
    }

    public void StopScheduler(string groupId)
    {
        lock (_sync)
        {
            if (_timers.Remove(groupId, out var cts))
            {
                cts.Cancel();
                cts.Dispose();
            }
        }
    }

    public void StopAllSchedulers()
    {
        lock (_sync)
        {
            foreach (var cts in _timers.Values)
            {
                cts.Cancel();
                cts.Dispose();
            }

            _timers.Clear();
        }
    }

    /// <summary>Applies a changed update interval right away (0 stops the timer).</summary>
    public void Reschedule(GroupEntity group)
    {
        ArgumentNullException.ThrowIfNull(group);
        StopScheduler(group.Id);
        if (group.Type == GroupType.Subscription)
            ScheduleAutoUpdate(group);
    }

    private void ScheduleAutoUpdate(GroupEntity group)
    {
        if (group.AutoUpdateMinutes <= 0 || string.IsNullOrWhiteSpace(group.Url))
            return;

        StopScheduler(group.Id);

        var cts = new CancellationTokenSource();
        lock (_sync)
        {
            _timers[group.Id] = cts;
        }

        _ = RunPeriodicAsync(group.Id, TimeSpan.FromMinutes(group.AutoUpdateMinutes), cts.Token);
    }

    private async Task RunPeriodicAsync(string groupId, TimeSpan interval, CancellationToken token)
    {
        try
        {
            using var timer = new PeriodicTimer(interval);
            while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
            {
                try
                {
                    await RefreshAsync(groupId, token).ConfigureAwait(false);
                }
                catch
                {
                    // Error event already raised inside RefreshAsync
                }
            }
        }
        catch (OperationCanceledException)
        {
            // expected
        }
    }

    public ValueTask DisposeAsync()
    {
        StopAllSchedulers();
        if (_ownsHttp)
            _http.Dispose();
        return ValueTask.CompletedTask;
    }
}

public enum SubscriptionFetchMode
{
    /// <summary>Bypass every proxy, including the system proxy Neoray may have installed.</summary>
    Direct,

    /// <summary>Route the fetch through the local mixed inbound of the running core.</summary>
    ThroughCore,
}

public sealed class SubscriptionUpdatedEventArgs(string groupId, int profileCount) : EventArgs
{
    public string GroupId { get; } = groupId;
    public int ProfileCount { get; } = profileCount;
}

public sealed class SubscriptionErrorEventArgs(string groupId, Exception exception) : EventArgs
{
    public string GroupId { get; } = groupId;
    public Exception Exception { get; } = exception;
}
