using System.Collections.ObjectModel;
using System.Diagnostics;
using Socket = System.Net.Sockets.Socket;
using SocketType = System.Net.Sockets.SocketType;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Neoray.Engine;
using Neoray.Engine.Locking;
using Neoray.Engine.Models;
using Neoray.Engine.Services;
using Neoray.Protocols.Models;
using Neoray.Protocols.Parsing;

namespace Neoray.Android.ViewModels;

public sealed partial class MobileViewModel
{
    public ObservableCollection<ProfileRow> Profiles { get; } = [];
    public ObservableCollection<GroupTab> GroupTabs { get; } = [];
    public ObservableCollection<GroupTab> HomeSections { get; } = [];

    [ObservableProperty] private GroupTab? _selectedGroupTab;

    [ObservableProperty] private string _searchText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedRow), nameof(ConnectTargetText), nameof(SelectedServerMeta),
        nameof(SelectedServerFlag), nameof(PingValue), nameof(HasPing))]
    private string? _selectedProfileId;

    public bool HasProfiles => _allRows.Count > 0;

    public ProfileRow? SelectedRow => _allRows.FirstOrDefault(r => r.Id == SelectedProfileId) ?? _allRows.FirstOrDefault();

    public string? SelectedServerFlag => UsesAutoServer
        ? (string.IsNullOrEmpty(SmartLocation) ? null : SmartLocation)
        : SelectedRow?.FlagCode;

    /// <summary>The line on the connect card: what pressing connect will do.</summary>
    public string ConnectTargetText =>
        UsesAutoServer ? (string.IsNullOrEmpty(SmartLocation) ? "Fastest server" : $"Fastest in {SmartLocationLabel}")
        : SelectedRow?.DisplayName ?? "Select a server";

    public string SelectedServerMeta =>
        UsesAutoServer ? $"{ConnectProfiles.First(p => p.Id == ConnectProfileId).Title} picks the server"
        : SelectedRow?.Meta ?? "Paste a link or open Servers";

    public string PingValue => SelectedRow?.LatencyMs is > 0 and var ms ? ms.ToString() : "—";
    public bool HasPing => SelectedRow?.LatencyMs is > 0;

    partial void OnSelectedProfileIdChanged(string? value)
    {
        foreach (var r in _allRows) r.IsSelected = r.Id == value;
    }

    partial void OnSearchTextChanged(string value) => RebuildTabs();

    partial void OnConnectProfileIdChanging(string value) => NotifyTarget();
    private void NotifyTarget()
    {
        Neoray.Android.Host.Ui.Post(() =>
        {
            OnPropertyChanged(nameof(ConnectTargetText));
            OnPropertyChanged(nameof(SelectedServerMeta));
            OnPropertyChanged(nameof(SelectedServerFlag));
        });
    }

    partial void OnSmartLocationChanging(string value) => NotifyTarget();

    private async Task SelectServerAsync(string id)
    {
        SelectedProfileId = id;
        _settings.SelectedProfileId = id;
        await SaveSettingsAsync();
    }

    /// <summary>Reads every group, server and quota from the database and rebuilds the lists.</summary>
    private async Task ReloadAsync()
    {
        _groups = (await _db.ListGroupsAsync()).ToList();
        _serviceGroups = await _db.GetServiceGroupsAsync();
        _usage = await _db.GetLatestUsageAsync();
        var keep = _allRows.ToDictionary(r => r.Id, r => r.LatencyMs);
        var rows = new List<ProfileRow>();
        foreach (var p in await _db.ListProfilesAsync())
        {
            var isProtected = _serviceGroups.ContainsKey(p.GroupId);
            rows.Add(new ProfileRow(p.Id, p.Name, p.Protocol.ToString(), p.GroupId,
                keep.TryGetValue(p.Id, out var l) && l is not null ? l : p.LatencyMs)
            {
                FlagCode = CountryHint.FromName(p.Name),
                IsProtected = isProtected,
                Meta = isProtected ? $"{p.Protocol} · {(LockPolicy.IsLock(_serviceGroups[p.GroupId]) ? "Locked" : "Service")}" : Describe(p),
            });
        }
        _allRows = rows;
        if (SelectedProfileId is not null && _allRows.All(r => r.Id != SelectedProfileId))
            SelectedProfileId = null;
        foreach (var r in _allRows) r.IsSelected = r.Id == SelectedProfileId;

        Profiles.Clear();
        foreach (var r in _allRows) Profiles.Add(r);
        RebuildTabs();
        RebuildLocations();
        RebuildUsage();
        MarkLive();
        OnPropertyChanged(nameof(HasProfiles));
        OnPropertyChanged(nameof(SelectedRow));
        OnPropertyChanged(nameof(ConnectTargetText));
        OnPropertyChanged(nameof(SelectedServerMeta));
        OnPropertyChanged(nameof(SelectedServerFlag));
        OnPropertyChanged(nameof(PingValue));
        OnPropertyChanged(nameof(HasPing));
    }

    private void RebuildTabs()
    {
        var selectedId = SelectedGroupTab?.Id;
        var q = SearchText?.Trim() ?? "";
        bool Match(ProfileRow r) => q.Length == 0 || r.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase)
                                    || r.Type.Contains(q, StringComparison.OrdinalIgnoreCase);

        GroupTabs.Clear();
        HomeSections.Clear();
        GroupTabs.Add(new GroupTab("__all__", "All", _allRows.Count, isAll: true)
        {
            Profiles = new ObservableCollection<ProfileRow>(_allRows.Where(Match)),
        });
        foreach (var g in _groups.OrderBy(g => g.SortOrder))
        {
            var members = _allRows.Where(r => r.GroupId == g.Id).ToList();
            var isSub = g.Type == GroupType.Subscription;
            _serviceGroups.TryGetValue(g.Id, out var provider);
            var isProtected = provider is not null;
            var host = isSub && !isProtected && Uri.TryCreate(g.Url, UriKind.Absolute, out var u) ? u.Host : null;
            var name = g.Name.Trim();
            if (host is not null && (name.Length == 0 || name.Equals("Subscription", StringComparison.OrdinalIgnoreCase)))
                name = host;
            var tab = new GroupTab(g.Id, name, members.Count, isAll: false)
            {
                IsSubscription = isSub,
                IsProtected = isProtected,
                SourceText = LockPolicy.IsLock(provider) ? "Locked config" : isProtected ? "Added with a service code"
                    : host ?? "Added by hand",
                UpdatedText = isSub && g.LastUpdatedUtc is { } at
                    ? $"Updated {Ago(at)}" + (g.AutoUpdateMinutes > 0 ? $" · auto every {Every(g.AutoUpdateMinutes)}" : "")
                    : null,
                Profiles = new ObservableCollection<ProfileRow>(members.Where(Match)),
            };
            if (_usage.TryGetValue(g.Id, out var snap)) ApplyQuota(tab, snap);
            GroupTabs.Add(tab);
            if (tab.Profiles.Count > 0) HomeSections.Add(tab);
        }
        SelectedGroupTab = GroupTabs.FirstOrDefault(t => t.Id == selectedId) ?? GroupTabs[0];
    }

    private static string Every(int minutes) => minutes % 60 == 0 ? $"{minutes / 60}h" : $"{minutes} min";

    private static void ApplyQuota(GroupTab tab, UsageSnapshot s)
    {
        var parts = new List<string>();
        if (s.Total > 0)
        {
            var left = Math.Max(0, s.Total - s.Upload - s.Download);
            parts.Add($"{Bytes(left)} left");
            tab.QuotaPercent = 100.0 * left / s.Total;
            tab.QuotaWarn = tab.QuotaPercent < 20;
            tab.QuotaBad = tab.QuotaPercent < 5;
        }
        else
        {
            tab.QuotaPercent = 100;
        }
        if (s.Expire is { } exp)
        {
            var days = (int)Math.Ceiling((exp - DateTimeOffset.UtcNow).TotalDays);
            parts.Add(days <= 0 ? "expired" : $"{days}d");
            if (days <= 3) tab.QuotaBad = true;
        }
        tab.QuotaText = parts.Count == 0 ? null : string.Join(" · ", parts);
    }

    private static string Describe(ProfileEntity p)
    {
        if (p.Protocol == ProtocolType.WireGuard) return "WireGuard · UDP";
        try
        {
            var pp = ProfileMapper.ToProxyProfile(p);
            var sec = string.IsNullOrWhiteSpace(pp.Security) || pp.Security is "none" or "0"
                ? (p.Protocol is ProtocolType.Hysteria or ProtocolType.Hysteria2 or ProtocolType.TUIC ? "TLS" : "")
                : pp.Security.ToUpperInvariant();
            var net = string.IsNullOrWhiteSpace(pp.Network)
                ? (p.Protocol is ProtocolType.Hysteria or ProtocolType.Hysteria2 or ProtocolType.TUIC ? "QUIC" : "TCP")
                : pp.Network.ToUpperInvariant();
            // "Shadowsocks · TCP", "VLESS · REALITY · TCP": no security means nothing to show.
            return sec.Length == 0 ? $"{p.Protocol} · {net}" : $"{p.Protocol} · {sec} · {net}";
        }
        catch
        {
            return p.Protocol.ToString();
        }
    }

    [RelayCommand]
    private void ToggleSection(string id)
    {
        if (HomeSections.FirstOrDefault(t => t.Id == id) is { } t) t.IsExpanded = !t.IsExpanded;
    }

    // ── Details sheet ──

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ViewedRow), nameof(HasViewedRow), nameof(ViewedIsLive), nameof(ViewedStatusText), nameof(ViewedConnectText))]
    private string? _viewedProfileId;

    [ObservableProperty] private bool _isDetailSheetOpen;

    public ProfileRow? ViewedRow => ViewedProfileId is { } id ? _allRows.FirstOrDefault(r => r.Id == id) : null;
    public bool HasViewedRow => ViewedRow is not null;
    public bool ViewedIsLive => ViewedRow?.IsLive == true;
    public string ViewedStatusText => ViewedIsLive ? "Connected" : ViewedRow?.IsDialing == true ? "Connecting…" : "Ready";

    public string ViewedConnectText =>
        ViewedIsLive ? "Disconnect"
        : ViewedRow?.IsDialing == true ? "Connecting…"
        : IsConnected ? "Switch to this server"
        : "Connect";

    /// <summary>Tap a row: it becomes the server Connect uses, and its details open.</summary>
    [RelayCommand]
    private async Task ViewProfile(string id)
    {
        foreach (var r in _allRows) r.IsViewed = r.Id == id;
        ViewedProfileId = id;
        IsDetailSheetOpen = true;
        if (!UsesAutoServer && !IsConnected && !IsConnecting) await SelectServerAsync(id);
    }

    [RelayCommand]
    private void CloseSheets()
    {
        IsAddSheetOpen = false;
        IsDetailSheetOpen = false;
    }

    [RelayCommand]
    private async Task ConnectViewed()
    {
        if (ViewedProfileId is not { } id) return;
        IsDetailSheetOpen = false;
        await ConnectProfile(id);
    }

    /// <summary>The server as a share link; null for protected servers and ones that can't be written.</summary>
    public async Task<string?> ProfileLinkAsync(string id)
    {
        var entity = await _db.GetProfileAsync(id);
        if (entity is null || _serviceGroups.ContainsKey(entity.GroupId)) return null;
        return ShareLinkWriter.ShareLink(ProfileMapper.ToProxyProfile(entity));
    }

    [RelayCommand]
    private async Task DeleteProfile(string id)
    {
        if (_liveProfileId == id && IsConnected) await DisconnectAsync(waitStopped: true);
        await _db.DeleteProfileAsync(id);
        IsDetailSheetOpen = false;
        await ReloadAsync();
        Notify("Server removed");
    }

    // ── Ping ──

    [RelayCommand]
    private Task PingGroup(string? groupId) =>
        PingRowsAsync((GroupTabs.FirstOrDefault(t => t.Id == groupId) ?? GroupTabs.FirstOrDefault())?.Profiles.ToList() ?? []);

    [RelayCommand]
    private Task TestProfilePing(string id) =>
        PingRowsAsync(_allRows.Where(r => r.Id == id).ToList());

    /// <summary>
    /// TCP connect time to each server, eight at a time. UDP-only protocols (Hysteria, TUIC,
    /// WireGuard) don't answer TCP and show "timeout".
    /// </summary>
    private async Task PingRowsAsync(IReadOnlyList<ProfileRow> rows)
    {
        if (rows.Count == 0) return;
        using var gate = new SemaphoreSlim(8);
        var entities = new Dictionary<string, ProfileEntity>();
        foreach (var r in rows)
            if (await _db.GetProfileAsync(r.Id) is { } e) entities[r.Id] = e;

        await Task.WhenAll(rows.Where(r => entities.ContainsKey(r.Id)).Select(async r =>
        {
            await gate.WaitAsync();
            try
            {
                r.IsPingTesting = true;
                var e = entities[r.Id];
                var ms = await TcpPingAsync(e.Address, e.Port);
                r.LatencyMs = ms;
                await _db.UpdateLatencyAsync(r.Id, ms);
            }
            finally
            {
                r.IsPingTesting = false;
                gate.Release();
            }
        }));
        OnPropertyChanged(nameof(PingValue));
        OnPropertyChanged(nameof(HasPing));
    }

    private static async Task<int> TcpPingAsync(string host, int port)
    {
        if (string.IsNullOrWhiteSpace(host) || port <= 0) return -1;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            using var socket = new Socket(SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);
            var sw = Stopwatch.StartNew();
            await socket.ConnectAsync(host, port, cts.Token);
            return Math.Max(1, (int)sw.ElapsedMilliseconds);
        }
        catch
        {
            return -1;
        }
    }

    [RelayCommand]
    private async Task RefreshGroup(string? groupId)
    {
        if (groupId is null || groupId == "__all__") return;
        try
        {
            var count = await _subs.RefreshAsync(groupId);
            await ReloadAsync();
            Notify("Subscription updated", count == 1 ? "1 server" : $"{count} servers");
        }
        catch (Exception ex)
        {
            Notify("Couldn't update", ConnectivityService.Unwrap(ex).Message);
        }
    }

    // ══════════════════════════════ Import ══════════════════════════════

    [ObservableProperty] private bool _isAddSheetOpen;

    public sealed record ImportPeek(bool Ok, string Kind, string Label, bool NeedsPassword, int Count);

    private static bool IsSubscriptionUrl(string text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp)
        && !text.Contains('\n');

    /// <summary>What a pasted or scanned text is, before anything is added.</summary>
    public static ImportPeek Peek(string? raw)
    {
        var text = raw?.Trim() ?? "";
        if (text.Length == 0) return new(false, "none", "", false, 0);
        if (LockedConfig.IsLockedLink(text))
        {
            var needs = LockedConfig.PeekHeader(text)?.NeedsPassword == true;
            return new(true, "locked", needs ? "A locked config: enter its password to open it." : "A locked config: it opens here and its details stay hidden.", needs, 1);
        }
        if (IsSubscriptionUrl(text))
            return new(true, "subscription", "A subscription: Neoray fetches its servers and keeps them up to date.", false, 0);
        if (VpnConfigParser.ParseConfigFile(text) is { } vpn)
        {
            return vpn.Type == ProtocolType.WireGuard
                ? new(true, "wireguard", "A WireGuard config", false, 1)
                : new(false, "unsupported", $"{vpn.Type} configs work on Windows only. On Android use WireGuard or a proxy link.", false, 0);
        }
        var links = ShareLinkParser.ParseMany(text);
        var usable = links.Count(l => !IsWindowsOnly(l.Type));
        if (links.Count > 0 && usable == 0)
            return new(false, "unsupported", "These are Windows-only VPN servers (OpenVPN, L2TP…). On Android use WireGuard or a proxy link.", false, 0);
        return usable switch
        {
            0 => new(false, "none", "Nothing Neoray can read here.", false, 0),
            1 => new(true, "links", "1 server", false, 1),
            _ => new(true, "links", $"{usable} servers", false, usable),
        };
    }

    /// <summary>Classic system VPNs need Windows' own VPN client; sing-box on Android can't dial them.</summary>
    private static bool IsWindowsOnly(ProtocolType p) =>
        p is not (ProtocolType.VMess or ProtocolType.VLESS or ProtocolType.Shadowsocks or ProtocolType.Trojan
            or ProtocolType.Hysteria or ProtocolType.Hysteria2 or ProtocolType.TUIC or ProtocolType.Socks
            or ProtocolType.WireGuard or ProtocolType.Anytls or ProtocolType.Naive or ProtocolType.Http or ProtocolType.Custom);

    public sealed record ImportResult(int Added, string? FirstId, string Title, string Body);

    /// <summary>
    /// Adds a link, a list, a subscription, a WireGuard config or a locked config; with
    /// <paramref name="select"/> the first new server becomes the one Connect uses.
    /// </summary>
    public async Task<ImportResult> ImportAsync(string raw, string? password, string? name, bool select)
    {
        var text = raw.Trim();
        var peek = Peek(text);
        if (!peek.Ok) throw new InvalidOperationException(peek.Label.Length > 0 ? peek.Label : "Nothing Neoray can read here.");

        string title;
        var body = "";
        int count;
        string? firstId;
        if (peek.Kind == "locked")
        {
            var group = await ImportLockedAsync(text, password);
            var list = await _db.ListProfilesAsync(group.Id);
            firstId = list.FirstOrDefault()?.Id;
            count = list.Count;
            title = $"Added {group.Name}";
        }
        else if (peek.Kind == "subscription")
        {
            var groupName = string.IsNullOrWhiteSpace(name) ? new Uri(text).Host : name.Trim();
            var group = await _subs.AddOrUpdateSubscriptionAsync(groupName, text, 360);
            var list = await _db.ListProfilesAsync(group.Id);
            firstId = list.FirstOrDefault()?.Id;
            count = list.Count;
            title = count == 1 ? "Added 1 server" : $"Added {count} servers";
            body = groupName;
        }
        else
        {
            var groupId = await LocalGroupIdAsync();
            var added = (await _subs.ImportShareLinksAsync(text, groupId)).ToList();
            foreach (var p in added.Where(p => IsWindowsOnly(p.Protocol)))
                await _db.DeleteProfileAsync(p.Id);
            added.RemoveAll(p => IsWindowsOnly(p.Protocol));
            firstId = added.FirstOrDefault()?.Id;
            count = added.Count;
            title = count == 1 ? $"Added {ProfileRow.StripFlags(added[0].Name)}" : $"Added {count} servers";
        }

        await ReloadAsync();
        if (firstId is not null && (select || SelectedProfileId is null))
        {
            if (select && UsesAutoServer) ConnectProfileId = "Manual";
            await SelectServerAsync(firstId);
            if (select && count > 0)
            {
                var next = IsConnected || IsConnecting ? "Selected: reconnect to switch to it" : "Selected: tap Connect";
                body = body.Length > 0 ? $"{body} · {next}" : next;
            }
        }
        // A first ping, so the new servers don't sit there with a dash.
        var fresh = _allRows.Where(r => r.LatencyMs is null).Take(64).ToList();
        if (fresh.Count > 0) _ = PingRowsAsync(fresh);
        return new ImportResult(count, firstId, title, body);
    }

    private async Task<string> LocalGroupIdAsync()
    {
        var local = (await _db.ListGroupsAsync()).FirstOrDefault(g => g.Type == GroupType.Local && g.Remark is null);
        if (local is not null) return local.Id;
        var group = new GroupEntity { Name = "Local", Type = GroupType.Local };
        await _db.UpsertGroupAsync(group);
        return group.Id;
    }

    /// <summary>Same as AppEngine.ImportLockedAsync on Windows: its own group, marked with the expiry.</summary>
    private async Task<GroupEntity> ImportLockedAsync(string link, string? password)
    {
        if (LockPolicy.Clock(_paths) is { } clock && !clock.Check(DateTimeOffset.UtcNow))
            throw new InvalidOperationException("This device's clock was turned back, so locked configs are paused. Set the correct time and try again.");
        var opened = LockedConfig.Open(link, string.IsNullOrEmpty(password) ? null : password, DateTimeOffset.UtcNow);
        if (!opened.Ok || opened.Payload is not { } payload)
            throw new InvalidOperationException(opened.Error switch
            {
                LockError.PasswordRequired => "This config needs its password.",
                LockError.WrongPasswordOrTampered => "Wrong password, or the config was changed.",
                LockError.Expired => "This locked config has expired. Ask whoever shared it for a new one.",
                _ => "This locked config can't be opened.",
            });

        var group = new GroupEntity
        {
            Name = string.IsNullOrWhiteSpace(payload.Name) ? "Locked config" : payload.Name!,
            Type = GroupType.Local,
            Remark = "lock:" + payload.LockId,
        };
        await _db.UpsertGroupAsync(group);
        await _db.MarkServiceGroupAsync(group.Id, LockPolicy.ProviderFor(payload.ExpiresUtc));
        var added = await _subs.ImportShareLinksAsync(payload.ShareLink, group.Id);
        if (added.Count == 0)
        {
            await _db.DeleteGroupAsync(group.Id);
            throw new InvalidOperationException("The locked config opened, but the server inside isn't supported.");
        }
        var names = payload.Names is { Count: > 0 } list && list.Count == added.Count ? list : null;
        for (var i = 0; i < added.Count; i++)
        {
            added[i].Name = names is not null && !string.IsNullOrWhiteSpace(names[i]) ? names[i].Trim()
                : string.IsNullOrWhiteSpace(payload.Name) ? $"Locked server {i + 1}"
                : added.Count == 1 ? payload.Name!.Trim()
                : $"{payload.Name!.Trim()} {i + 1}";
            await _db.UpsertProfileAsync(added[i]);
        }
        return group;
    }
}
