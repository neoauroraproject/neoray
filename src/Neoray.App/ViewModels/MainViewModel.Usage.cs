using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Neoray.App.Controls;
using Neoray.App.Services;
using Neoray.Engine.Models;
using Neoray.Engine.Services;

namespace Neoray.App.ViewModels;

/// <summary>
/// Subscriptions page: what each subscription has left (data and time), how fast it is being
/// used, and which servers used it. Quota comes from the panel's <c>subscription-userinfo</c>
/// header; per-day and per-server numbers are what this device measured.
/// </summary>
public partial class MainViewModel
{
    private static readonly TimeSpan QuotaCheckEvery = TimeSpan.FromMinutes(30);

    private readonly HashSet<string> _collapsedSections = new(StringComparer.Ordinal);
    private IReadOnlyDictionary<string, UsageSnapshot> _latestUsage = new Dictionary<string, UsageSnapshot>();
    private DispatcherTimer? _quotaTimer;
    private int _usageLoadVersion;
    private bool _usageReloadQueued;
    private bool _quotaChecking;

    /// <summary>One card per group, subscriptions first.</summary>
    public ObservableCollection<UsageCard> UsageCards { get; } = new();

    /// <summary>The home list's sections: one per group that has (matching) servers.</summary>
    public ObservableCollection<GroupTab> HomeSections { get; } = new();

    [ObservableProperty]
    private UsageCard? _selectedUsageCard;

    [ObservableProperty]
    private bool _isQuotaRefreshing;

    public bool HasUsageCards => UsageCards.Count > 0;

