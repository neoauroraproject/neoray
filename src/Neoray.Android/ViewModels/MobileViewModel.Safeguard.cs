using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Neoray.Engine.Models;
using Neoray.Engine.Safeguard;
using Neoray.Android.Platform;
using Neoray.Engine.Services;

namespace Neoray.Android.ViewModels;

public sealed partial class MobileViewModel
{
    // ══════════════════════════════ Where you are ══════════════════════════════

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HomeIpText))]
    private string _homeIp = "—";

    [ObservableProperty] private string _homeCountry = "Finding you…";
    [ObservableProperty] private string _homeIsp = "";
    [ObservableProperty] private string? _homeFlag;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HomeSubtitle))]
    private string _exitCountry = "—";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExitIpText))]
    private string _exitIp = "";

    [ObservableProperty] private string _exitIsp = "";
    [ObservableProperty] private string _exitTimeZone = "";
    [ObservableProperty] private string _exitCity = "";
    [ObservableProperty] private string? _exitFlag;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HomeIpText), nameof(ExitIpText), nameof(RevealIpLabel))]
    private bool _revealIp;

    private string Mask(string ip) =>
        string.IsNullOrWhiteSpace(ip) || ip == "—" ? "—" : RevealIp ? ip : "•••.•••.•••.•••";

    /// <summary>IPs stay hidden until asked: screenshots get shared.</summary>
    public string HomeIpText => Mask(HomeIp);
    public string ExitIpText => Mask(ExitIp);
    public string RevealIpLabel => RevealIp ? "Hide IP addresses" : "Show IP addresses";

    [RelayCommand]
    private void ToggleRevealIp()
    {
        RevealIp = !RevealIp;
        foreach (var row in SafeguardChecks) row.Reveal = RevealIp;
    }

    /// <summary>Your real connection, measured while the VPN is off.</summary>
    private async Task DetectHomeAsync()
    {
        try
        {
            var home = await _geo.LocateAsync(_settings, throughCore: false);
            if (!home.Success || _tunnel.State != TunnelState.Stopped) return;
            _home = home;
            HomeIp = home.Ip ?? "—";
            HomeCountry = home.Country ?? home.CountryCode ?? "Unknown";
            HomeIsp = home.Isp ?? "";
            HomeFlag = home.CountryCode?.ToLowerInvariant();
        }
        catch
        {
            HomeCountry = "Unknown";
        }
    }

    // ══════════════════════════════ Leak tests ══════════════════════════════

    public ObservableCollection<SafeguardCheckRow> SafeguardChecks { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasScore), nameof(ScoreText), nameof(ScoreSweep), nameof(ScoreNote), nameof(ProtectionCaption))]
    private bool _hasSafeguardReport;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScoreText), nameof(ScoreSweep))]
    private int _safeguardScore;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ScoreNote), nameof(ProtectionCaption))]
    private string _safeguardGrade = "";

    [ObservableProperty] private string _safeguardStatusLine = "";
    [ObservableProperty] private bool _isTesting;

    public bool HasScore => HasSafeguardReport;
    public double ScoreSweep => HasSafeguardReport ? SafeguardScore * 3.6 : 0;
    public string ScoreText => HasSafeguardReport ? SafeguardScore.ToString(CultureInfo.InvariantCulture) : IsConnected ? "…" : "0";

    public string ScoreNote =>
        HasSafeguardReport ? SafeguardGrade
        : IsConnected ? "Checking for leaks…"
        : "Scored after you connect";

    public string ProtectionCaption =>
        HasSafeguardReport ? SafeguardGrade
        : IsConnected ? "Running leak tests…"
        : "Exposed · real IP visible";

    // Kill switch: on Android it is the system's "Always-on VPN" + "Block connections without VPN".
    public string KillSwitchTileText => "System";
    public string KillSwitchHint => "Turn on Always-on VPN in Android";
    public string KillSwitchStatus => "Android blocks traffic if the VPN drops: Always-on VPN and Block connections without VPN.";

    [RelayCommand]
    private Task RecheckSafeguard() => RunSafeguardAsync();

    /// <summary>
    /// The phone version of SafeguardService's report: where traffic exits, WebRTC over UDP and DNS,
    /// graded by the shared <see cref="SafeguardRules"/>, plus the time zone (MobileViewModel.TimeZone).
    /// Android shows no Windows-style region to websites, and every app goes through the VPN.
    /// </summary>
    private async Task RunSafeguardAsync()
    {
        _reportCts?.Cancel();
        var cts = _reportCts = new CancellationTokenSource();
        var ct = cts.Token;
        IsTesting = true;
        HasSafeguardReport = false;
        SafeguardStatusLine = "Testing through the tunnel…";
        try
        {
            await Task.Delay(1500, ct); // let the tunnel settle
            var checks = new List<SafeguardCheck>();
            var exit = await _geo.LocateAsync(_settings, throughCore: true, cancellationToken: ct);
            if (exit.Success)
            {
                ExitIp = exit.Ip ?? "";
                ExitCountry = exit.Country ?? exit.CountryCode ?? "Unknown";
                ExitIsp = exit.Isp ?? "";
                ExitTimeZone = exit.TimeZone ?? "";
                ExitCity = exit.City ?? "";
                ExitFlag = exit.CountryCode?.ToLowerInvariant();
            }
            // The exit is your own address (a server on your network, or one that relays without
            // hiding you): that is the one problem. WebRTC and DNS would only repeat it, since on
            // Android every app's UDP and DNS already go through the tunnel to that same exit.
            var exposed = exit.Success && _home is { Success: true } && exit.Ip == _home.Ip;
            SafeguardRules.AddExitChecks(checks, exit, _home);
            if (exposed)
            {
                checks.RemoveAll(c => c.Id == "exit-country");
                var i = checks.FindIndex(c => c.Id == "exit-ip");
                if (i >= 0)
                    checks[i] = checks[i] with
                    {
                        Title = "Real IP visible",
                        Detail = "Websites see your own IP through this server: it runs on your network or doesn't hide you. Use a server abroad.",
                    };
            }
            if (exit.Success) checks.Add(TimeZoneCheck());
            checks.Add(_liveAppRouting switch
            {
                AppRoutingMode.Skip => new("mode", "Apps", CheckStatus.Info, "The apps you chose skip the VPN: websites see your real IP in them."),
                AppRoutingMode.Only => new("mode", "Apps", CheckStatus.Info, "Only the apps you chose use the VPN: the rest show your real IP."),
                _ => new("mode", "Every app", CheckStatus.Pass, "Android sends every app through the VPN."),
            });

            if (!exposed)
            {
                // TUN carries every app's UDP, so STUN should see the exit; anything else is reported.
                var stun = await LeakTester.StunMappedAddressAsync(ct);
                var webrtc = SafeguardRules.EvaluateStun(stun, exit, _home, tun: true);
                // Not your IP and not the exit's: another address of the server, where its UDP leaves.
                // On Android that UDP came through the tunnel, so nothing of yours is shown.
                if (webrtc.Status == CheckStatus.Warn)
                    webrtc = webrtc with { Status = CheckStatus.Pass, Detail = $"WebRTC shows a server address ({stun}), not yours." };
                checks.Add(webrtc);

                if (_settings.SafeguardDnsLeakTest)
                {
                    var dns = await LeakTester.DnsLeakTestAsync(_settings, ct);
                    checks.Add(SafeguardRules.EvaluateDns(dns, _home, tun: true));
                }
            }

            checks.Add(new("kill-switch", "Kill switch", CheckStatus.Info,
                "Set by Android: Settings → VPN → Neoray → Always-on VPN and Block connections without VPN."));

            if (ct.IsCancellationRequested || !IsConnected) return;
            _lastChecks = checks;
            PublishChecks(checks);
            _ = ApplyTimeZoneGuardAsync();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            SafeguardStatusLine = "Leak test failed: " + ex.Message;
        }
        finally
        {
            if (_reportCts == cts) IsTesting = false;
        }
    }

    // ══════════════════════════════ AI services ══════════════════════════════

    public ObservableCollection<AiServiceRow> AiServices { get; } =
        new(AiAccessService.Services.Select(s => new AiServiceRow(s.Id, s.Name)));

    [ObservableProperty] private bool _showAiTab;
    [ObservableProperty] private bool _aiChecking;
    [ObservableProperty] private string _aiSummary = "ChatGPT, Claude, Gemini and others: do they open from here?";

    [RelayCommand]
    private void SetShieldTab(string tab) => ShowAiTab = tab == "ai";

    [RelayCommand]
    private async Task CheckAiServices()
    {
        if (AiChecking) return;
        AiChecking = true;
        foreach (var r in AiServices) r.IsChecking = true;
        try
        {
            var results = await _ai.CheckAllAsync(_settings, throughCore: IsConnected);
            foreach (var res in results)
            {
                if (AiServices.FirstOrDefault(r => r.Id == res.Id) is not { } row) continue;
                row.Ms = res.Ms;
                row.Detail = res.Detail ?? "";
                row.State = res.State;
            }
            var ok = results.Count(r => r.State == AiAccessState.Ok);
            AiSummary = $"{ok} of {results.Count} open from {(IsConnected ? "this server" : "your real connection")}.";
        }
        catch (Exception ex)
        {
            AiSummary = "Check failed: " + ex.Message;
        }
        finally
        {
            foreach (var r in AiServices) r.IsChecking = false;
            AiChecking = false;
        }
    }

    // ══════════════════════════════ Usage ══════════════════════════════

    public ObservableCollection<UsageCard> UsageCards { get; } = [];

    [ObservableProperty] private bool _hasUsageCards;

    /// <summary>The subscription of the server Connect uses, for the Data left tile.</summary>
    [ObservableProperty] private UsageCard? _homeUsage;

    private void RebuildUsage()
    {
        UsageCards.Clear();
        foreach (var g in _groups.Where(g => g.Type == Engine.Models.GroupType.Subscription))
        {
            var servers = _allRows.Count(r => r.GroupId == g.Id);
            var name = string.IsNullOrWhiteSpace(g.Name) ? "Subscription" : g.Name.Trim();
            var host = _serviceGroups.ContainsKey(g.Id) ? null
                : Uri.TryCreate(g.Url, UriKind.Absolute, out var u) ? u.Host : null;
            UsageCard card;
            if (_usage.TryGetValue(g.Id, out var s))
            {
                var used = s.Upload + s.Download;
                var left = s.Total > 0 ? Math.Max(0, s.Total - used) : 0;
                var leftText = s.Total > 0 ? Bytes(left) : "∞";
                var parts = leftText.Split(' ');
                var days = s.Expire is { } exp ? (int)Math.Ceiling((exp - DateTimeOffset.UtcNow).TotalDays) : (int?)null;
                var pct = s.Total > 0 ? 100.0 * used / s.Total : 0;
                card = new UsageCard
                {
                    GroupId = g.Id,
                    Name = name,
                    Host = host,
                    HasQuota = s.Total > 0,
                    RemainingValue = parts[0],
                    RemainingUnit = parts.Length > 1 ? parts[1] : "",
                    UsedText = Bytes(used),
                    TotalText = s.Total > 0 ? $"of {Bytes(s.Total)}" : "unlimited plan",
                    UsedPercent = Math.Clamp(pct, 0, 100),
                    HasExpiry = days is not null,
                    DaysValue = days is null ? "∞" : Math.Max(0, days.Value).ToString(CultureInfo.InvariantCulture),
                    ExpiryText = s.Expire is { } e ? (days <= 0 ? "Expired" : $"Until {e.ToLocalTime():d MMM yyyy}") : "No end date",
                    Warn = pct >= 80 || days is <= 7,
                    Bad = pct >= 95 || days is <= 2,
                    UpdatedText = $"Checked {Ago(s.TakenUtc)}",
                    ServersText = servers == 1 ? "1 server" : $"{servers} servers",
                    DownloadText = Bytes(s.Download),
                    UploadText = Bytes(s.Upload),
                    DaysLeft = days is null ? null : Math.Max(0, days.Value),
                };
            }
            else
            {
                card = new UsageCard
                {
                    GroupId = g.Id,
                    Name = name,
                    Host = host,
                    TotalText = "The provider doesn't report a quota",
                    ServersText = servers == 1 ? "1 server" : $"{servers} servers",
                };
            }
            UsageCards.Add(card);
        }
        HasUsageCards = UsageCards.Count > 0;
        var gid = SelectedRow?.GroupId;
        HomeUsage = UsageCards.FirstOrDefault(c => c.GroupId == gid && c.HasQuota) ?? UsageCards.FirstOrDefault(c => c.HasQuota);
    }

    [RelayCommand]
    private async Task RefreshUsage()
    {
        foreach (var g in _groups.Where(g => g.Type == Engine.Models.GroupType.Subscription).ToList())
        {
            try { await _subs.RefreshUsageAsync(g.Id, IsConnected ? SubscriptionFetchMode.ThroughCore : SubscriptionFetchMode.Direct, _settings); }
            catch { /* one panel down shouldn't stop the rest */ }
        }
        await ReloadAsync();
        Notify("Usage checked");
    }
}
