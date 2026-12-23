using System.IO.Compression;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Neoray.Engine.Services;

/// <summary>
/// Downloads sing-box, Xray, and geo data assets into AppData bin/geo folders.
/// </summary>
public sealed class AssetDownloader : IDisposable
{
    private readonly PathsService _paths;
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    public AssetDownloader(PathsService paths, HttpClient? httpClient = null)
    {
        _paths = paths;
        if (httpClient is null)
        {
            _http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("Neoray/0.1");
            _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            _ownsHttp = true;
        }
        else
        {
            _http = httpClient;
        }
    }

    public async Task DownloadSingBoxAsync(
        IProgress<AssetDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        _paths.EnsureDirectories();
        var assetUrl = await ResolveGithubAssetAsync(
            "SagerNet/sing-box",
            name => IsWindowsAmd64Zip(name) && name.Contains("sing-box", StringComparison.OrdinalIgnoreCase),
            cancellationToken).ConfigureAwait(false);

        var zipPath = Path.Combine(_paths.Staging, "sing-box.zip");
        await DownloadFileAsync(assetUrl, zipPath, progress, "sing-box", cancellationToken).ConfigureAwait(false);
        ExtractExeFromZip(zipPath, _paths.Bin, "sing-box.exe");
        // WinTun driver DLL is required for TUN mode on Windows.
        ExtractNamedFromZip(zipPath, _paths.Bin, "wintun.dll");
        ExtractCompanionDlls(zipPath, _paths.Bin);
        TryDelete(zipPath);

        if (!File.Exists(Path.Combine(_paths.Bin, "wintun.dll")))
            await DownloadWintunAsync(progress, cancellationToken).ConfigureAwait(false);
    }

    public async Task DownloadXrayAsync(
        IProgress<AssetDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        _paths.EnsureDirectories();
        var assetUrl = await ResolveGithubAssetAsync(
            "XTLS/Xray-core",
            name => IsWindowsAmd64Zip(name) && name.Contains("Xray", StringComparison.OrdinalIgnoreCase),
            cancellationToken).ConfigureAwait(false);

        var zipPath = Path.Combine(_paths.Staging, "xray.zip");
        await DownloadFileAsync(assetUrl, zipPath, progress, "xray", cancellationToken).ConfigureAwait(false);
        ExtractExeFromZip(zipPath, _paths.Bin, "xray.exe");
        // Xray ships geo files inside the zip sometimes — leave them; we also download Loyalsoldier separately.
        TryDelete(zipPath);
    }

    /// <summary>Downloads official WinTun DLL when not present in the sing-box zip.</summary>
    public async Task DownloadWintunAsync(
        IProgress<AssetDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        _paths.EnsureDirectories();
        const string url = "https://www.wintun.net/builds/wintun-0.14.1.zip";
        var zipPath = Path.Combine(_paths.Staging, "wintun.zip");
        await DownloadFileAsync(url, zipPath, progress, "wintun", cancellationToken).ConfigureAwait(false);
        try
        {
            using var archive = ZipFile.OpenRead(zipPath);
            // Prefer amd64 DLL: wintun/bin/amd64/wintun.dll
            var entry = archive.Entries.FirstOrDefault(e =>
                            e.FullName.Replace('\\', '/').Contains("amd64/wintun.dll", StringComparison.OrdinalIgnoreCase))
                        ?? archive.Entries.FirstOrDefault(e =>
                            e.Name.Equals("wintun.dll", StringComparison.OrdinalIgnoreCase));
            if (entry is not null)
                entry.ExtractToFile(Path.Combine(_paths.Bin, "wintun.dll"), overwrite: true);
        }
        finally
        {
            TryDelete(zipPath);
        }
    }

    /// <summary>
    /// Downloads the official OpenVPN 2.6 installer (it brings the drivers openvpn.exe needs) and
    /// returns its path. The newest of the known releases is used.
    /// </summary>
    public async Task<string> DownloadOpenVpnInstallerAsync(
        IProgress<AssetDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        _paths.EnsureDirectories();
        string? url = null;
        // 2.6.20 was the newest when this was written; look a little past it, newest first.
        for (var patch = 26; patch >= 14 && url is null; patch--)
        {
            var candidate = $"https://swupdate.openvpn.org/community/releases/OpenVPN-2.6.{patch}-I001-amd64.msi";
            try
            {
                using var head = new HttpRequestMessage(HttpMethod.Head, candidate);
                using var resp = await _http.SendAsync(head, cancellationToken).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode)
                    url = candidate;
            }
            catch (HttpRequestException)
            {
                // Try the next one.
            }
        }
        if (url is null)
            throw new InvalidOperationException("Couldn't reach openvpn.org. Download OpenVPN 2.6 from openvpn.net and install it.");

