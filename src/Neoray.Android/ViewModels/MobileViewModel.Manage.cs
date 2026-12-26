using System.Diagnostics;
using System.Text.Json;
using Neoray.Android.Host;
using Neoray.Android.Platform;
using MatchType = Neoray.Engine.Models.MatchType;
using Neoray.Engine;
using Neoray.Engine.Models;
using Neoray.Engine.Services;
using Neoray.Protocols.Models;
using Neoray.Protocols.Parsing;

namespace Neoray.Android.ViewModels;

/// <summary>
/// Editing and managing what is stored: servers (edit, delete many), subscriptions (rename,
/// auto-update, delete, update all), routing rules, the rule sets, resets; and the connection
/// check that runs before the screens say "protected".
/// </summary>
public sealed partial class MobileViewModel
{
    private List<RouteRule> _rules = [];

    // ══════════════════════════════ Connection stages ══════════════════════════════

    /// <summary>prepare → tunnel → verify while connecting; ready or noNet once connected.</summary>
    private string _stage = "";

    /// <summary>The verify request's time through the tunnel, in ms.</summary>
    private int _verifyMs;

    private CancellationTokenSource? _verifyCts;

    private void SetStage(string stage, int ms = 0)
    {
        _stage = stage;
        _verifyMs = ms;
        StateWriter.Schedule();
    }

    /// <summary>
    /// The tunnel is up: before saying so, one request has to get through it. Only then the
    /// state becomes Connected (timer, leak test). A server that passes nothing still connects,
    /// with a warning, so the user can switch instead of guessing.
    /// </summary>
    private async Task VerifyAsync()
    {
        _verifyCts?.Cancel();
        var cts = _verifyCts = new CancellationTokenSource(TimeSpan.FromSeconds(14));
        ConnectionState = ConnectionState.Connecting;
        SetStage("verify");
        var (ok, ms) = await ProbeAsync(cts.Token);
        if (_verifyCts != cts || _tunnel.State != TunnelState.Started) return;

        SetStage(ok ? "ready" : "noNet", ms);
        ConnectionState = ConnectionState.Connected;
        _clock.Start();
        MarkLive();
        _ = RunSafeguardAsync();
        OnVerified(ok);
        if (!ok && !IsReconnecting)
            Notify("Connected, but nothing gets through", "This server didn't answer a test request. Try another one.");
    }

    private static readonly string[] ProbeUrls =
    [
        "https://www.gstatic.com/generate_204",
        "https://cp.cloudflare.com/generate_204",
    ];