    private void InitUsage()
    {
        StartVpnTraffic();
        UsageCards.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasUsageCards));
        _engine.Subscriptions.UsageUpdated += (_, _) => Dispatcher.UIThread.Post(() => _ = LoadUsageAsync());
        _engine.Accounting.Flushed += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (IsUsageVisible)
                _ = LoadUsageAsync();
        });

        _quotaTimer = new DispatcherTimer { Interval = QuotaCheckEvery };
        _quotaTimer.Tick += (_, _) => _ = CheckAllQuotasAsync(quiet: true);
        _quotaTimer.Start();

        // First check shortly after start, once the UI and any auto-connect have settled.
        DispatcherTimer.RunOnce(() => _ = CheckAllQuotasAsync(quiet: true), TimeSpan.FromSeconds(8));
        DispatcherTimer.RunOnce(() => _ = LoadUsageAsync(), TimeSpan.FromSeconds(1));
    }

    partial void OnSelectedUsageCardChanged(UsageCard? value) => OnPropertyChanged(nameof(HasSelectedUsage));

    public bool HasSelectedUsage => SelectedUsageCard is not null;

    /// <summary>Rebuilds every card from the database (and unsaved live traffic).</summary>
    public async Task LoadUsageAsync()
    {
        var version = ++_usageLoadVersion;
        try
        {
            var db = _engine.Database;
            var groups = await db.ListGroupsAsync();
            var profiles = await db.ListProfilesAsync();
            var latest = await db.GetLatestUsageAsync();
            var today = DateOnly.FromDateTime(DateTime.Now);
            var traffic = (await db.ListDailyTrafficAsync(null, today.AddDays(-400))).ToList();
            traffic.AddRange(_engine.Accounting.PendingSnapshot().Where(t => t.GroupId.Length > 0));

            var snapshots = new Dictionary<string, IReadOnlyList<UsageSnapshot>>(StringComparer.Ordinal);
            var metas = new Dictionary<string, SubscriptionMeta?>(StringComparer.Ordinal);
            foreach (var g in groups)
            {
                snapshots[g.Id] = latest.ContainsKey(g.Id) ? await db.ListUsageSnapshotsAsync(g.Id) : [];
                metas[g.Id] = g.Type == GroupType.Subscription ? await db.GetSubscriptionMetaAsync(g.Id) : null;
            }

            if (version != _usageLoadVersion)
                return; // a newer load is under way

            var activeId = _engine.Connection.ActiveProfileId;
            var activeKey = profiles.FirstOrDefault(p => p.Id == activeId) is { } ap ? TrafficAccountant.KeyOf(ap) : null;
            var views = groups
                .OrderBy(g => g.Type == GroupType.Subscription ? 0 : 1)
                .ThenBy(g => g.SortOrder)
                .Select(g => UsageView.Build(
                    g,
                    profiles.Where(p => p.GroupId == g.Id).ToList(),
                    snapshots[g.Id],
                    metas[g.Id],
                    traffic.Where(t => t.GroupId == g.Id).ToList(),
                    activeKey,
                    DateTimeOffset.Now))
                // A local group with no servers and no traffic has nothing to show.
                .Where(v => v.IsSubscription || v.ServerCount > 0 || v.HasLocalTraffic)
                .ToList();

            _latestUsage = latest;
            ApplyUsageCards(views);
            ApplyQuotaToSections();
        }
        catch (Exception ex)
        {
            FileLog.Write("usage", ex.ToString());
        }
    }

    private void ApplyUsageCards(List<UsageView> views)
    {
        var selectedId = SelectedUsageCard?.Id;
        // Update cards in place so the selection and scroll position stay put.
        for (var i = UsageCards.Count - 1; i >= 0; i--)
        {
            if (views.All(v => v.Id != UsageCards[i].Id))
                UsageCards.RemoveAt(i);
        }

        for (var i = 0; i < views.Count; i++)
        {
            var v = views[i];
            var existing = UsageCards.FirstOrDefault(c => c.Id == v.Id);
            if (existing is null)
            {
                UsageCards.Insert(Math.Min(i, UsageCards.Count), new UsageCard(v.Id) { View = v });
                continue;
            }

            existing.View = v;
            var at = UsageCards.IndexOf(existing);
            if (at != i && i < UsageCards.Count)
                UsageCards.Move(at, i);
        }

        SelectedUsageCard = UsageCards.FirstOrDefault(c => c.Id == selectedId) ?? UsageCards.FirstOrDefault();
    }

    /// <summary>Rebuilds the home list's sections from the group tabs (keeps open/closed state).</summary>
    private void RebuildHomeSections()
    {
        var searching = !string.IsNullOrWhiteSpace(SearchText);
        var sections = GroupTabs.Where(t => !t.IsAll && t.Count > 0).ToList();
        foreach (var t in sections)
            t.IsExpanded = searching || !_collapsedSections.Contains(t.Id);

        HomeSections.Clear();
        foreach (var t in sections)
            HomeSections.Add(t);
        ApplyQuotaToSections();
    }

    private void ApplyQuotaToSections()
    {
        var now = DateTimeOffset.Now;
        foreach (var t in GroupTabs)
        {
            if (t.IsAll || !_latestUsage.TryGetValue(t.Id, out var u))
            {
                t.QuotaText = null;
                t.DaysText = null;
                continue;
            }

            string data;
            var dataPct = 100.0;
            if (u.Total > 0)
            {
                var left = Math.Max(0, u.Total - u.Used);
                dataPct = 100.0 * left / u.Total;
                data = Loc.F("{0} left of {1}", Loc.Size(FormatBytes(left)), Loc.Size(FormatBytes(u.Total)));
            }
            else
            {
                data = u.Used > 0 ? Loc.F("Unlimited · {0} used", Loc.Size(FormatBytes(u.Used))) : Loc.T("Unlimited data");
            }

            double? days = u.Expire is { } exp ? (exp - now).TotalDays : null;
            t.DaysText = days is not { } d ? null
                : d <= 0 ? Loc.T("expired") : d < 1 ? Loc.F("{0} h left", Math.Max(1, (int)(d * 24))) : Loc.F("{0} days left", (int)Math.Floor(d));
            t.QuotaText = data;
            t.HasDataLimit = u.Total > 0;
            t.QuotaPercent = dataPct;
            t.QuotaBad = dataPct <= 5 || days is <= 1;
            t.QuotaWarn = !t.QuotaBad && (dataPct <= 20 || days is <= 5);
        }
    }

    [RelayCommand]
    private void ToggleSection(string? id)
    {
        var t = HomeSections.FirstOrDefault(s => s.Id == id);
        if (t is null)
            return;
        t.IsExpanded = !t.IsExpanded;
        if (t.IsExpanded)
            _collapsedSections.Remove(t.Id);
        else
            _collapsedSections.Add(t.Id);
    }

    /// <summary>Opens the Subscriptions page on one group.</summary>
    [RelayCommand]
    private async Task OpenUsageAsync(string? groupId)
    {
        SelectedTab = AppTab.Usage;
        await LoadUsageAsync();
        if (UsageCards.FirstOrDefault(c => c.Id == groupId) is { } card)
            SelectedUsageCard = card;
    }

    /// <summary>Asks the panel for the latest quota of one subscription (or all when null).</summary>
    [RelayCommand]
    private async Task RefreshQuotaAsync(string? groupId)
    {
        if (string.IsNullOrEmpty(groupId))
        {
            await CheckAllQuotasAsync(quiet: false);
            return;
        }

        IsQuotaRefreshing = true;
        try
        {
            var settings = await _engine.GetSettingsAsync();
            var mode = IsConnected ? SubscriptionFetchMode.ThroughCore : SubscriptionFetchMode.Direct;
            var info = await _engine.Subscriptions.RefreshUsageAsync(groupId, mode, settings);
            StatusMessage = info is null
                ? "This subscription does not report its remaining data"
                : "Subscription usage updated";
        }
        catch (Exception ex)
        {
            StatusMessage = Loc.F("Couldn't check usage: {0}", ex.Message);
        }
        finally
        {
            IsQuotaRefreshing = false;
            await LoadUsageAsync();
        }
    }

    private async Task CheckAllQuotasAsync(bool quiet)
    {
        if (_quotaChecking)
            return;
        _quotaChecking = true;
        IsQuotaRefreshing = !quiet;
        var ok = 0;
        var failed = 0;
        try
        {
            var settings = await _engine.GetSettingsAsync();
            var groups = (await _engine.Database.ListGroupsAsync())
                .Where(g => g.Type == GroupType.Subscription && !string.IsNullOrWhiteSpace(g.Url))
                .ToList();
            foreach (var g in groups)
            {
                try
                {
                    var mode = IsConnected ? SubscriptionFetchMode.ThroughCore : SubscriptionFetchMode.Direct;
                    if (await _engine.Subscriptions.RefreshUsageAsync(g.Id, mode, settings) is not null)
                        ok++;
                }
                catch (Exception ex)
                {
                    failed++;
                    FileLog.Write("usage", ex.ToString());
                }
            }

            if (!quiet)
            {
                StatusMessage = groups.Count == 0
                    ? "No subscriptions to check"
                    : failed == 0 ? Loc.F("Usage updated for {0} subscription(s)", ok) : Loc.F("Usage updated for {0}, {1} failed", ok, failed);
            }
        }
        catch (Exception ex)
        {
            FileLog.Write("usage", ex.ToString());
        }
        finally
        {
            _quotaChecking = false;
            IsQuotaRefreshing = false;
            await LoadUsageAsync();
        }
    }

    [RelayCommand]
    private void OpenExternal(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            return;
        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusMessage = ex.Message;
        }
    }
}