        var msi = Path.Combine(_paths.Staging, Path.GetFileName(new Uri(url).AbsolutePath));
        await DownloadFileAsync(url, msi, progress, "OpenVPN", cancellationToken).ConfigureAwait(false);
        return msi;
    }

    public async Task DownloadGeoAsync(
        IProgress<AssetDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default,
        string? geoSource = null)
    {
        _paths.EnsureDirectories();
        var repo = ResolveGeoRepo(geoSource);
        var geoIp = $"https://github.com/{repo}/releases/latest/download/geoip.dat";
        var geoSite = $"https://github.com/{repo}/releases/latest/download/geosite.dat";

        await DownloadFileAsync(geoIp, _paths.GeoIpDat, progress, "geoip.dat", cancellationToken).ConfigureAwait(false);
        await DownloadFileAsync(geoSite, _paths.GeoSiteDat, progress, "geosite.dat", cancellationToken).ConfigureAwait(false);

        // No longer the version ComponentUpdateService wrote down.
        TryDelete(Path.Combine(_paths.Geo, "version.txt"));
        // Also copy into bin for Xray default lookup.
        TryCopy(_paths.GeoIpDat, Path.Combine(_paths.Bin, "geoip.dat"));
        TryCopy(_paths.GeoSiteDat, Path.Combine(_paths.Bin, "geosite.dat"));
    }

    public async Task DownloadAllAsync(
        IProgress<AssetDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default,
        string? geoSource = null)
    {
        await DownloadSingBoxAsync(progress, cancellationToken).ConfigureAwait(false);
        await DownloadXrayAsync(progress, cancellationToken).ConfigureAwait(false);
        await DownloadGeoAsync(progress, cancellationToken, geoSource).ConfigureAwait(false);
    }

    internal static string ResolveGeoRepo(string? geoSource) =>
        (geoSource ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "chocolate4u" => "Chocolate4U/Iran-v2ray-rules",
            "runetfreedom" => "runetfreedom/russia-v2ray-rules-dat",
            _ => "Loyalsoldier/v2ray-rules-dat",
        };

    /// <summary>True when every binary needed for the current mode is already on disk.</summary>
    public bool HasRequiredCores(bool requireTun)
    {
        if (!File.Exists(_paths.SingBoxExe))
            return false;

        return !requireTun || File.Exists(Path.Combine(_paths.Bin, "wintun.dll"));
    }

    public bool HasWintun() => File.Exists(Path.Combine(_paths.Bin, "wintun.dll"));

    public bool HasGeoAssets() => File.Exists(_paths.GeoIpDat) && File.Exists(_paths.GeoSiteDat);

    public bool HasXray() => File.Exists(_paths.XrayExe);

    /// <summary>The cores the installer ships (build/fetch-cores.ps1), next to Neoray.exe.</summary>
    public static string BundleDir => Path.Combine(AppContext.BaseDirectory, "cores");

    private string BundleStamp => Path.Combine(_paths.Bin, "bundle.id");

    /// <summary>
    /// Copies the cores that came with the installer into the data folder, so a new install connects
    /// without downloading anything. Runs again only when a newer installer brings a different bundle;
    /// cores downloaded later (Settings, "Download / update") are kept until then.
    /// Returns how many files were copied.
    /// </summary>
    public int InstallBundled(string? bundleDir = null)
    {
        bundleDir ??= BundleDir;
        var manifest = Path.Combine(bundleDir, "bundle.json");
        if (!File.Exists(manifest))
            return 0; // a developer build: the old first-run download still covers it

        string id;
        string? geoVersion;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(manifest));
            id = doc.RootElement.TryGetProperty("id", out var v) ? v.GetString() ?? "" : "";
            geoVersion = doc.RootElement.TryGetProperty("geo", out var g) ? g.GetString() : null;
        }
        catch (System.Text.Json.JsonException)
        {
            return 0;
        }

        _paths.EnsureDirectories();
        var sameBundle = File.Exists(BundleStamp) && File.ReadAllText(BundleStamp).Trim() == id;
        var copied = 0;
        var failed = false;
        foreach (var (sub, dest) in new[] { ("bin", _paths.Bin), ("geo", _paths.Geo) })
        {
            var from = Path.Combine(bundleDir, sub);
            if (!Directory.Exists(from))
                continue;
            foreach (var src in Directory.GetFiles(from))
            {
                var dst = Path.Combine(dest, Path.GetFileName(src));
                // Same bundle as last time: only fill in what's missing, keep updates.
                if (sameBundle && File.Exists(dst))
                    continue;
                try
                {
                    File.Copy(src, dst, overwrite: true);
                    copied++;
                }
                catch (IOException)
                {
                    failed = true; // in use (a core still running): try again next start
                }
                catch (UnauthorizedAccessException)
                {
                    failed = true;
                }
            }
        }

        // Xray looks for geo files next to itself.
        TryCopy(_paths.GeoIpDat, Path.Combine(_paths.Bin, "geoip.dat"));
        TryCopy(_paths.GeoSiteDat, Path.Combine(_paths.Bin, "geosite.dat"));

        if (!failed)
            File.WriteAllText(BundleStamp, id);
        // Which release the lists are from ("repo@tag"), for the update check.
        if (!failed && !sameBundle && geoVersion?.Contains('@') == true)
            File.WriteAllText(Path.Combine(_paths.Geo, "version.txt"), geoVersion);
        return copied;
    }

    private async Task<string> ResolveGithubAssetAsync(
        string repo,
        Func<string, bool> assetPredicate,
        CancellationToken cancellationToken)
    {
        var url = $"https://api.github.com/repos/{repo}/releases/latest";
        using var response = await _http.GetAsync(url, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var release = await response.Content.ReadFromJsonAsync<GithubRelease>(cancellationToken: cancellationToken)
                      .ConfigureAwait(false)
                      ?? throw new InvalidOperationException($"Empty GitHub release response for {repo}.");

        var asset = release.Assets?.FirstOrDefault(a => a.Name is not null && assetPredicate(a.Name))
                    ?? throw new InvalidOperationException($"No matching Windows amd64 asset found for {repo}.");

        return asset.BrowserDownloadUrl
               ?? throw new InvalidOperationException($"Asset '{asset.Name}' has no download URL.");
    }

    private async Task DownloadFileAsync(
        string url,
        string destinationPath,
        IProgress<AssetDownloadProgress>? progress,
        string label,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
        using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var total = response.Content.Headers.ContentLength;
        await using var remote = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var local = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

        var buffer = new byte[81920];
        long readTotal = 0;
        int read;
        while ((read = await remote.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false)) > 0)
        {
            await local.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            readTotal += read;
            progress?.Report(new AssetDownloadProgress(label, readTotal, total));
        }
    }

    private static void ExtractExeFromZip(string zipPath, string destinationDir, string exeName)
    {
        Directory.CreateDirectory(destinationDir);
        using var archive = ZipFile.OpenRead(zipPath);
        var entry = archive.Entries.FirstOrDefault(e =>
                        e.FullName.EndsWith(exeName, StringComparison.OrdinalIgnoreCase))
                    ?? archive.Entries.FirstOrDefault(e =>
                        e.Name.Equals(exeName, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException($"Zip does not contain {exeName}.");

        var dest = Path.Combine(destinationDir, exeName);
        entry.ExtractToFile(dest, overwrite: true);
    }

    /// <summary>Extract a named file if present (best-effort; does not throw if missing).</summary>
    private static void ExtractNamedFromZip(string zipPath, string destinationDir, string fileName)
    {
        try
        {
            Directory.CreateDirectory(destinationDir);
            using var archive = ZipFile.OpenRead(zipPath);
            var entry = archive.Entries.FirstOrDefault(e =>
                e.Name.Equals(fileName, StringComparison.OrdinalIgnoreCase));
            if (entry is null) return;
            entry.ExtractToFile(Path.Combine(destinationDir, fileName), overwrite: true);
        }
        catch
        {
            // best effort
        }
    }

    /// <summary>Extract any root-level .dll companions (e.g. wintun.dll) into bin.</summary>
    private static void ExtractCompanionDlls(string zipPath, string destinationDir)
    {
        try
        {
            Directory.CreateDirectory(destinationDir);
            using var archive = ZipFile.OpenRead(zipPath);
            foreach (var entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue;
                if (!entry.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) continue;
                entry.ExtractToFile(Path.Combine(destinationDir, entry.Name), overwrite: true);
            }
        }
        catch
        {
            // best effort
        }
    }

    private static bool IsWindowsAmd64Zip(string name)
    {
        if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            return false;

        var lower = name.ToLowerInvariant();
        // Prefer windows amd64 / x86_64 / 64
        var isWindows = lower.Contains("windows") || lower.Contains("win64") || Regex.IsMatch(lower, @"windows[-_]amd64|windows[-_]64");
        var isAmd64 = lower.Contains("amd64")
                      || lower.Contains("x86_64")
                      || lower.Contains("64")
                      || lower.Contains("win64");
        var isArm = lower.Contains("arm64") || lower.Contains("aarch64");

        if (isArm)
            return false;

        // Xray naming: Xray-windows-64.zip
        if (lower.Contains("windows") && (lower.Contains("-64") || lower.Contains("amd64") || lower.Contains("x64")))
            return true;

        return isWindows && isAmd64;
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { /* ignore */ }
    }

    private static void TryCopy(string src, string dst)
    {
        try
        {
            if (File.Exists(src))
                File.Copy(src, dst, overwrite: true);
        }
        catch
        {
            // ignore
        }
    }

    public void Dispose()
    {
        if (_ownsHttp)
            _http.Dispose();
    }

    private sealed class GithubRelease
    {
        [JsonPropertyName("assets")]
        public List<GithubAsset>? Assets { get; set; }
    }

    private sealed class GithubAsset
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("browser_download_url")]
        public string? BrowserDownloadUrl { get; set; }
    }
}

public readonly record struct AssetDownloadProgress(string Label, long BytesReceived, long? TotalBytes)
{
    public double? Percent => TotalBytes is > 0 ? BytesReceived * 100.0 / TotalBytes.Value : null;
}
