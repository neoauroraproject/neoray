using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Neoray.Engine.Services;

public enum EngineComponent { SingBox, Xray, Geo }

/// <summary>A release of one component, as GitHub describes it.</summary>
public sealed record ComponentRelease(string Tag, string? Notes, bool IsPrerelease, IReadOnlyList<ComponentFile> Files);

public sealed record ComponentFile(string Name, string Url, long Size, string? Sha256);

/// <summary>
/// Updates sing-box, Xray and the geo lists one by one: which version is installed, whether GitHub has
/// a newer one, and replacing it. A new core has to start and say its version before it takes the old
/// one's place, and the old files are kept so <see cref="Restore"/> can bring them back.
/// </summary>
public sealed class ComponentUpdateService(PathsService paths)
{
    private const string OldSuffix = ".old";

    private string GeoVersionFile => Path.Combine(paths.Geo, "version.txt");

    private static string Repo(EngineComponent c, string? geoSource) => c switch
    {
        EngineComponent.SingBox => "SagerNet/sing-box",
        EngineComponent.Xray => "XTLS/Xray-core",
        _ => AssetDownloader.ResolveGeoRepo(geoSource),
    };

    private string ExeOf(EngineComponent c) => c == EngineComponent.SingBox ? paths.SingBoxExe : paths.XrayExe;

