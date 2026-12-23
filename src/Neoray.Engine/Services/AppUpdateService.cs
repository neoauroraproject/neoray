using System.Diagnostics;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using System.Text.Json.Serialization;

namespace Neoray.Engine.Services;

/// <summary>
/// Checks GitHub Releases for app updates and launches Neoray.Updater.exe.
/// </summary>
public sealed class AppUpdateService : IDisposable
{
    private readonly PathsService _paths;
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    public AppUpdateService(PathsService paths, HttpClient? httpClient = null)
    {
        _paths = paths;
        if (httpClient is null)
        {
            _http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("Neoray/0.1");
            _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            _ownsHttp = true;
        }
        else
        {
            _http = httpClient;
        }
    }

    /// <summary>
    /// Queries the latest release for the configured repo.
    /// </summary>
    public async Task<AppUpdateInfo?> CheckAsync(
        string repo = "neoauroraproject/neoray",
        string? channel = "stable",
        CancellationToken cancellationToken = default,
        System.Net.IWebProxy? proxy = null)
    {
        // "latest" never is a pre-release, so the beta channel looks through the list.
        var beta = ComponentUpdateService.IsBeta(channel);
        var url = $"https://api.github.com/repos/{repo}/releases" + (beta ? "?per_page=20" : "/latest");
        using var viaProxy = proxy is null ? null : CreateClient(proxy, json: true, TimeSpan.FromSeconds(30));
        using var response = await (viaProxy ?? _http).GetAsync(url, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            return null;

        response.EnsureSuccessStatusCode();
        var release = beta
            ? (await response.Content.ReadFromJsonAsync<List<GithubRelease>>(cancellationToken: cancellationToken).ConfigureAwait(false))?
                .Where(r => !r.Draft && r.TagName is not null && r.Assets?.Any(a => IsInstaller(a.Name)) == true)
                .Aggregate((GithubRelease?)null, (best, r) =>
                    best is null || ComponentUpdateService.CompareVersions(r.TagName!, best.TagName!) > 0 ? r : best)
            : await response.Content.ReadFromJsonAsync<GithubRelease>(cancellationToken: cancellationToken).ConfigureAwait(false);
        if (release is null)
            return null;

        if (!string.IsNullOrEmpty(channel)
            && channel.Equals("stable", StringComparison.OrdinalIgnoreCase)
            && release.Prerelease)
        {
            return null;
        }

        var asset = SelectAsset(release.Assets);
        var checksum = asset?.Name is null
            ? null
            : release.Assets?.FirstOrDefault(a => string.Equals(a.Name, asset.Name + ".sha256", StringComparison.OrdinalIgnoreCase));
        return new AppUpdateInfo(
            release.TagName ?? release.Name ?? "unknown",
            release.HtmlUrl,
            asset?.BrowserDownloadUrl,
            asset?.Name,
            release.Prerelease,
            checksum?.BrowserDownloadUrl,
            release.Body);
    }

    /// <summary>True for the NSIS setup asset (Neoray-Setup-1.2.3.exe).</summary>
    public static bool IsInstaller(string? assetName) =>
        assetName is not null
        && assetName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
        && assetName.Contains("setup", StringComparison.OrdinalIgnoreCase);

    /// <summary>True when a release tag such as "v1.2.3" is newer than <paramref name="current"/>.</summary>
    public static bool IsNewer(string? tag, Version current)
    {
        if (string.IsNullOrWhiteSpace(tag)) return false;
        var text = tag.Trim().TrimStart('v', 'V');
        var dash = text.IndexOf('-');
        if (dash >= 0) text = text[..dash];
        if (!Version.TryParse(text, out var remote)) return false;
        static Version Norm(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));
        return Norm(remote) > Norm(current);
    }

    /// <summary>
    /// Downloads a setup asset to staging and returns its path. When the release has a
    /// .sha256 next to it the file is verified, and an already-downloaded match is reused.
    /// </summary>
    public async Task<string> DownloadInstallerAsync(
        string url,
        IProgress<AssetDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default,
        string? checksumUrl = null,
        System.Net.IWebProxy? proxy = null)
    {
        _paths.EnsureDirectories();
        var name = Path.GetFileName(new Uri(url).LocalPath);
        if (!IsInstaller(name)) name = "Neoray-Setup.exe";
        var path = Path.Combine(_paths.Staging, name);

        using var http = CreateClient(proxy, json: false, TimeSpan.FromMinutes(10));
        string? expected = null;
        if (!string.IsNullOrEmpty(checksumUrl))
        {
            var text = await http.GetStringAsync(checksumUrl, cancellationToken).ConfigureAwait(false);
            expected = ParseSha256(text);
        }

        if (expected is not null && File.Exists(path) && await Sha256Async(path, cancellationToken).ConfigureAwait(false) == expected)
            return path;

        var tmp = path + ".part";
        await DownloadAsync(http, url, tmp, progress, cancellationToken).ConfigureAwait(false);
        if (expected is not null && await Sha256Async(tmp, cancellationToken).ConfigureAwait(false) != expected)
        {
            File.Delete(tmp);
            throw new InvalidDataException("The downloaded installer does not match the release checksum.");
        }
        File.Move(tmp, path, overwrite: true);
        return path;
    }

