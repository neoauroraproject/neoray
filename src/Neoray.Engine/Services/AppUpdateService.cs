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
        string repo = "neo-studio/Neoray",
        string? channel = "stable",
        CancellationToken cancellationToken = default)
    {
        var url = $"https://api.github.com/repos/{repo}/releases/latest";
        using var response = await _http.GetAsync(url, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            return null;

        response.EnsureSuccessStatusCode();
        var release = await response.Content.ReadFromJsonAsync<GithubRelease>(cancellationToken: cancellationToken)
                      .ConfigureAwait(false);
        if (release is null)
            return null;

        if (!string.IsNullOrEmpty(channel)
            && channel.Equals("stable", StringComparison.OrdinalIgnoreCase)
            && release.Prerelease)
        {
            return null;
        }

        var asset = SelectAsset(release.Assets);
        return new AppUpdateInfo(
            release.TagName ?? release.Name ?? "unknown",
            release.HtmlUrl,
            asset?.BrowserDownloadUrl,
            asset?.Name,
            release.Prerelease);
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

    private async Task DownloadAsync(
        string url,
        string destination,
        IProgress<AssetDownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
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

        return Match("win", "x64")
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

        [JsonPropertyName("prerelease")]
        public bool Prerelease { get; set; }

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
    bool IsPrerelease);
