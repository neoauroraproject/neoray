using System.Text.Json;
using Neoray.Engine.Models;
using Neoray.Engine.Services;

namespace Neoray.Engine.Safeguard;

/// <summary>
/// Finds the public IP and location as the rest of the internet sees it, by asking several
/// independent geolocation services at once and taking the majority answer. A single provider
/// can be stale or wrong for a datacenter range; agreement between them is what we trust.
/// </summary>
public sealed class GeoLocator
{
    private sealed record Provider(string Name, string Url, Func<string, GeoSample> Parse);

    private static readonly Provider[] Providers =
    [
        new("cloudflare", "https://www.cloudflare.com/cdn-cgi/trace", ParseCloudflareTrace),
        new("ip-api", "http://ip-api.com/json/?fields=status,message,country,countryCode,regionName,city,timezone,isp,query", ParseIpApi),
        new("ipwho.is", "https://ipwho.is/", ParseIpWhoIs),
        new("ipinfo", "https://ipinfo.io/json", ParseIpInfo),
        new("ipapi.co", "https://ipapi.co/json/", ParseIpApiCo),
    ];

    /// <param name="throughCore">True: measure the tunnel exit. False: measure the real (home) connection.</param>
    public async Task<GeoVerdict> LocateAsync(
        AppSettings settings,
        bool throughCore,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        var perRequest = timeout ?? TimeSpan.FromSeconds(8);
        var tasks = Providers.Select(p => QueryAsync(p, settings, throughCore, perRequest, cancellationToken));
        var samples = await Task.WhenAll(tasks).ConfigureAwait(false);
        return Consensus(samples);
    }

    /// <summary>Cheap single-request exit IP check used by the monitor.</summary>
    public async Task<string?> QuickIpAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        var sample = await QueryAsync(Providers[0], settings, throughCore: true, TimeSpan.FromSeconds(6), cancellationToken)
            .ConfigureAwait(false);
        return sample.Success ? sample.Ip : null;
    }

    private static async Task<GeoSample> QueryAsync(
        Provider provider,
        AppSettings settings,
        bool throughCore,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        try
        {
            using var client = ConnectivityService.CreateClient(settings, throughCore, timeout);
            var body = await client.GetStringAsync(provider.Url, cancellationToken).ConfigureAwait(false);
            return provider.Parse(body);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Failed(provider.Name, ConnectivityService.Unwrap(ex).Message);
        }
    }

    /// <summary>Majority vote: IP first, then country among providers that saw that IP.</summary>
    public static GeoVerdict Consensus(IReadOnlyList<GeoSample> samples)
    {
        var ok = samples.Where(s => s.Success).ToList();
        if (ok.Count == 0)
            return GeoVerdict.Empty(samples);

        var ip = MostCommon(ok.Select(s => s.Ip))!;
        var country = MostCommon(ok.Select(s => s.CountryCode?.ToUpperInvariant()));
        var agreeing = country is null
            ? ok
            : ok.Where(s => string.Equals(s.CountryCode, country, StringComparison.OrdinalIgnoreCase)).ToList();

        var withCountry = ok.Count(s => !string.IsNullOrEmpty(s.CountryCode));
        var confidence = withCountry == 0 ? 0 : (double)agreeing.Count / withCountry;

        return new GeoVerdict(
            ip,
            country,
            MostCommon(agreeing.Select(s => s.Country)),
            MostCommon(agreeing.Select(s => s.City)),
            MostCommon(agreeing.Select(s => s.TimeZone)),
            MostCommon(agreeing.Select(s => s.Isp)),
            confidence,
            ok.Count,
            samples);
    }

    private static string? MostCommon(IEnumerable<string?> values) =>
        values
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .GroupBy(v => v!.Trim(), StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key)
            .FirstOrDefault();

    private static GeoSample Failed(string provider, string error) =>
        new(provider, null, null, null, null, null, null, null, error);

    // ── Parsers (public for tests) ───────────────────────────────────────────

    public static GeoSample ParseCloudflareTrace(string body)
    {
        string? ip = null, loc = null;
        foreach (var line in body.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = line.IndexOf('=');
            if (eq <= 0)
                continue;
            var key = line[..eq];
            var value = line[(eq + 1)..];
            if (key == "ip") ip = value;
            else if (key == "loc") loc = value;
        }

        // Cloudflare reports "XX"/"T1" for unknown / Tor; treat those as no country.
        if (loc is "XX" or "T1")
            loc = null;

        return ip is null
            ? Failed("cloudflare", "No ip in trace")
            : new GeoSample("cloudflare", ip, loc, null, null, null, null, null, null);
    }

    public static GeoSample ParseIpApi(string body)
    {
        using var doc = JsonDocument.Parse(body);
        var r = doc.RootElement;
        if (Str(r, "status") != "success")
            return Failed("ip-api", Str(r, "message") ?? "status != success");

        return new GeoSample("ip-api", Str(r, "query"), Str(r, "countryCode"), Str(r, "country"),
            Str(r, "city"), Str(r, "regionName"), Str(r, "timezone"), Str(r, "isp"), null);
    }

    public static GeoSample ParseIpWhoIs(string body)
    {
        using var doc = JsonDocument.Parse(body);
        var r = doc.RootElement;
        if (r.TryGetProperty("success", out var s) && s.ValueKind == JsonValueKind.False)
            return Failed("ipwho.is", Str(r, "message") ?? "success=false");

        string? tz = null, isp = null;
        if (r.TryGetProperty("timezone", out var t) && t.ValueKind == JsonValueKind.Object)
            tz = Str(t, "id");
        if (r.TryGetProperty("connection", out var c) && c.ValueKind == JsonValueKind.Object)
            isp = Str(c, "isp") ?? Str(c, "org");

        return new GeoSample("ipwho.is", Str(r, "ip"), Str(r, "country_code"), Str(r, "country"),
            Str(r, "city"), Str(r, "region"), tz, isp, null);
    }

    public static GeoSample ParseIpInfo(string body)
    {
        using var doc = JsonDocument.Parse(body);
        var r = doc.RootElement;
        if (r.TryGetProperty("error", out _))
            return Failed("ipinfo", "error response");

        // ipinfo's "country" is the ISO code; it has no country name field.
        return new GeoSample("ipinfo", Str(r, "ip"), Str(r, "country"), null,
            Str(r, "city"), Str(r, "region"), Str(r, "timezone"), Str(r, "org"), null);
    }

    public static GeoSample ParseIpApiCo(string body)
    {
        using var doc = JsonDocument.Parse(body);
        var r = doc.RootElement;
        if (r.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.True)
            return Failed("ipapi.co", Str(r, "reason") ?? "error response");

        return new GeoSample("ipapi.co", Str(r, "ip"), Str(r, "country_code"), Str(r, "country_name"),
            Str(r, "city"), Str(r, "region"), Str(r, "timezone"), Str(r, "org"), null);
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s
            ? s
            : null;
}