/// <summary>A subscription card whose numbers are replaced as new readings arrive.</summary>
public partial class UsageCard : ObservableObject
{
    public UsageCard(string id) => Id = id;

    public string Id { get; }

    [ObservableProperty]
    private UsageView _view = null!;
}

/// <summary>Usage of one server inside a subscription, as this device measured it.</summary>
public sealed record ServerUsageRow(
    string Name,
    string? FlagCode,
    string Meta,
    string TotalText,
    string DownText,
    string UpText,
    double SharePercent,
    string ShareText,
    string LastUsedText,
    bool IsActive,
    bool IsRemoved,
    bool HasTraffic)
{
    public string Initials => string.IsNullOrWhiteSpace(Name) ? "?" : Name[..Math.Min(2, Name.Length)].ToUpperInvariant();
}

/// <summary>Everything the Subscriptions page shows for one group, computed once per reload.</summary>
public sealed class UsageView
{
    public string Id { get; private init; } = "";
    public string Name { get; private init; } = "";
    public string? ProviderTitle { get; private init; }
    public bool IsSubscription { get; private init; }
    public int ServerCount { get; private init; }
    public string ServerCountText => ServerCount == 1 ? Loc.T("1 server") : Loc.F("{0} servers", ServerCount);

    // ── Quota (from the panel) ──
    public bool HasQuota { get; private init; }
    public bool NoQuota => !HasQuota;
    public bool HasDataLimit { get; private init; }
    public bool HasExpiry { get; private init; }
    public bool IsExpired { get; private init; }