    /// <summary>First 64-hex-digit token of a .sha256 file ("hash  file" or just the hash).</summary>
    public static string? ParseSha256(string? text)
    {
        foreach (var token in (text ?? string.Empty).Split((char[])[' ', '\t', '\r', '\n', '*'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (token.Length == 64 && token.All(Uri.IsHexDigit))
                return token.ToLowerInvariant();
        }
        return null;
    }

    internal static async Task<string> Sha256Async(string path, CancellationToken ct)
    {
        await using var fs = File.OpenRead(path);
        var hash = await System.Security.Cryptography.SHA256.HashDataAsync(fs, ct).ConfigureAwait(false);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    internal static HttpClient CreateClient(System.Net.IWebProxy? proxy, bool json, TimeSpan timeout)
    {
        var handler = new HttpClientHandler { Proxy = proxy, UseProxy = proxy is not null };
        var http = new HttpClient(handler, disposeHandler: true) { Timeout = timeout };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Neoray");
        if (json)
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return http;
    }

    /// <summary>
    /// Downloads the update package to staging and launches Neoray.Updater.exe.
    /// </summary>
    /// <param name="packageUrl">Direct asset URL.</param>
    /// <param name="currentExePath">Path of the running Neoray.App executable to replace.</param>
    /// <param name="updaterArgsExtra">Optional extra args forwarded to the updater.</param>
    public async Task LaunchUpdaterAsync(
        string packageUrl,
        string currentExePath,
        string? updaterArgsExtra = null,
        IProgress<AssetDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        _paths.EnsureDirectories();
        var fileName = Path.GetFileName(new Uri(packageUrl).LocalPath);
        if (string.IsNullOrWhiteSpace(fileName))
            fileName = "neoray-update.zip";

        var packagePath = Path.Combine(_paths.Staging, fileName);
        await DownloadAsync(packageUrl, packagePath, progress, cancellationToken).ConfigureAwait(false);

        var updater = _paths.UpdaterExe;
        if (!File.Exists(updater))
        {
            // Fall back to updater beside current exe.
            var sibling = Path.Combine(Path.GetDirectoryName(currentExePath) ?? _paths.Root, "Neoray.Updater.exe");
            if (File.Exists(sibling))
                updater = sibling;
            else
                throw new FileNotFoundException("Neoray.Updater.exe not found.", updater);
        }

        var args = $"--package \"{packagePath}\" --target \"{currentExePath}\" --wait-pid {Environment.ProcessId}";
        if (!string.IsNullOrWhiteSpace(updaterArgsExtra))
            args += " " + updaterArgsExtra;

        var psi = new ProcessStartInfo
        {
            FileName = updater,
            Arguments = args,
            UseShellExecute = true,
        };
        Process.Start(psi);
    }

    private Task DownloadAsync(
        string url,
        string destination,
        IProgress<AssetDownloadProgress>? progress,
        CancellationToken cancellationToken) => DownloadAsync(_http, url, destination, progress, cancellationToken);

    internal static async Task DownloadAsync(
        HttpClient http,
        string url,
        string destination,
        IProgress<AssetDownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength;
        await using var remote = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var local = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
        var buffer = new byte[81920];
        long readTotal = 0;
        int read;
        while ((read = await remote.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false)) > 0)
        {
            await local.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            readTotal += read;
            progress?.Report(new AssetDownloadProgress("app-update", readTotal, total));
        }
    }

    private static GithubAsset? SelectAsset(List<GithubAsset>? assets)
    {
        if (assets is null || assets.Count == 0)
            return null;

        var rid = RuntimeInformation.RuntimeIdentifier; // e.g. win-x64
        var candidates = assets.Where(a => a.Name is not null).ToList();

        GithubAsset? Match(params string[] needles) =>
            candidates.FirstOrDefault(a => needles.All(n => a.Name!.Contains(n, StringComparison.OrdinalIgnoreCase)));

        return candidates.FirstOrDefault(a => IsInstaller(a.Name))
               ?? Match("win", "x64")
               ?? Match("windows", "x64")
               ?? Match("win-x64")
               ?? Match("windows-amd64")
               ?? candidates.FirstOrDefault(a => a.Name!.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
               ?? candidates.FirstOrDefault(a => a.Name!.EndsWith(".msix", StringComparison.OrdinalIgnoreCase))
               ?? candidates.FirstOrDefault();
    }

    public void Dispose()
    {
        if (_ownsHttp)
            _http.Dispose();
    }

    private sealed class GithubRelease
    {
        [JsonPropertyName("tag_name")]
        public string? TagName { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("html_url")]
        public string? HtmlUrl { get; set; }

        [JsonPropertyName("draft")]
        public bool Draft { get; set; }

        [JsonPropertyName("prerelease")]
        public bool Prerelease { get; set; }

        [JsonPropertyName("body")]
        public string? Body { get; set; }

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

public sealed record AppUpdateInfo(
    string Version,
    string? ReleaseUrl,
    string? AssetUrl,
    string? AssetName,
    bool IsPrerelease,
    string? ChecksumUrl = null,
    string? Notes = null);
