using System.Text;
using System.Text.Json;
using Neoray.Engine.Locking;
using Neoray.Engine.Models;
using Neoray.Engine.Safeguard;
using Neoray.Engine.Services;

namespace Neoray.Android.ViewModels;

/// <summary>
/// The view-model as the Compose screens see it: operations by name (<see cref="HandleAsync"/>) and
/// one JSON snapshot of everything shown (<see cref="WriteState"/>). The field names are read by
/// android/ui/…/core/Model.kt; change both together.
/// </summary>
public sealed partial class MobileViewModel
{
    /// <summary>Runs one call from the screens on the main thread; the result is a JSON object.</summary>
    public async Task<string> HandleAsync(string method, JsonElement a)
    {
        string? Str(string key) => a.ValueKind == JsonValueKind.Object && a.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

        switch (method)
        {
            case "connect":
            {
                var id = Str("id");
                if (id is null) await ConnectToggle();
                else await ConnectProfile(id);
                return "{}";
            }
            case "disconnect":
                _glanceOp = null;
                await DisconnectAsync();
                return "{}";
            case "reapply":
            {
                // Same server again with the settings as they are now.
                var live = _liveProfileId;
                if (live is null || ConnectionState is not (ConnectionState.Connected or ConnectionState.Connecting)) return "{}";
                await DisconnectAsync(waitStopped: true);
                await ConnectAsync(live);
                return "{}";
            }
            case "select":
            {
                var id = Str("id") ?? throw new InvalidOperationException("No server given.");
                if (UsesAutoServer) ConnectProfileId = "Manual";
                await SelectServerAsync(id);
                return "{}";
            }
            case "mode":
                if (Str("id") is { } mode && ConnectProfiles.Any(p => p.Id == mode)) ConnectProfileId = mode;
                return "{}";
            case "location":
                SmartLocation = Str("code") ?? "";
                return "{}";
            case "peek":
            {
                var p = Peek(Str("text"));
                return Json(w =>
                {
                    w.WriteBoolean("ok", p.Ok);
                    w.WriteString("kind", p.Kind);
                    w.WriteString("label", p.Label);
                    w.WriteBoolean("needsPassword", p.NeedsPassword);
                    w.WriteNumber("count", p.Count);
                });
            }
            case "import":
            {
                var select = a.TryGetProperty("select", out var sel) && sel.ValueKind == JsonValueKind.True;
                var r = await ImportAsync(Str("text") ?? "", Str("password"), Str("name"), select);
                return ImportJson(r);
            }
            case "importFile":
            {
                var bytes = Convert.FromBase64String(Str("data") ?? "");
                var text = LockedFile.ToLink(bytes) ?? DecodeText(bytes)
                           ?? throw new InvalidOperationException("That file isn't a config Neoray can read.");
                var p = Peek(text);
                if (p.NeedsPassword)
                    return Json(w => { w.WriteBoolean("needsPassword", true); w.WriteString("text", text); });
                return ImportJson(await ImportAsync(text, null, null, select: true));
            }
            case "ping":
            {
                List<ProfileRow> rows;
                if (a.TryGetProperty("ids", out var ids) && ids.ValueKind == JsonValueKind.Array)
                {
                    var set = ids.EnumerateArray().Select(x => x.GetString()).ToHashSet();
                    rows = _allRows.Where(r => set.Contains(r.Id)).ToList();
                }
                else
                {
                    var gid = Str("groupId");
                    rows = _allRows.Where(r => gid is null || r.GroupId == gid).ToList();
                }
                await PingRowsAsync(rows);
                return "{}";
            }
            case "refresh":
                await RefreshGroup(Str("groupId"));
                return "{}";
            case "delete":
                await DeleteProfile(Str("id") ?? "");
                return "{}";
            case "link":
            {
                var link = await ProfileLinkAsync(Str("id") ?? "")
                           ?? throw new InvalidOperationException("This server can't be shared as a link.");
                return Json(w => w.WriteString("link", link));
            }
            case "recheck":
                if (IsConnected) await RunSafeguardAsync();
                return "{}";
            case "checkAi":
                await CheckAiServices();
                return "{}";
            case "refreshUsage":
                await RefreshUsage();
                return "{}";
            case "setting":
                ApplySetting(Str("key") ?? "", a.TryGetProperty("value", out var value) ? value : default);
                return "{}";
            default:
                return await HandleGlanceAsync(method, a)
                       ?? await HandleManageAsync(method, a)
                       ?? throw new InvalidOperationException($"Unknown operation: {method}");
        }
    }