    public string RemainingValue { get; private init; } = "—";
    public string RemainingUnit { get; private init; } = "";

    /// <summary>The unit in words for Persian ("گیگابایت").</summary>
    public string RemainingUnitText => RemainingUnit.Length == 0 ? "" : Loc.Size("0 " + RemainingUnit)[2..];
    public string RemainingCaption { get; private init; } = "";
    public double RemainingPercent { get; private init; }
    public string RemainingPercentText { get; private init; } = "";
    public double DataSweep { get; private init; }

    public string UsedText { get; private init; } = "—";
    public string TotalText { get; private init; } = "—";
    public string UploadText { get; private init; } = "—";
    public string DownloadText { get; private init; } = "—";
    public double UsedPercent { get; private init; }
    public string UsedCaption { get; private init; } = "";

    public string DaysValue { get; private init; } = "—";
    public string DaysUnit { get; private init; } = "";
    public string ExpiryCaption { get; private init; } = "";
    public double TimeSweep { get; private init; }

    public string StatusText { get; private init; } = "";
    public bool IsGood { get; private init; }
    public bool IsWarn { get; private init; }
    public bool IsBad { get; private init; }
    public bool DataWarn { get; private init; }
    public bool DataBad { get; private init; }
    public bool TimeWarn { get; private init; }
    public bool TimeBad { get; private init; }

    public string MiniPrimary { get; private init; } = "";
    public string MiniSecondary { get; private init; } = "";

    // ── Rates and forecast ──
    public string AvgDailyText { get; private init; } = "—";
    public string AvgDailyCaption { get; private init; } = "";
    public string? ForecastText { get; private init; }
    public bool HasForecast => !string.IsNullOrEmpty(ForecastText);
    public bool ForecastWarn { get; private init; }

    /// <summary>The forecast in a few words; the full sentence is its tooltip.</summary>
    public string Verdict { get; private init; } = "";

    // ── This device ──
    public bool HasLocalTraffic { get; private init; }
    public string TodayText { get; private init; } = "0 B";
    public string TodayCaption { get; private init; } = "";
    public string WeekText { get; private init; } = "0 B";
    public string MonthText { get; private init; } = "0 B";
    public string Last30Caption { get; private init; } = "";
    public IReadOnlyList<UsageBar> DailyBars { get; private init; } = [];
    public IReadOnlyList<UsageBar> CalendarDays { get; private init; } = [];
    public string PeakDayText { get; private init; } = "";

    // ── History (from the panel) ──
    public IReadOnlyList<UsagePoint> TrendPoints { get; private init; } = [];
    public bool HasTrend => TrendPoints.Count > 0;
    public long TrendLimit { get; private init; }
    public string TrendCaption { get; private init; } = "";

    // ── Servers ──
    public IReadOnlyList<ServerUsageRow> Servers { get; private init; } = [];
    public bool HasServers => Servers.Count > 0;
    public IReadOnlyList<ServerUsageRow> TopServers => Servers.Where(r => r.HasTraffic).OrderByDescending(r => r.SharePercent).Take(3).ToList();
    public bool HasTopServers => Servers.Any(r => r.HasTraffic);
    public string ServersCaption { get; private init; } = "";

    // ── Provider ──
    public string UpdatedText { get; private init; } = "";
    public string? WebPageUrl { get; private init; }
    public string? SupportUrl { get; private init; }
    public bool HasWebPage => WebPageUrl is not null;
    public bool HasSupport => SupportUrl is not null;

