using System.Net;

namespace Neoray.Engine.Services;

/// <summary>
/// A country whose traffic can bypass the tunnel. sing-box reads compiled rule sets (.srs)
/// published on GitHub; Xray reads the same countries from geoip.dat / geosite.dat.
/// </summary>
public sealed record GeoRegion(string Code, string Name, string GeoIpUrl, string? GeoSiteUrl, string? XrayGeoSite);

/// <summary>
/// Downloads and locates the per-country sing-box rule sets used by "direct countries" routing.
/// A missing file never blocks a connection: the builder simply leaves that rule set out.
/// </summary>
public sealed class GeoRuleService
{
    private const string SagerIp = "https://raw.githubusercontent.com/SagerNet/sing-geoip/rule-set";
    private const string SagerSite = "https://raw.githubusercontent.com/SagerNet/sing-geosite/rule-set";
    private const string IranRules = "https://raw.githubusercontent.com/Chocolate4U/Iran-sing-box-rules/rule-set";

    /// <summary>Rule sets older than this are refreshed in the background.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(7);

    public static IReadOnlyList<GeoRegion> Regions { get; } =
    [
        new("ir", "Iran", $"{IranRules}/geoip-ir.srs", $"{IranRules}/geosite-ir.srs", "category-ir"),
        new("ru", "Russia", $"{SagerIp}/geoip-ru.srs", $"{SagerSite}/geosite-category-ru.srs", "category-ru"),
        new("cn", "China", $"{SagerIp}/geoip-cn.srs", $"{SagerSite}/geosite-cn.srs", "cn"),
        new("tr", "Türkiye", $"{SagerIp}/geoip-tr.srs", null, null),
    ];

    private readonly PathsService _paths;

    public GeoRuleService(PathsService paths) => _paths = paths;

    public static GeoRegion? Find(string? code) =>
        Regions.FirstOrDefault(r => string.Equals(r.Code, code?.Trim(), StringComparison.OrdinalIgnoreCase));

    public static string IpFile(string dir, string code) => Path.Combine(dir, $"geoip-{code}.srs");

    public static string SiteFile(string dir, string code) => Path.Combine(dir, $"geosite-{code}.srs");

    /// <summary>Files (path, url) the given countries need.</summary>
    public IEnumerable<(string Path, string Url)> FilesFor(IEnumerable<string>? codes)
    {
        foreach (var region in (codes ?? []).Select(Find).OfType<GeoRegion>().Distinct())
        {
            yield return (IpFile(_paths.Geo, region.Code), region.GeoIpUrl);
            if (region.GeoSiteUrl is not null)
                yield return (SiteFile(_paths.Geo, region.Code), region.GeoSiteUrl);
        }
    }

    public bool HasMissing(IEnumerable<string>? codes) => FilesFor(codes).Any(f => !File.Exists(f.Path));

    /// <summary>
    /// Fetches missing rule sets (and stale ones when <paramref name="refreshStale"/>), optionally
    /// through the local proxy. Returns how many files were written. Failures are swallowed per file.
    /// </summary>
    public async Task<int> EnsureAsync(
        IEnumerable<string>? codes,
        IWebProxy? proxy = null,
        bool refreshStale = false,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        var todo = FilesFor(codes)
            .Where(f => !File.Exists(f.Path)
                        || (refreshStale && DateTime.UtcNow - File.GetLastWriteTimeUtc(f.Path) > MaxAge))
            .ToList();
        if (todo.Count == 0)
            return 0;

        Directory.CreateDirectory(_paths.Geo);
        using var handler = new HttpClientHandler { Proxy = proxy, UseProxy = proxy is not null };
        using var http = new HttpClient(handler) { Timeout = timeout ?? TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Neoray");

        var written = 0;
        foreach (var (path, url) in todo)
        {
            try
            {
                var bytes = await http.GetByteArrayAsync(url, cancellationToken).ConfigureAwait(false);
                if (!LooksLikeRuleSet(bytes))
                    continue;
                var tmp = path + ".tmp";
                await File.WriteAllBytesAsync(tmp, bytes, cancellationToken).ConfigureAwait(false);
                File.Move(tmp, path, overwrite: true);
                written++;
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                // Offline, filtered or rate-limited: keep whatever we had and try again next time.
            }
        }

        return written;
    }

    /// <summary>sing-box binary rule sets start with the magic "SRS".</summary>
    public static bool LooksLikeRuleSet(ReadOnlySpan<byte> bytes) =>
        bytes.Length > 8 && bytes[0] == (byte)'S' && bytes[1] == (byte)'R' && bytes[2] == (byte)'S';
}