    private void ApplySetting(string key, JsonElement v)
    {
        bool On() => v.ValueKind == JsonValueKind.True;
        string Text() => v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        switch (key)
        {
            case "dnsLeak": SafeguardDnsLeakTest = On(); break;
            case "mux": MuxEnabled = On(); break;
            case "fragment": FragmentEnabled = On(); break;
            case "sniff": SniffingEnabled = On(); break;
            case "ipv6": TunIpv6 = On(); break;
            case "remoteDns": RemoteDns = Text(); break;
            case "directDns": DirectDns = Text(); break;
            default:
                if (!ApplyStoredSetting(key, v)) throw new InvalidOperationException($"Unknown setting: {key}");
                break;
        }
    }

    private static string? DecodeText(byte[] bytes)
    {
        try
        {
            var text = new UTF8Encoding(false, true).GetString(bytes).Trim('\uFEFF', ' ', '\r', '\n', '\t');
            return text.Length == 0 ? null : text;
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    private static string ImportJson(ImportResult r) => Json(w =>
    {
        w.WriteNumber("added", r.Added);
        if (r.FirstId is null) w.WriteNull("selectedId"); else w.WriteString("selectedId", r.FirstId);
        w.WriteString("title", r.Title);
        w.WriteString("body", r.Body);
    });

    private static string Json(Action<Utf8JsonWriter> body)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            body(w);
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    // ══════════════════════════════ State snapshot ══════════════════════════════

    public string WriteState() => Json(w =>
    {
        w.WriteStartObject("conn");
        w.WriteString("state", IsReconnecting ? "connecting" : ConnectionState switch
        {
            ConnectionState.Connected => "on",
            ConnectionState.Connecting => "connecting",
            ConnectionState.Error => "error",
            _ => "off",
        });
        w.WriteString("message", IsReconnecting ? _reconnectWhy : StatusMessage);
        w.WriteNumber("retryIn", IsReconnecting ? _reconnectIn : 0);
        w.WriteNumber("attempt", IsReconnecting ? _reconnectTry : 0);
        w.WriteString("stage", IsReconnecting ? "reconnect" : _stage);
        w.WriteNumber("verifyMs", _verifyMs);
        w.WriteNumber("since", _connectedSince?.ToUnixTimeMilliseconds() ?? 0);
        if (_liveProfileId is { } live && ConnectionState is ConnectionState.Connected or ConnectionState.Connecting)
            w.WriteString("liveId", live);
        else
            w.WriteNull("liveId");
        w.WriteEndObject();

        w.WriteStartObject("traffic");
        w.WriteNumber("down", Rates.Down);
        w.WriteNumber("up", Rates.Up);
        w.WriteNumber("downTotal", Rates.DownTotal);
        w.WriteNumber("upTotal", Rates.UpTotal);
        w.WriteEndObject();

        if (SelectedRow?.Id is { } sel) w.WriteString("selectedId", sel); else w.WriteNull("selectedId");
        w.WriteString("mode", ConnectProfileId);
        w.WriteString("location", SmartLocation);
        w.WriteStartArray("locations");
        foreach (var l in SmartLocations)
        {
            w.WriteStartObject();
            w.WriteString("code", l.Code);
            w.WriteString("label", l.Label);
            w.WriteEndObject();
        }
        w.WriteEndArray();

        w.WriteStartArray("servers");
        foreach (var r in _allRows)
        {
            w.WriteStartObject();
            w.WriteString("id", r.Id);
            w.WriteString("name", r.Name);
            w.WriteString("type", r.Type);
            w.WriteString("meta", r.Meta);
            w.WriteString("endpoint", r.Endpoint);
            if (r.FlagCode is { } f) w.WriteString("flag", f.ToLowerInvariant()); else w.WriteNull("flag");
            w.WriteString("groupId", r.GroupId);
            if (r.LatencyMs is { } ms) w.WriteNumber("ping", ms); else w.WriteNull("ping");
            w.WriteBoolean("testing", r.IsPingTesting);
            w.WriteBoolean("protected", r.IsProtected);
            w.WriteEndObject();
        }
        w.WriteEndArray();

        w.WriteStartArray("groups");
        foreach (var g in GroupTabs.Where(t => !t.IsAll))
        {
            w.WriteStartObject();
            w.WriteString("id", g.Id);
            w.WriteString("name", g.Name);
            w.WriteString("kind", g.IsProtected ? (g.SourceText == "Locked config" ? "locked" : "service") : g.IsSubscription ? "subscription" : "local");
            w.WriteNumber("count", g.Count);
            w.WriteString("source", g.SourceText ?? "");
            if (g.UpdatedText is { } u) w.WriteString("updated", u); else w.WriteNull("updated");
            if (g.QuotaText is { } q) w.WriteString("quotaText", q); else w.WriteNull("quotaText");
            w.WriteNumber("quotaPercent", g.QuotaPercent);
            w.WriteBoolean("quotaWarn", g.QuotaWarn);
            w.WriteBoolean("quotaBad", g.QuotaBad);
            var entity = _groups.FirstOrDefault(x => x.Id == g.Id);
            w.WriteNumber("autoMinutes", entity?.AutoUpdateMinutes ?? 0);
            if (g.IsSubscription && !g.IsProtected && entity?.Url is { } url) w.WriteString("url", url); else w.WriteNull("url");
            w.WriteEndObject();
        }
        w.WriteEndArray();

        if (_home is not null || HomeIp != "—")
        {
            w.WriteStartObject("home");
            w.WriteString("country", HomeCountry);
            w.WriteString("ip", HomeIp);
            w.WriteString("isp", HomeIsp);
            if (HomeFlag is { } hf) w.WriteString("flag", hf); else w.WriteNull("flag");
            w.WriteString("tz", _home?.TimeZone ?? "");
            w.WriteString("city", _home?.City ?? "");
            w.WriteEndObject();
        }
        if (IsConnected && !string.IsNullOrEmpty(ExitIp))
        {
            w.WriteStartObject("exit");
            w.WriteString("country", ExitCountry);
            w.WriteString("ip", ExitIp);
            w.WriteString("isp", ExitIsp);
            if (ExitFlag is { } ef) w.WriteString("flag", ef); else w.WriteNull("flag");
            w.WriteString("tz", ExitTimeZone);
            w.WriteString("city", ExitCity);
            w.WriteEndObject();
        }

        WriteTimeZoneState(w);
        w.WriteStartObject("safeguard");
        w.WriteBoolean("has", HasSafeguardReport);
        w.WriteBoolean("testing", IsTesting);
        w.WriteNumber("score", SafeguardScore);
        w.WriteString("grade", HasSafeguardReport ? SafeguardGrade : "");
        w.WriteString("status", IsConnected ? SafeguardStatusLine : "");
        w.WriteStartArray("checks");
        foreach (var c in SafeguardChecks)
        {
            w.WriteStartObject();
            w.WriteString("title", c.Title);
            w.WriteString("detail", c.RawDetail);
            w.WriteString("status", c.Status);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();

        w.WriteStartObject("ai");
        w.WriteBoolean("checking", AiChecking);
        w.WriteString("summary", AiSummary);
        w.WriteStartArray("services");
        foreach (var s in AiServices)
        {
            w.WriteStartObject();
            w.WriteString("name", s.Name);
            w.WriteString("state", s.IsChecking ? "checking" : s.State switch
            {
                AiAccessState.Ok => "ok",
                AiAccessState.Geo => "geo",
                AiAccessState.Challenge => "challenge",
                AiAccessState.Error => "error",
                _ => "none",
            });
            w.WriteString("status", s.StatusText);
            w.WriteString("hint", s.Hint);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();

        w.WriteStartArray("usage");
        foreach (var u in UsageCards)
        {
            w.WriteStartObject();
            w.WriteString("groupId", u.GroupId);
            w.WriteString("name", u.Name);
            w.WriteBoolean("hasQuota", u.HasQuota);
            w.WriteString("remaining", u.RemainingValue);
            w.WriteString("remainingUnit", u.RemainingUnit);
            w.WriteString("used", u.UsedText);
            w.WriteString("total", u.TotalText.StartsWith("of ", StringComparison.Ordinal) ? u.TotalText[3..] : u.TotalText);
            w.WriteNumber("usedPercent", u.UsedPercent);
            w.WriteString("download", u.DownloadText);
            w.WriteString("upload", u.UploadText);
            w.WriteBoolean("hasExpiry", u.HasExpiry);
            if (u.DaysLeft is { } d) w.WriteNumber("daysLeft", d); else w.WriteNull("daysLeft");
            w.WriteString("expiry", u.ExpiryText);
            w.WriteBoolean("warn", u.Warn);
            w.WriteBoolean("bad", u.Bad);
            w.WriteString("updated", u.UpdatedText);
            w.WriteString("servers", u.ServersText);
            w.WriteEndObject();
        }
        w.WriteEndArray();

        w.WriteStartObject("settings");
        w.WriteBoolean("dnsLeak", SafeguardDnsLeakTest);
        w.WriteBoolean("mux", MuxEnabled);
        w.WriteBoolean("fragment", FragmentEnabled);
        w.WriteBoolean("sniff", SniffingEnabled);
        w.WriteBoolean("ipv6", TunIpv6);
        w.WriteString("remoteDns", RemoteDns);
        w.WriteString("directDns", DirectDns);
        w.WriteEndObject();

        WriteManageState(w);
        w.WriteString("version", AppVersion);
    });
}