    public static UsageView Build(
        GroupEntity group,
        IReadOnlyList<ProfileEntity> profiles,
        IReadOnlyList<UsageSnapshot> snapshots,
        SubscriptionMeta? meta,
        IReadOnlyList<DailyTraffic> traffic,
        string? activeKey,
        DateTimeOffset now)
    {
        var today = DateOnly.FromDateTime(now.LocalDateTime);
        var latest = snapshots.Count > 0 ? snapshots[^1] : null;
        var hasQuota = latest is not null;
        var hasLimit = latest is { Total: > 0 };
        var remaining = hasLimit ? Math.Max(0, latest!.Total - latest.Used) : 0;
        var remainingPct = hasLimit ? 100.0 * remaining / latest!.Total : 100;
        var usedPct = hasLimit ? Math.Min(100, 100.0 * latest!.Used / latest.Total) : 0;

        // ── Time ──
        double? daysLeft = latest?.Expire is { } exp ? (exp - now).TotalDays : null;
        var expired = daysLeft is <= 0;
        string daysValue = "∞", daysUnit = "", expiryCaption = Loc.T("No expiry date");
        double timeSweep = 360;
        if (daysLeft is { } dl)
        {
            var expLocal = latest!.Expire!.Value.ToLocalTime();
            if (dl <= 0)
            {
                daysValue = "0";
                daysUnit = Loc.T("days");
                expiryCaption = Loc.F("Expired {0} · {1}", Ago(now - expLocal), Ltr(expLocal.ToString("d MMM yyyy", CultureInfo.InvariantCulture)));
                timeSweep = 0;
            }
            else
            {
                if (dl < 1)
                {
                    var h = Math.Max(1, (int)Math.Floor(dl * 24));
                    daysValue = h.ToString(CultureInfo.InvariantCulture);
                    daysUnit = Loc.T(h == 1 ? "hour" : "hours");
                }
                else
                {
                    var d = (int)Math.Floor(dl);
                    daysValue = d.ToString(CultureInfo.InvariantCulture);
                    daysUnit = Loc.T(d == 1 ? "day" : "days");
                }

                expiryCaption = Loc.F("Ends {0}", Ltr(expLocal.ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture)));
                timeSweep = 360 * Math.Clamp(dl / PeriodDays(snapshots, latest, dl, now), 0.02, 1);
            }
        }

        // ── Provider rate: bytes/day over the last week of readings, since the last reset ──
        double? providerRate = null;
        if (snapshots.Count >= 2)
        {
            var start = 0;
            for (var i = 1; i < snapshots.Count; i++)
            {
                if (snapshots[i].Used < snapshots[i - 1].Used)
                    start = i; // renewed or reset: earlier readings belong to the old period
            }

            var window = snapshots.Skip(start).Where(s => s.TakenUtc >= now.AddDays(-7)).ToList();
            if (window.Count < 2)
                window = snapshots.Skip(start).TakeLast(2).ToList();
            if (window.Count >= 2)
            {
                var span = (window[^1].TakenUtc - window[0].TakenUtc).TotalDays;
                if (span >= 0.25)
                    providerRate = Math.Max(0, window[^1].Used - window[0].Used) / span;
            }
        }

        // ── This device ──
        var byDay = traffic.GroupBy(t => t.Day)
            .ToDictionary(g => g.Key, g => (Down: g.Sum(x => x.Down), Up: g.Sum(x => x.Up)));
        (long Down, long Up) Day(DateOnly d) => byDay.TryGetValue(d, out var v) ? v : (0, 0);
        var bars = Enumerable.Range(0, 30).Select(i => today.AddDays(i - 29))
            .Select(d =>
            {
                var v = Day(d);
                return new UsageBar(d, v.Down, v.Up, d == today ? Loc.T("Today") : d.ToString("d MMM", CultureInfo.InvariantCulture));
            })
            .ToList();
        var calendar = byDay.Where(kv => kv.Key >= today.AddDays(-100))
            .Select(kv => new UsageBar(kv.Key, kv.Value.Down, kv.Value.Up, ""))
            .ToList();
        long Sum(int days) => bars.Skip(30 - days).Sum(b => b.Total);
        var todayBytes = Sum(1);
        var week = Sum(7);
        var month = Sum(30);
        var yesterday = bars[^2].Total;
        var activeDays = bars.Count(b => b.Total > 0);
        var peak = bars.MaxBy(b => b.Total);

        double? localRate = null;
        if (week > 0)
        {
            // Average over the days since tracking began, up to a week.
            var first = byDay.Keys.Where(k => k >= today.AddDays(-6)).DefaultIfEmpty(today).Min();
            var span = Math.Max(1, today.DayNumber - first.DayNumber + 1);
            localRate = (double)week / span;
        }

        var rate = providerRate ?? localRate;
        var rateFromProvider = providerRate is not null;

