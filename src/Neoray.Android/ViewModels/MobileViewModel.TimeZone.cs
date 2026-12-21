using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Neoray.Engine.Safeguard;
using Neoray.Android.Host;
using Neoray.Engine.Services;

namespace Neoray.Android.ViewModels;

/// <summary>
/// The phone's time zone against the exit's. Websites read the time zone and compare it with the
/// IP's location. A normal Android app cannot change the system time zone (SET_TIME_ZONE is for
/// system apps only), so Neoray shows the mismatch, sends you to Date &amp; time settings, and can
/// pause the phone's traffic until the two match ("block").
/// </summary>
public sealed partial class MobileViewModel
{
    private const string BlockMode = "Block";
    private const string RuleMode = "Rule";

    /// <summary>"warn": show the mismatch; "block": also stop the phone's traffic until it is fixed.</summary>
    private string? _tzGuard;
    private string TzGuard => _tzGuard ??= LoadPref("tzGuard", "warn");

    /// <summary>The core is in Block mode: the tunnel rejects every app's traffic.</summary>
    private bool _tzBlocked;
    private List<SafeguardCheck> _lastChecks = [];
    private readonly SemaphoreSlim _tzGate = new(1, 1);

    private static string PhoneTimeZone()
    {
        try { return Java.Util.TimeZone.Default?.ID ?? TimeZoneInfo.Local.Id; }
        catch { return TimeZoneInfo.Local.Id; }
    }

    /// <summary>Same zone, or a zone with the same clock right now (Asia/Muscat for Asia/Dubai).</summary>
    private (string Phone, string Exit, bool Match) EvaluateTimeZone()
    {
        var phone = PhoneTimeZone();
        var exit = ExitTimeZone;
        if (string.IsNullOrEmpty(exit) || string.Equals(phone, exit, StringComparison.OrdinalIgnoreCase))
            return (phone, exit, true);
        try
        {
            var now = Java.Lang.JavaSystem.CurrentTimeMillis();
            var e = Java.Util.TimeZone.GetTimeZone(exit);
            var p = Java.Util.TimeZone.Default;
            // GetTimeZone answers GMT for a zone it does not know: treat that as unknown, not a match.
            var known = e is not null && e.ID == exit;
            return (phone, exit, known && p is not null && e!.GetOffset(now) == p.GetOffset(now));
        }
        catch
        {
            return (phone, exit, false);
        }
    }

    private SafeguardCheck TimeZoneCheck()
    {
        var (phone, exit, match) = EvaluateTimeZone();
        if (string.IsNullOrEmpty(exit))
            return new("timezone", "Time zone", CheckStatus.Info, "The exit's time zone is unknown.");
        if (match)
            return new("timezone", "Time zone", CheckStatus.Pass,
                string.Equals(phone, exit, StringComparison.OrdinalIgnoreCase)
                    ? $"The phone's time zone matches the exit ({exit})."
                    : $"The phone's time zone ({phone}) has the same clock as the exit ({exit}).");
        return new("timezone", "Time zone", CheckStatus.Warn,
            $"The phone is set to {phone}, the exit is in {exit}. Websites can compare the two.");
    }

    /// <summary>After returning from Date &amp; time settings: grade the time zone again, no network tests.</summary>
    private async Task RecheckTimeZoneAsync()
    {
        if (IsConnected && HasSafeguardReport && _lastChecks.Count > 0)
        {
            var fresh = TimeZoneCheck();
            var i = _lastChecks.FindIndex(c => c.Id == "timezone");
            if (i < 0 || _lastChecks[i] != fresh)
            {
                if (i < 0) _lastChecks.Add(fresh); else _lastChecks[i] = fresh;
                PublishChecks(_lastChecks);
            }
        }
        await ApplyTimeZoneGuardAsync();
        StateWriter.Schedule();
    }