    /// <summary>"1.14.10" for a core, the release tag (or the file's date) for geo; null when it isn't installed.</summary>
    public async Task<string?> InstalledVersionAsync(EngineComponent c, string? geoSource = null, CancellationToken ct = default)
    {
        if (c != EngineComponent.Geo)
            return File.Exists(ExeOf(c)) ? await AskVersionAsync(ExeOf(c), ct).ConfigureAwait(false) : null;

        if (!File.Exists(paths.GeoIpDat) || !File.Exists(paths.GeoSiteDat))
            return null;
        if (File.Exists(GeoVersionFile))
        {
            var parts = (await File.ReadAllTextAsync(GeoVersionFile, ct).ConfigureAwait(false)).Trim().Split('@', 2);
            if (parts.Length == 2)
                return parts[1];
        }
        return File.GetLastWriteTimeUtc(paths.GeoSiteDat).ToString("yyyyMMddHHmm", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The newest release of the channel, or null when the installed one is as new.</summary>
    public async Task<ComponentRelease?> CheckAsync(EngineComponent c, string? channel, string? geoSource = null, IWebProxy? proxy = null, CancellationToken ct = default)
    {
        var beta = c != EngineComponent.Geo && IsBeta(channel);
        var repo = Repo(c, geoSource);
        using var http = AppUpdateService.CreateClient(proxy, json: true, TimeSpan.FromSeconds(30));
        var json = await http.GetStringAsync($"https://api.github.com/repos/{repo}/releases" + (beta ? "?per_page=30" : "/latest"), ct).ConfigureAwait(false);
        var release = Newest(json, c);
        if (release is null)
            return null;

        var installed = await InstalledVersionAsync(c, geoSource, ct).ConfigureAwait(false);
        if (installed is null)
            return release;
        if (c == EngineComponent.Geo)
        {
            // Lists of another source are not older or newer, they are different.
            var from = File.Exists(GeoVersionFile) ? File.ReadAllText(GeoVersionFile).Split('@')[0].Trim() : repo;
            if (!from.Equals(repo, StringComparison.OrdinalIgnoreCase))
                return release;
        }
        return CompareVersions(release.Tag, installed) > 0 ? release : null;
    }

    public static bool IsBeta(string? channel) =>
        !string.IsNullOrEmpty(channel) && !channel.Equals("stable", StringComparison.OrdinalIgnoreCase);

    /// <summary>The highest version among the releases (one object or a list) that has the files this PC needs.</summary>
    internal static ComponentRelease? Newest(string json, EngineComponent c)
    {
        using var doc = JsonDocument.Parse(json);
        var all = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray().ToList() : [doc.RootElement];
        ComponentRelease? best = null;
        foreach (var r in all)
        {
            if (r.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True)
                continue;
            if (Text(r, "tag_name") is not { Length: > 0 } tag)
                continue;
            var assets = new List<ComponentFile>();
            if (r.TryGetProperty("assets", out var list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (var a in list.EnumerateArray())
                {
                    if (Text(a, "name") is not { } name || Text(a, "browser_download_url") is not { } url)
                        continue;
                    var digest = Text(a, "digest");
                    assets.Add(new ComponentFile(name, url,
                        a.TryGetProperty("size", out var s) && s.TryGetInt64(out var n) ? n : 0,
                        digest?.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) == true ? digest[7..].ToLowerInvariant() : null));
                }
            }
            var files = PickFiles(assets, c);
            if (files.Count == 0)
                continue;
            if (best is null || CompareVersions(tag, best.Tag) > 0)
                best = new ComponentRelease(tag, Text(r, "body"), r.TryGetProperty("prerelease", out var p) && p.ValueKind == JsonValueKind.True, files);
        }
        return best;

        static string? Text(JsonElement e, string name) =>
            e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }

    private static IReadOnlyList<ComponentFile> PickFiles(List<ComponentFile> assets, EngineComponent c)
    {
        if (c == EngineComponent.Geo)
        {
            var ip = assets.FirstOrDefault(a => a.Name.Equals("geoip.dat", StringComparison.OrdinalIgnoreCase));
            var site = assets.FirstOrDefault(a => a.Name.Equals("geosite.dat", StringComparison.OrdinalIgnoreCase));
            return ip is null || site is null ? [] : [ip, site];
        }
        var pattern = c == EngineComponent.SingBox ? @"^sing-box-.+-windows-amd64\.zip$" : @"^Xray-windows-64\.zip$";
        var zip = assets.FirstOrDefault(a => Regex.IsMatch(a.Name, pattern, RegexOptions.IgnoreCase));
        return zip is null ? [] : [zip];
    }

    /// <summary>
    /// Downloads the release, checks it and puts it in place. A running core keeps running on the old
    /// files (Windows lets them be renamed), so reconnect afterwards to use the new one.
    /// </summary>
    public async Task InstallAsync(EngineComponent c, ComponentRelease release, string? geoSource = null,
        IProgress<AssetDownloadProgress>? progress = null, IWebProxy? proxy = null, CancellationToken ct = default)
    {
        paths.EnsureDirectories();
        var work = Path.Combine(paths.Staging, "update-" + c.ToString().ToLowerInvariant());
        if (Directory.Exists(work))
            Directory.Delete(work, recursive: true);
        Directory.CreateDirectory(work);
        try
        {
            using var http = AppUpdateService.CreateClient(proxy, json: false, TimeSpan.FromMinutes(15));
            long total = release.Files.Sum(f => f.Size), before = 0;
            foreach (var f in release.Files)
            {
                var done = before;
                var part = new Relay(p => progress?.Report(new AssetDownloadProgress(f.Name, done + p.BytesReceived, total > 0 ? total : p.TotalBytes)));
                var path = Path.Combine(work, Path.GetFileName(f.Name));
                await AppUpdateService.DownloadAsync(http, f.Url, path, part, ct).ConfigureAwait(false);
                if (f.Sha256 is not null && await AppUpdateService.Sha256Async(path, ct).ConfigureAwait(false) != f.Sha256)
                    throw new InvalidDataException("The downloaded file does not match the release checksum.");
                before += f.Size;
            }

            if (c == EngineComponent.Geo)
            {
                Replace([(Path.Combine(work, "geoip.dat"), paths.GeoIpDat), (Path.Combine(work, "geosite.dat"), paths.GeoSiteDat)]);
                // Xray looks for the lists next to itself.
                File.Copy(paths.GeoIpDat, Path.Combine(paths.Bin, "geoip.dat"), overwrite: true);
                File.Copy(paths.GeoSiteDat, Path.Combine(paths.Bin, "geosite.dat"), overwrite: true);
                await File.WriteAllTextAsync(GeoVersionFile, $"{Repo(c, geoSource)}@{release.Tag}", ct).ConfigureAwait(false);
                return;
            }

            var exeName = Path.GetFileName(ExeOf(c));
            var fresh = Path.Combine(work, "new");
            Directory.CreateDirectory(fresh);
            using (var zip = ZipFile.OpenRead(Path.Combine(work, Path.GetFileName(release.Files[0].Name))))
            {
                foreach (var e in zip.Entries.Where(e => e.Name.Equals(exeName, StringComparison.OrdinalIgnoreCase)
                                                         || e.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)))
                    e.ExtractToFile(Path.Combine(fresh, e.Name), overwrite: true);
            }
            var newExe = Path.Combine(fresh, exeName);
            if (!File.Exists(newExe) || await AskVersionAsync(newExe, ct).ConfigureAwait(false) is null)
                throw new InvalidDataException("The new version doesn't start on this PC. The old one stays.");

            Replace(Directory.GetFiles(fresh).Select(f => (f, Path.Combine(paths.Bin, Path.GetFileName(f)))).ToList());
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); } catch { /* staging is cleaned next time */ }
        }
    }

    /// <summary>Puts the files of before the last update back. False when there are none.</summary>
    public bool Restore(EngineComponent c)
    {
        var exe = ExeOf(c);
        if (c == EngineComponent.Geo || !File.Exists(exe + OldSuffix))
            return false;
        foreach (var old in Directory.GetFiles(paths.Bin, "*" + OldSuffix))
        {
            var target = old[..^OldSuffix.Length];
            // The other core keeps its own backup.
            if (target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !target.Equals(exe, StringComparison.OrdinalIgnoreCase))
                continue;
            File.Move(old, target, overwrite: true);
        }
        return true;
    }

    /// <summary>All or nothing: when one file can't be replaced, the ones already done go back.</summary>
    private static void Replace(IReadOnlyList<(string From, string To)> files)
    {
        var done = new List<string>();
        try
        {
            foreach (var (from, to) in files)
            {
                if (File.Exists(to))
                    File.Move(to, FreeBackupName(to));
                done.Add(to);
                File.Move(from, to);
            }
        }
        catch
        {
            foreach (var to in done.Where(t => File.Exists(t + OldSuffix)))
                File.Move(to + OldSuffix, to, overwrite: true);
            throw;
        }
    }

    /// <summary>The backup of the update before may still be running; it is moved out of the way.</summary>
    private static string FreeBackupName(string file)
    {
        var old = file + OldSuffix;
        if (File.Exists(old))
        {
            try { File.Delete(old); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                File.Move(old, Path.Combine(Path.GetTempPath(), Path.GetFileName(file) + "." + Guid.NewGuid().ToString("N")));
            }
        }
        return old;
    }

    private static async Task<string?> AskVersionAsync(string exe, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(12));
        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe, "version")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                WorkingDirectory = Path.GetDirectoryName(exe)!,
            });
            if (p is null)
                return null;
            try
            {
                var text = await p.StandardOutput.ReadToEndAsync(limit.Token).ConfigureAwait(false);
                await p.WaitForExitAsync(limit.Token).ConfigureAwait(false);
                return ParseVersion(text);
            }
            catch (OperationCanceledException)
            {
                try { p.Kill(entireProcessTree: true); } catch { /* already gone */ }
                ct.ThrowIfCancellationRequested();
                return null;
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return null; // damaged or blocked file
        }
    }

    /// <summary>"sing-box version 1.14.10 …" or "Xray 26.11.9 (…" → the number.</summary>
    internal static string? ParseVersion(string output)
    {
        var m = Regex.Match(output, @"^(?:sing-box version|Xray)\s+v?(\d+(?:\.\d+)+(?:-[0-9A-Za-z.\-]+)?)", RegexOptions.Multiline);
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>Orders "v1.15.0-beta.2" &lt; "1.15.0-rc.1" &lt; "1.15.0"; long number tags (dates) by value.</summary>
    internal static int CompareVersions(string a, string b)
    {
        var (mainA, preA) = Split(a);
        var (mainB, preB) = Split(b);
        for (var i = 0; i < Math.Max(mainA.Length, mainB.Length); i++)
        {
            var c = (i < mainA.Length ? mainA[i] : 0).CompareTo(i < mainB.Length ? mainB[i] : 0);
            if (c != 0)
                return c;
        }
        if (preA.Length == 0 || preB.Length == 0)
            return preB.Length.CompareTo(preA.Length) is var r && r > 0 ? 1 : r < 0 ? -1 : 0;
        for (var i = 0; i < Math.Max(preA.Length, preB.Length); i++)
        {
            if (i >= preA.Length) return -1;
            if (i >= preB.Length) return 1;
            var c = long.TryParse(preA[i], out var x) && long.TryParse(preB[i], out var y)
                ? x.CompareTo(y)
                : string.CompareOrdinal(preA[i], preB[i]);
            if (c != 0)
                return Math.Sign(c);
        }
        return 0;

        static (long[] Main, string[] Pre) Split(string v)
        {
            var parts = v.Trim().TrimStart('v', 'V').Split('-', 2);
            return (parts[0].Split('.').Select(n => long.TryParse(n, out var x) ? x : 0).ToArray(),
                parts.Length > 1 ? parts[1].Split('.', '-') : []);
        }
    }

    /// <summary>Progress without a jump through the thread pool, so the reports keep their order.</summary>
    private sealed class Relay(Action<AssetDownloadProgress> report) : IProgress<AssetDownloadProgress>
    {
        public void Report(AssetDownloadProgress value) => report(value);
    }
}
