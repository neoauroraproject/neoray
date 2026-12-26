using System.Text.Json;
using Neoray.Android.Host;
using Neoray.Android.Platform;
using Neoray.Engine.Models;

namespace Neoray.Android.ViewModels;

/// <summary>
/// The home screen widgets, the quick settings tile and the notification: the few things they show
/// (<see cref="WriteGlance"/>, read by android/ui/…/widget/Glance.kt) and what they can do. A tap
/// may be what started the process, so every operation waits until the servers are loaded, and
/// holds the tunnel service in the foreground meanwhile so Android neither freezes nor stops it.
/// </summary>
public sealed partial class MobileViewModel
{
    private const int MaxPlaces = 40;

    private readonly TaskCompletionSource _loaded = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The connect a widget started and that is still choosing or switching servers.</summary>
    private object? _glanceOp;

    /// <summary>Changes with every connect and disconnect, so a cancelled connect stops where it is.</summary>
    private int _connectGeneration;

    /// <summary>A disconnect was asked for and the tunnel is still closing.</summary>
    private bool _stopping;

    /// <summary>The last thing asked for was a disconnect: a check that ends late must not count as connected.</summary>
    private volatile bool _wantOff;

    private bool IsStopping => _stopping && _glanceOp is null && _tunnel.State != TunnelState.Stopped;

    private async Task<string?> HandleGlanceAsync(string method, JsonElement a)
    {
        string Key() => a.ValueKind == JsonValueKind.Object && a.TryGetProperty("key", out var v) ? v.GetString() ?? "" : "";
        switch (method)
        {
            case "tunnelState": // NeoVpnService
                _tunnel.Report((TunnelState)a.GetProperty("state").GetInt32(), a.TryGetProperty("error", out var e) ? e.GetString() : null);
                return "{}";
            case "glanceToggle":
                await GlanceToggleAsync();
                return "{}";
            case "glanceConnect":
                if (!IsLinkUp) await GlanceRunAsync(() => ConnectAsync(null));
                return "{}";
            case "glancePlace":
                await GlancePlaceAsync(Key());
                return "{}";
            default:
                return null;
        }
    }

    private bool IsLinkUp => _glanceOp is not null || IsReconnecting
                             || ConnectionState is ConnectionState.Connected or ConnectionState.Connecting;

    private async Task GlanceToggleAsync()
    {
        if (IsStopping) return;
        if (IsLinkUp)
        {
            _glanceOp = null;
            await DisconnectAsync();
            StateWriter.Schedule();
            return;
        }
        await GlanceRunAsync(() => ConnectAsync(null));
    }

    /// <summary>"any", "c:de" (the fastest server there) or "s:id" (one server).</summary>
    private Task GlancePlaceAsync(string key) => GlanceRunAsync(async () =>
    {
        var code = key.StartsWith("c:", StringComparison.Ordinal) ? key[2..] : null;
        var id = key.StartsWith("s:", StringComparison.Ordinal) ? key[2..] : null;
        if (code is null && id is null && key != "any") return;

        if (IsConnected && _liveProfileId is { } live &&
            (live == id || code is not null && string.Equals(_allRows.FirstOrDefault(r => r.Id == live)?.FlagCode, code, StringComparison.OrdinalIgnoreCase)))
            return; // already there

        var op = _glanceOp;
        if (_tunnel.State != TunnelState.Stopped || IsReconnecting)
        {
            // Off first: through the VPN every server would answer a ping at the same speed.
            await DisconnectAsync(waitStopped: true);
            if (_glanceOp != op) return;
            _tunnel.Hold();
        }

        var generation = _connectGeneration;
        if (id is not null)
        {
            if (UsesAutoServer) ConnectProfileId = "Manual";
        }
        else if (UsesAutoServer)
        {
            // Smart and Gaming choose the server themselves, now in this place.
            SmartLocation = _allRows.Select(r => r.FlagCode).FirstOrDefault(f => string.Equals(f, code, StringComparison.OrdinalIgnoreCase)) ?? "";
        }
        else
        {
            var rows = code is null ? _allRows : _allRows.Where(r => string.Equals(r.FlagCode, code, StringComparison.OrdinalIgnoreCase)).ToList();
            id = rows.Count == 1 ? rows[0].Id : await PickFastestAsync(location: code ?? "");
            if (id is null) return;
        }
        if (_glanceOp != op || generation != _connectGeneration) return; // cancelled meanwhile
        await ConnectAsync(id);
    });