    /// <summary>A small HTTPS request: the app's own traffic goes through the VPN like any other app's.</summary>
    private static async Task<(bool Ok, int Ms)> ProbeAsync(CancellationToken ct)
    {
        for (var round = 0; round < 2; round++)
        {
            foreach (var url in ProbeUrls)
            {
                try
                {
                    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
                    var sw = Stopwatch.StartNew();
                    using (var r = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct))
                    {
                        if ((int)r.StatusCode is not (>= 200 and < 400)) continue;
                    }
                    // The first request pays for DNS, TCP and TLS through the tunnel. The delay other
                    // apps show is a request on the open connection: take the best of two of those.
                    var best = (int)sw.ElapsedMilliseconds;
                    for (var i = 0; i < 2; i++)
                    {
                        try
                        {
                            sw.Restart();
                            using var again = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                            best = Math.Min(best, (int)sw.ElapsedMilliseconds);
                        }
                        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                        catch { break; }
                    }
                    return (true, Math.Max(1, best));
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return (false, 0);
                }
                catch
                {
                    // try the next one
                }
            }
            try { await Task.Delay(600, ct); }
            catch (OperationCanceledException) { return (false, 0); }
        }
        return (false, 0);
    }

    // ══════════════════════════════ Operations ══════════════════════════════

    /// <summary>The operations of this file; null when the name is not one of them.</summary>
    private async Task<string?> HandleManageAsync(string method, JsonElement a)
    {
        string? Str(string key) => a.ValueKind == JsonValueKind.Object && a.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        int Int(string key) => a.ValueKind == JsonValueKind.Object && a.TryGetProperty(key, out var v) && v.TryGetInt32(out var n) ? n : 0;

        switch (method)
        {
            case "tzCheck":
                await RecheckTimeZoneAsync();
                return "{}";
            case "deleteMany":
            {
                var ids = a.TryGetProperty("ids", out var arr) && arr.ValueKind == JsonValueKind.Array
                    ? arr.EnumerateArray().Select(x => x.GetString()).OfType<string>().ToHashSet()
                    : [];
                if (ids.Count == 0) return "{}";
                if (_liveProfileId is { } live && ids.Contains(live) && (IsConnected || IsConnecting))
                    await DisconnectAsync(waitStopped: true);
                foreach (var id in ids) await _db.DeleteProfileAsync(id);
                await ReloadAsync();
                return "{}";
            }

            case "edit":
            {
                var e = await _db.GetProfileAsync(Str("id") ?? "") ?? throw new InvalidOperationException("That server is gone.");
                if (_serviceGroups.ContainsKey(e.GroupId))
                    throw new InvalidOperationException("This server came locked: its details can't be shown or changed.");
                var p = ProfileMapper.ToProxyProfile(e);
                var text = ShareLinkWriter.Write(p) ?? p.RawShareLink ?? "";
                var group = _groups.FirstOrDefault(g => g.Id == e.GroupId);
                return Json(w =>
                {
                    w.WriteString("text", text);
                    w.WriteString("name", ProfileRow.StripFlags(e.Name));
                    w.WriteString("protocol", e.Protocol.ToString());
                    w.WriteBoolean("fromSubscription", group?.Type == GroupType.Subscription);
                });
            }

            case "update":
            {
                var id = Str("id") ?? "";
                var old = await _db.GetProfileAsync(id) ?? throw new InvalidOperationException("That server is gone.");
                var text = (Str("text") ?? "").Trim();
                var p = SubscriptionBodyParser.Parse(text).FirstOrDefault()
                        ?? throw new InvalidOperationException("Neoray can't read that server.");
                if (IsWindowsOnly(p.Type))
                    throw new InvalidOperationException($"{p.Type} servers work on Windows only.");
                if (Str("name") is { Length: > 0 } name) p.Name = name.Trim();
                p.Id = old.Id;
                var entity = ProfileMapper.FromProxyProfile(p, old.GroupId);
                entity.SortOrder = old.SortOrder;
                entity.LatencyMs = null;
                await _db.UpsertProfileAsync(entity);
                await ReloadAsync();
                if (_allRows.FirstOrDefault(r => r.Id == id) is { } row) _ = PingRowsAsync([row]);
                var live = _liveProfileId == id && (IsConnected || IsConnecting);
                Notify("Server saved", live ? "Reconnect to use the changes" : "");
                return "{}";
            }

            case "groupRename":
            {
                var g = await _db.GetGroupAsync(Str("id") ?? "") ?? throw new InvalidOperationException("That source is gone.");
                var name = Str("name")?.Trim();
                if (string.IsNullOrEmpty(name)) throw new InvalidOperationException("Give it a name.");
                g.Name = name;
                await _db.UpsertGroupAsync(g);
                await ReloadAsync();
                return "{}";
            }

            case "groupInterval":
            {
                var g = await _db.GetGroupAsync(Str("id") ?? "") ?? throw new InvalidOperationException("That subscription is gone.");
                g.AutoUpdateMinutes = Math.Clamp(Int("minutes"), 0, 7 * 24 * 60);
                await _db.UpsertGroupAsync(g);
                _subs.StopScheduler(g.Id);
                if (g.AutoUpdateMinutes > 0) await _subs.StartSchedulersAsync();
                await ReloadAsync();
                return "{}";
            }

            case "groupDelete":
            {
                var id = Str("id") ?? "";
                var g = await _db.GetGroupAsync(id) ?? throw new InvalidOperationException("That source is gone.");
                if (_liveProfileId is { } live && _allRows.Any(r => r.Id == live && r.GroupId == id) && (IsConnected || IsConnecting))
                    await DisconnectAsync(waitStopped: true);
                await _subs.DeleteAsync(id);
                await ReloadAsync();
                Notify($"Removed {g.Name}");
                return "{}";
            }

            case "groupLink":
            {
                var g = await _db.GetGroupAsync(Str("id") ?? "") ?? throw new InvalidOperationException("That subscription is gone.");
                if (g.Type != GroupType.Subscription || string.IsNullOrEmpty(g.Url) || _serviceGroups.ContainsKey(g.Id))
                    throw new InvalidOperationException("This source has no link to share.");
                return Json(w => w.WriteString("link", g.Url));
            }

            case "refreshAll":
            {
                var subs = _groups.Where(g => g.Type == GroupType.Subscription && !string.IsNullOrEmpty(g.Url)).ToList();
                if (subs.Count == 0)
                {
                    Notify("No subscriptions yet", "Paste a subscription link to add one.");
                    return "{}";
                }
                int ok = 0, servers = 0;
                var failed = new List<string>();
                string? refused = null;
                foreach (var g in subs)
                {
                    try
                    {
                        servers += await _subs.RefreshAsync(g.Id);
                        ok++;
                    }
                    catch (Exception ex)
                    {
                        if (ConnectivityService.Unwrap(ex) is SubscriptionDeviceException device) refused = device.Message;
                        failed.Add(g.Name);
                    }
                }
                await ReloadAsync();
                await RefreshUsage();
                Notify(failed.Count == 0 ? "Subscriptions updated" : $"{ok} of {subs.Count} updated",
                    failed.Count == 0 ? $"{servers} servers" : refused ?? "Couldn't reach: " + string.Join(", ", failed));
                return "{}";
            }

            case "addRule":
            {
                var pattern = (Str("value") ?? "").Trim();
                if (pattern.Length == 0) throw new InvalidOperationException("Enter a domain or an IP range.");
                if (!Enum.TryParse<MatchType>(Str("match"), true, out var match) || match == MatchType.ProcessName)
                    throw new InvalidOperationException("Pick what the rule matches.");
                if (!Enum.TryParse<RuleAction>(Str("action"), true, out var action))
                    throw new InvalidOperationException("Pick where it goes.");
                await _db.UpsertRouteRuleAsync(new RouteRule
                {
                    MatchType = match, Pattern = pattern, Action = action,
                    SortOrder = _rules.Count == 0 ? 0 : _rules.Max(r => r.SortOrder) + 1,
                });
                await LoadRulesAsync();
                Notify("Rule added", ReconnectHint());
                return "{}";
            }

            case "toggleRule":
            {
                if (_rules.FirstOrDefault(r => r.Id == Str("id")) is { } rule)
                {
                    rule.Enabled = !rule.Enabled;
                    await _db.UpsertRouteRuleAsync(rule);
                    await LoadRulesAsync();
                }
                return "{}";
            }

            case "deleteRule":
                await _db.DeleteRouteRuleAsync(Str("id") ?? "");
                await LoadRulesAsync();
                return "{}";

            case "geoDownload":
            {
                var n = await DownloadRuleSetsAsync(refreshStale: true);
                Notify(n > 0 ? "Country rules downloaded" : HasRuleSets() ? "Country rules are up to date" : "Couldn't download the country rules",
                    n > 0 ? ReconnectHint() : HasRuleSets() ? "" : "Connect first and try again: GitHub may be blocked on this network.");
                return "{}";
            }

            case "reset":
                await ResetAsync(Str("what") ?? "");
                return "{}";

            default:
                return null;
        }
    }

    private string ReconnectHint() => IsConnected || IsConnecting ? "Reconnect to use it" : "";

    private async Task ResetAsync(string what)
    {
        switch (what)
        {
            case "servers":
                if (IsConnected || IsConnecting) await DisconnectAsync(waitStopped: true);
                foreach (var g in await _db.ListGroupsAsync()) await _subs.DeleteAsync(g.Id);
                SelectedProfileId = null;
                await ReloadAsync();
                Notify("All servers removed");
                break;
            case "pings":
                foreach (var r in _allRows)
                {
                    r.LatencyMs = null;
                    await _db.UpdateLatencyAsync(r.Id, null);
                }
                Notify("Ping results cleared");
                break;
            case "rules":
                foreach (var r in _rules) await _db.DeleteRouteRuleAsync(r.Id);
                await LoadRulesAsync();
                Notify("Routing rules removed");
                break;
            case "settings":
                _settings = new AppSettings { SelectedProfileId = _settings.SelectedProfileId };
                ApplyAndroidDefaults(_settings);
                LoadSettingsIntoVm();
                await SaveSettingsAsync();
                Notify("Settings reset", "Back to how Neoray came");
                break;
            default:
                throw new InvalidOperationException("Nothing to reset.");
        }
        StateWriter.Schedule();
    }

    private async Task LoadRulesAsync()
    {
        try { _rules = (await _db.ListRouteRulesAsync()).OrderBy(r => r.SortOrder).ToList(); }
        catch { _rules = []; }
        StateWriter.Schedule();
    }

    /// <summary>Rules sing-box on a phone can use: per-app (process) rules are Windows-only.</summary>
    private IEnumerable<RouteRule> PhoneRules() => _rules.Where(r => r.Enabled && r.MatchType != MatchType.ProcessName);

    // ══════════════════════════════ Country rule sets ══════════════════════════════

    private bool _geoBusy;

    private bool HasRuleSets() =>
        !new GeoRuleService(_paths).HasMissing(_settings.DirectCountries);

    private string? RuleSetsAge()
    {
        var files = new GeoRuleService(_paths).FilesFor(_settings.DirectCountries).Select(f => f.Path).Where(File.Exists).ToList();
        if (files.Count == 0) return null;
        return Ago(new DateTimeOffset(files.Min(File.GetLastWriteTimeUtc), TimeSpan.Zero));
    }

    /// <summary>Downloads the direct countries' rule sets; never throws. Connected, it goes through the VPN.</summary>
    private async Task<int> DownloadRuleSetsAsync(bool refreshStale)
    {
        if (_geoBusy || (_settings.DirectCountries?.Count ?? 0) == 0) return 0;
        _geoBusy = true;
        StateWriter.Schedule();
        try
        {
            return await new GeoRuleService(_paths).EnsureAsync(_settings.DirectCountries, null, refreshStale, TimeSpan.FromSeconds(25));
        }
        catch
        {
            return 0;
        }
        finally
        {
            _geoBusy = false;
            StateWriter.Schedule();
        }
    }

    // ══════════════════════════════ Settings beyond the switches ══════════════════════════════

    /// <summary>Settings without a view-model property: stored straight in AppSettings.</summary>
    private bool ApplyStoredSetting(string key, JsonElement v)
    {
        string Text() => v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        switch (key)
        {
            case "routing":
                _settings.RoutingMode = Text() == "smart" ? RoutingMode.Smart : RoutingMode.Global;
                if (_settings.RoutingMode == RoutingMode.Smart && !HasRuleSets()) _ = DownloadRuleSetsAsync(false);
                break;
            case "directCountries":
                _settings.DirectCountries = v.ValueKind == JsonValueKind.Array
                    ? v.EnumerateArray().Select(x => x.GetString()).OfType<string>().Where(c => GeoRuleService.Find(c) is not null).Distinct().ToList()
                    : [];
                if (!HasRuleSets()) _ = DownloadRuleSetsAsync(false);
                break;
            case "appRouting":
                _settings.AppRouting = Text() switch { "skip" => AppRoutingMode.Skip, "only" => AppRoutingMode.Only, _ => AppRoutingMode.Off };
                break;
            case "routedPackages":
                _settings.RoutedPackages = v.ValueKind == JsonValueKind.Array
                    ? v.EnumerateArray().Select(x => x.GetString()).OfType<string>().Where(p => p.Length > 0).Distinct().ToList()
                    : [];
                break;
            case "dnsStrategy":
                _settings.DnsStrategy = Text() is "prefer_ipv4" or "prefer_ipv6" or "ipv4_only" or "ipv6_only" ? Text() : "prefer_ipv4";
                break;
            case "tunStack":
                _settings.TunStack = Text() is "mixed" or "system" or "gvisor" ? Text() : "mixed";
                break;
            case "mtu":
                _settings.TunMtu = v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var mtu) ? Math.Clamp(mtu, 1280, 9000) : 9000;
                break;
            case "fakeDns":
                _settings.FakeDns = v.ValueKind == JsonValueKind.True;
                break;
            case "theme":
                _settings.Theme = Text() is "light" or "dark" ? Text() : "system";
                break;
            case "tzGuard":
                _tzGuard = Text() == "block" ? "block" : "warn";
                SavePref("tzGuard", _tzGuard);
                _ = ApplyTimeZoneGuardAsync();
                StateWriter.Schedule();
                return true;
            default:
                return false;
        }
        _ = SaveSettingsAsync();
        StateWriter.Schedule();
        return true;
    }

    // ══════════════════════════════ State ══════════════════════════════

    private void WriteManageState(Utf8JsonWriter w)
    {
        w.WriteStartObject("routing");
        w.WriteString("mode", _settings.RoutingMode == RoutingMode.Smart ? "smart" : "global");
        w.WriteStartArray("countries");
        foreach (var c in _settings.DirectCountries ?? []) w.WriteStringValue(c);
        w.WriteEndArray();
        w.WriteString("apps", _settings.AppRouting switch { AppRoutingMode.Skip => "skip", AppRoutingMode.Only => "only", _ => "off" });
        w.WriteStartArray("packages");
        foreach (var p in _settings.RoutedPackages ?? []) w.WriteStringValue(p);
        w.WriteEndArray();
        w.WriteStartArray("regions");
        foreach (var r in GeoRuleService.Regions)
        {
            w.WriteStartObject();
            w.WriteString("code", r.Code);
            w.WriteString("name", r.Name);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteBoolean("rulesReady", HasRuleSets());
        if (RuleSetsAge() is { } age) w.WriteString("rulesAge", age); else w.WriteNull("rulesAge");
        w.WriteBoolean("downloading", _geoBusy);
        w.WriteStartArray("rules");
        foreach (var r in _rules.Where(r => r.MatchType != MatchType.ProcessName))
        {
            w.WriteStartObject();
            w.WriteString("id", r.Id);
            w.WriteString("match", r.MatchType.ToString());
            w.WriteString("value", r.Pattern);
            w.WriteString("action", r.Action.ToString());
            w.WriteBoolean("enabled", r.Enabled);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteString("core", "sing-box");
        w.WriteEndObject();

        w.WriteStartObject("advanced");
        w.WriteString("dnsStrategy", _settings.DnsStrategy);
        w.WriteString("tunStack", _settings.TunStack);
        w.WriteNumber("mtu", _settings.TunMtu);
        w.WriteBoolean("fakeDns", _settings.FakeDns);
        w.WriteString("theme", _settings.Theme);
        w.WriteEndObject();
    }
}