        // ── Forecast ──
        string? forecast = null, verdict = null;
        var forecastWarn = false;
        if (hasLimit && !expired && rate is > 0)
        {
            var daysOfData = remaining / rate.Value;
            var at = Loc.F("At about {0} a day", MainViewModel.FormatBytes((long)rate.Value));
            if (remaining <= 0)
            {
                forecast = Loc.T("Your data is used up. Renew the plan or switch to another subscription.");
                forecastWarn = true;
            }
            else if (daysLeft is { } d0 && daysOfData < d0)
            {
                forecast = Loc.F("{0}, your data runs out in {1}, {2} before the plan ends.", at, Span(daysOfData), Span(d0 - daysOfData));
                verdict = Loc.F("Runs out in about {0}, before the plan ends", Span(daysOfData));
                forecastWarn = true;
            }
            else if (daysLeft is { } d1)
            {
                forecast = Loc.F("{0}, your data lasts until the plan ends in {1} (about {2} of data left).", at, Span(d1), Span(daysOfData));
                verdict = Loc.T("Your data is enough until the plan ends");
            }
            else
            {
                forecast = Loc.F("{0}, your data lasts about {1}.", at, Span(daysOfData));
                verdict = Loc.F("Your data is enough for about {0}", Span(daysOfData));
                forecastWarn = daysOfData < 3;
            }
        }
        else if (hasLimit && remaining <= 0)
        {
            forecast = Loc.T("Your data is used up. Renew the plan or switch to another subscription.");
            forecastWarn = true;
        }
        else if (expired)
        {
            forecast = Loc.T("This plan has expired. Renew it with your provider, then press Check usage.");
            forecastWarn = true;
        }

        // ── Status ──
        var dataBad = hasLimit && remainingPct <= 5;
        var dataWarn = hasLimit && !dataBad && remainingPct <= 20;
        var timeBad = daysLeft is <= 1;
        var timeWarn = !timeBad && daysLeft is <= 5;
        var bad = expired || dataBad || timeBad || (hasLimit && remaining <= 0);
        var warn = !bad && (dataWarn || timeWarn || forecastWarn);
        var status = Loc.T(!hasQuota ? (group.Type == GroupType.Subscription ? "No quota info" : "Local")
            : expired ? "Expired"
            : hasLimit && remaining <= 0 ? "Out of data"
            : dataBad || dataWarn ? "Low data"
            : timeBad || timeWarn ? "Ending soon"
            : "Active");