    private async Task GlanceRunAsync(Func<Task> work)
    {
        var op = _glanceOp = new object();
        if (_tunnel.State == TunnelState.Stopped) _tunnel.Hold();
        StateWriter.Schedule();
        try
        {
            await _loaded.Task;
            if (_glanceOp == op) await work();
        }
        finally
        {
            if (_glanceOp == op)
            {
                _glanceOp = null;
                // It came to nothing (no server, no permission, an error): take the notification away.
                if (ConnectionState is not (ConnectionState.Connected or ConnectionState.Connecting) && _tunnel.State == TunnelState.Stopped)
                    _tunnel.Stop();
            }
            StateWriter.Schedule();
        }
    }

    /// <summary>Null until the servers are loaded: an empty list would only blank the widgets.</summary>
    public string? WriteGlance() => !_loaded.Task.IsCompleted ? null : Json(w =>
    {
        var busy = _glanceOp is not null || IsReconnecting || ConnectionState == ConnectionState.Connecting;
        var on = !busy && !IsStopping && IsConnected;
        var row = (busy || on) && _liveProfileId is { } live ? _allRows.FirstOrDefault(r => r.Id == live) : null;
        var target = row ?? (UsesAutoServer ? null : SelectedRow);
        var flag = on && ExitFlag is { } ef ? ef : target?.FlagCode ?? (UsesAutoServer && SmartLocation.Length > 0 ? SmartLocation : null);

        w.WriteString("state", IsStopping ? "stopping" : busy ? "connecting" : ConnectionState switch
        {
            ConnectionState.Connected => "on",
            ConnectionState.Error => "error",
            _ => "off",
        });
        w.WriteString("stage", IsReconnecting ? "reconnect" : _stage);
        w.WriteString("message", IsReconnecting ? _reconnectWhy : StatusMessage);
        w.WriteNumber("since", on ? _connectedSince?.ToUnixTimeMilliseconds() ?? 0 : 0);
        w.WriteNumber("ping", on ? _verifyMs : 0);
        w.WriteString("server", target?.DisplayName ?? "");
        w.WriteString("proto", target?.Meta ?? "");
        w.WriteString("flag", flag?.ToLowerInvariant() ?? "");
        w.WriteString("country", on && ExitFlag is not null ? ExitCountry : flag is null ? "" : CountryName(flag));
        w.WriteString("city", on ? ExitCity : "");
        w.WriteString("ip", on ? ExitIp : "");
        w.WriteString("isp", on ? ExitIsp : "");
        w.WriteNumber("servers", _allRows.Count);

        w.WriteStartObject("traffic");
        w.WriteNumber("down", on ? Rates.Down : 0);
        w.WriteNumber("up", on ? Rates.Up : 0);
        w.WriteNumber("downTotal", on ? Rates.DownTotal : 0);
        w.WriteNumber("upTotal", on ? Rates.UpTotal : 0);
        w.WriteEndObject();

        if (target is not null && UsageCards.FirstOrDefault(c => c.GroupId == target.GroupId) is { } plan && (plan.HasQuota || plan.DaysLeft is not null))
        {
            w.WriteStartObject("plan");
            w.WriteString("left", plan.HasQuota ? $"{plan.RemainingValue} {plan.RemainingUnit}".Trim() : "");
            w.WriteNumber("days", plan.DaysLeft ?? -1);
            w.WriteEndObject();
        }

        // The places to pick from: anywhere, each country, then the servers whose country is unknown.
        w.WriteStartArray("places");
        if (_allRows.Count > 0)
        {
            var liveRow = on || busy ? row : null;
            void Place(string key, string code, string label, bool here, IEnumerable<ProfileRow> rows)
            {
                w.WriteStartObject();
                w.WriteString("key", key);
                w.WriteString("flag", code);
                w.WriteString("label", label);
                w.WriteBoolean("here", here);
                w.WriteNumber("ping", rows.Where(r => r.LatencyMs is > 0).Select(r => r.LatencyMs!.Value).DefaultIfEmpty(0).Min());
                w.WriteEndObject();
            }
            if (_allRows.Count > 1) Place("any", "", "Fastest server", false, _allRows);
            var left = MaxPlaces;
            foreach (var g in _allRows.Where(r => !string.IsNullOrEmpty(r.FlagCode))
                         .GroupBy(r => r.FlagCode!.ToLowerInvariant()).OrderBy(g => CountryName(g.Key), StringComparer.Ordinal).Take(left))
            {
                left--;
                Place("c:" + g.Key, g.Key, CountryName(g.Key), liveRow is not null && string.Equals(liveRow.FlagCode, g.Key, StringComparison.OrdinalIgnoreCase), g);
            }
            foreach (var r in _allRows.Where(r => string.IsNullOrEmpty(r.FlagCode)).Take(Math.Max(0, left)))
                Place("s:" + r.Id, "", r.DisplayName, liveRow?.Id == r.Id, [r]);
        }
        w.WriteEndArray();
    });
}
