using System.Net;

namespace Neoray.Engine.Safeguard;

/// <summary>
/// How a leak-test result is graded: exit IP and country, WebRTC (STUN) and DNS. Pure functions, so
/// every platform scores the same way. Same rules and wording as SafeguardService on Windows
/// (AddExitChecks, EvaluateStun, EvaluateDns), which should move to call these.
/// </summary>
public static class SafeguardRules
{
    public static bool IsIran(string? countryCode) =>
        string.Equals(countryCode, "IR", StringComparison.OrdinalIgnoreCase);

    public static void AddExitChecks(List<SafeguardCheck> checks, GeoVerdict exit, GeoVerdict? home)
    {
        if (!exit.Success)
        {
            checks.Add(new("exit-ip", "Exit IP", CheckStatus.Fail, "Could not determine the exit IP through the tunnel."));
            return;
        }

        if (home is { Success: true } && exit.Ip == home.Ip)
            checks.Add(new("exit-ip", "Exit IP", CheckStatus.Fail,
                $"Traffic is leaving with your real IP ({exit.Ip}). The tunnel is not in the path."));
        else
            checks.Add(new("exit-ip", "Exit IP", CheckStatus.Pass, $"Exit IP {exit.Ip} ({exit.Isp ?? "unknown ISP"})."));

        if (IsIran(exit.CountryCode))
            checks.Add(new("exit-country", "Exit country", CheckStatus.Fail,
                "The exit is inside Iran. This server only relays domestically; it does not hide your location."));
        else if (home is { Success: true } && exit.CountryCode is not null &&
                 string.Equals(exit.CountryCode, home.CountryCode, StringComparison.OrdinalIgnoreCase))
            checks.Add(new("exit-country", "Exit country", CheckStatus.Warn,
                $"The exit is in the same country as you ({exit.CountryCode})."));
        else
            checks.Add(new("exit-country", "Exit country", CheckStatus.Pass, $"Exit location: {exit.Display}."));

        if (exit.Confidence < 0.6)
        {
            var seen = string.Join(", ", exit.Samples.Where(s => s.Success).Select(s => $"{s.Provider}={s.CountryCode ?? "?"}"));
            checks.Add(new("geo-consistency", "Location consistency", CheckStatus.Warn,
                $"Geolocation services disagree about this IP ({seen}). Sites may place you in different countries."));
        }
        else
        {
            checks.Add(new("geo-consistency", "Location consistency", CheckStatus.Pass,
                $"{exit.Responded} services agree on {exit.CountryCode} ({exit.Confidence:P0})."));
        }
    }

    public static SafeguardCheck EvaluateStun(IPAddress? mapped, GeoVerdict exit, GeoVerdict? home, bool tun)
    {
        const string id = "webrtc";
        const string title = "WebRTC / UDP leak";
        if (mapped is null)
            return new(id, title, CheckStatus.Pass, "STUN did not get a reply; WebRTC cannot reveal an address over UDP.");

        var ip = mapped.ToString();
        if (home is { Success: true } && ip == home.Ip)
            return new(id, title, CheckStatus.Fail, tun
                ? $"UDP traffic leaves with your real IP ({ip}). WebRTC in browsers will expose it."
                : $"UDP bypasses the proxy: WebRTC in browsers will expose your real IP ({ip}). Use TUN, or disable WebRTC in the browser.");

        if (exit.Success && ip == exit.Ip)
            return new(id, title, CheckStatus.Pass, $"STUN sees the exit IP ({ip}).");

        return new(id, title, CheckStatus.Warn, $"STUN sees {ip}, which is neither the exit IP nor a known real IP.");
    }

    public static SafeguardCheck EvaluateDns(LeakTester.DnsLeakResult dns, GeoVerdict? home, bool tun)
    {
        const string id = "dns-leak";
        const string title = "DNS leak";
        if (!dns.Ran)
            return new(id, title, CheckStatus.Info, $"DNS leak test unavailable: {dns.Error}");
        if (dns.Resolvers.Count == 0)
            return new(id, title, CheckStatus.Pass, "No resolver outside the tunnel received the test queries.");

        var leaking = dns.Resolvers.Where(r =>
                IsIran(r.CountryCode) ||
                (home?.CountryCode is { } hc && string.Equals(r.CountryCode, hc, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        var list = string.Join(", ", dns.Resolvers.Take(4).Select(r => $"{r.Ip} ({r.CountryCode ?? "?"})"));
        if (leaking.Count == 0)
            return new(id, title, CheckStatus.Pass, $"Queries were answered by resolvers abroad: {list}.");

        return new(id, title, tun ? CheckStatus.Fail : CheckStatus.Warn,
            $"Your ISP's / local resolvers saw your DNS queries: {list}. They can log which sites you visit.");
    }
}