        // ── Per server ──
        var byKey = traffic.GroupBy(t => t.ProfileKey).ToDictionary(g => g.Key, g => g.ToList());
        var totalAll = Math.Max(1, traffic.Sum(t => t.Total));
        var rows = new List<ServerUsageRow>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in profiles)
        {
            var key = TrafficAccountant.KeyOf(p);
            if (!seen.Add(key))
                continue;
            byKey.TryGetValue(key, out var list);
            rows.Add(Row(ProfileRow.StripFlags(p.Name), p.Name, $"{p.Protocol} · {p.Address}:{p.Port}", list, key == activeKey, removed: false));
        }

        foreach (var (key, list) in byKey)
        {
            if (seen.Contains(key))
                continue;
            var name = list.OrderByDescending(t => t.Day).First().ProfileName;
            var parts = key.Split('|');
            var meta2 = parts.Length == 3 ? $"{parts[0]} · {parts[1]}:{parts[2]} · no longer in this group" : "no longer in this group";
            rows.Add(Row(ProfileRow.StripFlags(name), name, meta2, list, false, removed: true));
        }

        ServerUsageRow Row(string display, string raw, string meta3, List<DailyTraffic>? list, bool active, bool removed)
        {
            var down = list?.Sum(t => t.Down) ?? 0;
            var up = list?.Sum(t => t.Up) ?? 0;
            var total = down + up;
            var last = list?.Where(t => t.Total > 0).Select(t => t.Day).DefaultIfEmpty().Max();
            var lastText = active ? "In use now"
                : last is null || last == default ? "Not used yet"
                : last == today ? "Used today"
                : last == today.AddDays(-1) ? "Used yesterday"
                : Loc.F("Last used {0}", last.Value.ToString("d MMM", CultureInfo.InvariantCulture));
            var share = 100.0 * total / totalAll;
            return new ServerUsageRow(
                display, CountryHint.FromName(raw), meta3,
                total > 0 ? MainViewModel.FormatBytes(total) : "—",
                MainViewModel.FormatBytes(down), MainViewModel.FormatBytes(up),
                total > 0 ? Math.Max(1.5, share) : 0,
                total > 0 ? $"{share:0.#}%" : "",
                lastText, active, removed, total > 0);
        }

        rows = rows.OrderByDescending(r => r.IsActive)
            .ThenByDescending(r => r.HasTraffic)
            .ThenByDescending(r => r.SharePercent)
            .ToList();
        var used = rows.Count(r => r.HasTraffic);

        // ── Panel history ──
        var trend = snapshots.Select(s => new UsagePoint(s.TakenUtc, s.Used)).ToList();
        var trendCaption = snapshots.Count switch
        {
            0 => "",
            1 => Loc.T("One reading so far. The line grows as Neoray checks again (every 30 minutes)."),
            _ => Loc.F("{0} readings since {1} · all devices on this plan", snapshots.Count, snapshots[0].TakenUtc.ToLocalTime().ToString("d MMM", CultureInfo.InvariantCulture)),
        };

        var (remValue, remUnit) = hasQuota
            ? (hasLimit ? SplitBytes(remaining) : ("∞", ""))
            : ("—", "");

        return new UsageView
        {
            Id = group.Id,
            Name = group.Name,
            ProviderTitle = meta?.Title is { } t && !string.Equals(t, group.Name, StringComparison.OrdinalIgnoreCase) ? t : null,
            IsSubscription = group.Type == GroupType.Subscription,
            ServerCount = profiles.Count,

            HasQuota = hasQuota,
            HasDataLimit = hasLimit,
            HasExpiry = daysLeft is not null,
            IsExpired = expired,
            RemainingValue = remValue,
            RemainingUnit = remUnit,
            RemainingCaption = !hasQuota ? Loc.T("Not reported by the provider")
                : hasLimit ? Loc.F("of {0} · {1} used", MainViewModel.FormatBytes(latest!.Total), MainViewModel.FormatBytes(latest.Used))
                : Loc.F("No data cap · {0} used", MainViewModel.FormatBytes(latest!.Used)),
            RemainingPercent = remainingPct,
            RemainingPercentText = hasLimit ? $"{remainingPct:0}%" : hasQuota ? "∞" : "—",
            DataSweep = hasQuota ? 360 * Math.Clamp(remainingPct / 100, hasLimit && remaining > 0 ? 0.015 : 0, 1) : 0,

            UsedText = hasQuota ? MainViewModel.FormatBytes(latest!.Used) : "—",
            TotalText = hasLimit ? MainViewModel.FormatBytes(latest!.Total) : hasQuota ? Loc.T("Unlimited") : "—",
            UploadText = hasQuota ? MainViewModel.FormatBytes(latest!.Upload) : "—",
            DownloadText = hasQuota ? MainViewModel.FormatBytes(latest!.Download) : "—",
            UsedPercent = usedPct,
            UsedCaption = hasLimit ? Loc.F("{0}% of the plan used", usedPct.ToString("0.#", CultureInfo.InvariantCulture)) : hasQuota ? Loc.T("No data cap") : "",

            DaysValue = hasQuota ? daysValue : "—",
            DaysUnit = hasQuota ? daysUnit : "",
            ExpiryCaption = hasQuota ? expiryCaption : Loc.T("Not reported by the provider"),
            TimeSweep = hasQuota ? timeSweep : 0,

            StatusText = status,
            IsBad = hasQuota && bad,
            IsWarn = hasQuota && warn,
            IsGood = hasQuota && !bad && !warn,
            DataBad = dataBad || (hasLimit && remaining <= 0),
            DataWarn = dataWarn,
            TimeBad = timeBad || expired,
            TimeWarn = timeWarn,

            MiniPrimary = !hasQuota ? (month > 0 ? Loc.F("{0} this month", MainViewModel.FormatBytes(month)) : Loc.T("No usage yet"))
                : hasLimit ? Loc.F("{0} left", MainViewModel.FormatBytes(remaining)) : Loc.T("Unlimited data"),
            MiniSecondary = !hasQuota ? Loc.T(group.Type == GroupType.Subscription ? "Quota not reported" : "Measured on this PC")
                : daysLeft is null ? Loc.T("No expiry")
                : expired ? Loc.T("Expired")
                : Loc.F("{0} {1} left", daysValue, daysUnit),

            AvgDailyText = rate is > 0 ? MainViewModel.FormatBytes((long)rate.Value) : "—",
            AvgDailyCaption = Loc.T(rate is null ? "Not enough data yet"
                : rateFromProvider ? "a day · all devices, last 7 days" : "a day · this device, last 7 days"),
            ForecastText = forecast,
            ForecastWarn = forecastWarn,
            Verdict = verdict ?? forecast ?? "",

            HasLocalTraffic = traffic.Count > 0,
            TodayText = MainViewModel.FormatBytes(todayBytes),
            TodayCaption = yesterday > 0 ? Loc.F("Yesterday {0}", MainViewModel.FormatBytes(yesterday)) : Loc.T("Measured on this PC"),
            WeekText = MainViewModel.FormatBytes(week),
            MonthText = MainViewModel.FormatBytes(month),
            Last30Caption = activeDays == 0 ? Loc.T("No traffic through this group in the last 30 days")
                : Loc.F("{0} on {1} days · average {2} per active day", MainViewModel.FormatBytes(month), activeDays, MainViewModel.FormatBytes(month / activeDays)),
            DailyBars = bars,
            CalendarDays = calendar,
            PeakDayText = peak is { Total: > 0 } ? Loc.F("Busiest: {0} · {1}", peak.Day.ToString("d MMM", CultureInfo.InvariantCulture), MainViewModel.FormatBytes(peak.Total)) : "",

            TrendPoints = trend,
            TrendLimit = latest?.Total ?? 0,
            TrendCaption = trendCaption,

            Servers = rows,
            ServersCaption = rows.Count == 0 ? Loc.T("No servers") : Loc.F("{0} of {1} used · measured on this PC", used, rows.Count),

            UpdatedText = latest is null
                ? (group.Type == GroupType.Subscription
                    ? Loc.T("The provider hasn't sent usage info. Press Check usage; some panels don't share it.")
                    : Loc.T("Servers you added by hand. Only what this PC used is shown."))
                : Loc.F("Checked {0}", Ago(now - latest.TakenUtc)) +
                  (group.LastUpdatedUtc is { } lu ? " · " + Loc.F("servers updated {0}", Ago(now - lu)) : ""),
            WebPageUrl = meta?.WebPageUrl,
            SupportUrl = meta?.SupportUrl,
        };
    }

    /// <summary>
    /// Length of the current plan in days, for the time ring. Known start (first reading with
    /// this expiry date) when it is far enough back, otherwise the usual plan lengths.
    /// </summary>
    private static double PeriodDays(IReadOnlyList<UsageSnapshot> snapshots, UsageSnapshot latest, double daysLeft, DateTimeOffset now)
    {
        var firstSame = snapshots.FirstOrDefault(s => s.Expire == latest.Expire);
        var known = firstSame is null ? 0 : (latest.Expire!.Value - firstSame.TakenUtc).TotalDays;
        double[] plans = [30, 60, 90, 180, 365];
        var guess = plans.FirstOrDefault(p => p >= daysLeft, Math.Ceiling(daysLeft));
        return Math.Max(Math.Max(known, guess), 1);
    }

    private static (string Value, string Unit) SplitBytes(long bytes)
    {
        var s = MainViewModel.FormatBytes(bytes);
        var i = s.LastIndexOf(' ');
        return i > 0 ? (s[..i], s[(i + 1)..]) : (s, "");
    }

    private static string Span(double days)
    {
        if (days < 1)
        {
            var h = Math.Max(1, (int)Math.Round(days * 24));
            return h == 1 ? Loc.T("1 hour") : Loc.F("{0} hours", h);
        }

        // Whole days, rounded down like the Time left tile, so the two never disagree.
        var d = (int)Math.Floor(days);
        return d == 1 ? Loc.T("1 day") : Loc.F("{0} days", d);
    }

    /// <summary>Keeps "30 Dec 2026" in that order inside a Persian sentence (left-to-right marks around it).</summary>
    private static string Ltr(string date) => "\u200E" + date + "\u200E";

    public static string Ago(TimeSpan span)
    {
        if (span.TotalMinutes < 1)
            return Loc.T("just now");
        if (span.TotalMinutes < 60)
            return Loc.F("{0} min ago", (int)span.TotalMinutes);
        if (span.TotalHours < 24)
            return Loc.F("{0} h ago", (int)span.TotalHours);
        var d = (int)span.TotalDays;
        return d == 1 ? Loc.T("yesterday") : Loc.F("{0} days ago", d);
    }
}