    private void PublishChecks(List<SafeguardCheck> checks)
    {
        var score = SafeguardReport.ComputeScore(checks);
        // Your real IP on the exit hides nothing, whatever else passes.
        if (checks.Any(c => c.Id == "exit-ip" && c.Status == CheckStatus.Fail)) score = Math.Min(score, 20);
        var report = new SafeguardReport(DateTimeOffset.Now, score, null, null, false, null, checks);
        SafeguardChecks.Clear();
        foreach (var c in checks) SafeguardChecks.Add(SafeguardCheckRow.From(c, RevealIp));
        SafeguardScore = report.Score;
        SafeguardGrade = report.Grade;
        HasSafeguardReport = true;
        var issues = checks.Count(c => c.Status is CheckStatus.Fail or CheckStatus.Warn);
        SafeguardStatusLine = $"{(issues == 0 ? "No issues" : $"{issues} issue(s) found")} · {DateTime.Now:HH:mm}";
    }

    /// <summary>Block or let through to match the setting and the current time zone.</summary>
    private async Task ApplyTimeZoneGuardAsync()
    {
        await _tzGate.WaitAsync();
        try
        {
            var block = IsConnected && TzGuard == "block" && !string.IsNullOrEmpty(ExitTimeZone) && !EvaluateTimeZone().Match;
            if (block == _tzBlocked) return;
            if (await SetCoreModeAsync(block ? BlockMode : RuleMode))
            {
                _tzBlocked = block;
                Notify(block ? $"Internet paused: set the phone's time zone to {ExitTimeZone}" : "Time zone matches: internet is back");
            }
            else if (block)
            {
                Notify("Couldn't pause the internet. Change the time zone by hand.");
            }
        }
        finally
        {
            _tzGate.Release();
            StateWriter.Schedule();
        }
    }

    /// <summary>Switches the core's Clash mode and reads it back; Block also drops open connections.</summary>
    private async Task<bool> SetCoreModeAsync(string mode)
    {
        if (_settings.ClashApiPort <= 0) return false;
        try
        {
            using var http = new HttpClient
            {
                BaseAddress = new Uri($"http://127.0.0.1:{_settings.ClashApiPort}"),
                Timeout = TimeSpan.FromSeconds(3),
            };
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TrafficMonitor.ApiSecret);
            using var body = new StringContent($"{{\"mode\":\"{mode}\"}}", Encoding.UTF8, "application/json");
            using var res = await http.PatchAsync("/configs", body);
            if (!res.IsSuccessStatusCode) return false;
            var now = JsonNode.Parse(await http.GetStringAsync("/configs"))?["mode"]?.GetValue<string>();
            if (!string.Equals(now, mode, StringComparison.OrdinalIgnoreCase)) return false;
            if (mode == BlockMode)
                using (await http.DeleteAsync("/connections")) { }
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Adds the rule Block mode uses: the phone's traffic (the TUN inbound) is rejected, while
    /// Neoray's own checks through the local proxy still work. Rule mode is the default.
    /// </summary>
    private static string WithTimeZoneBlockRule(string config)
    {
        try
        {
            var root = JsonNode.Parse(config)?.AsObject();
            if (root?["experimental"]?["clash_api"] is not JsonObject api || root["route"]?["rules"] is not JsonArray rules)
                return config;
            api["default_mode"] = RuleMode;
            rules.Insert(0, new JsonObject
            {
                ["inbound"] = new JsonArray("tun-in"),
                ["clash_mode"] = BlockMode,
                ["action"] = "reject",
            });
            return root.ToJsonString();
        }
        catch
        {
            return config;
        }
    }

    private void WriteTimeZoneState(System.Text.Json.Utf8JsonWriter w)
    {
        var (phone, exit, match) = EvaluateTimeZone();
        w.WriteStartObject("tz");
        w.WriteString("phone", phone);
        w.WriteString("exit", exit);
        w.WriteBoolean("match", match);
        w.WriteString("guard", TzGuard);
        w.WriteBoolean("blocked", _tzBlocked);
        w.WriteEndObject();
    }

    private static global::Android.Content.ISharedPreferences? Prefs =>
        global::Android.App.Application.Context.GetSharedPreferences("neoray.ui", global::Android.Content.FileCreationMode.Private);

    private static string LoadPref(string key, string fallback)
    {
        try { return Prefs?.GetString(key, fallback) ?? fallback; }
        catch { return fallback; }
    }

    private static void SavePref(string key, string value)
    {
        try
        {
            using var e = Prefs?.Edit();
            e?.PutString(key, value);
            e?.Apply();
        }
        catch
        {
            // a lost preference falls back to "warn"
        }
    }
}
