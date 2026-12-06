using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;

namespace Neoray.Engine.Services;

/// <summary>
/// Runs the official Speedtest by Ookla CLI (downloaded on demand) and streams its JSONL output.
/// Two copies of the binary are kept: <c>speedtest.exe</c> follows normal routing (through the
/// tunnel in TUN mode) and <see cref="DirectExeName"/> is matched by a sing-box process rule that
/// routes it straight out, so "without VPN" can be measured while connected.
/// The CLI has no proxy support, so in Proxy mode both copies bypass the VPN.
/// </summary>
public sealed class OoklaSpeedTestService
{
    public const string DownloadUrl = "https://install.speedtest.net/app/cli/ookla-speedtest-1.2.0-win64.zip";
    public const string EulaUrl = "https://www.speedtest.net/about/eula";
    public const string DirectExeName = "neoray-speedtest-direct.exe";
    private const string ExeName = "speedtest.exe";

    private readonly PathsService _paths;
    private readonly HttpClient _http;

    public OoklaSpeedTestService(PathsService paths, HttpClient? http = null)
    {
        _paths = paths;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
    }

    private string Folder => Path.Combine(_paths.Bin, "ookla");
    public string TunnelExePath => Path.Combine(Folder, ExeName);
    public string DirectExePath => Path.Combine(Folder, DirectExeName);

    public bool IsInstalled => File.Exists(TunnelExePath) && File.Exists(DirectExePath);

    /// <summary>Downloads and unpacks the CLI. Calling this means the user accepted Ookla's EULA.</summary>
    public async Task InstallAsync(IProgress<double>? progress = null, CancellationToken ct = default)
    {
        _paths.EnsureDirectories();
        Directory.CreateDirectory(Folder);
        var zipPath = Path.Combine(_paths.Staging, "ookla-speedtest.zip");

        using (var response = await _http.GetAsync(DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
        {
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? 0;
            await using var src = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using var dst = File.Create(zipPath);
            var buffer = new byte[81920];
            long read = 0;
            int n;
            while ((n = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                await dst.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                read += n;
                if (total > 0)
                    progress?.Report((double)read / total);
            }
        }

        using (var zip = ZipFile.OpenRead(zipPath))
        {
            var entry = zip.Entries.FirstOrDefault(e => e.Name.Equals(ExeName, StringComparison.OrdinalIgnoreCase))
                        ?? throw new InvalidDataException("The Ookla package does not contain speedtest.exe.");
            entry.ExtractToFile(TunnelExePath, overwrite: true);
        }

        File.Copy(TunnelExePath, DirectExePath, overwrite: true);
        try { File.Delete(zipPath); } catch { /* staging cleanup is best effort */ }
        progress?.Report(1);
    }

    /// <summary>
    /// Runs one full test. <paramref name="direct"/> picks the copy that bypasses the tunnel.
    /// Progress is reported for every JSONL line; the final <see cref="OoklaResult"/> is returned.
    /// </summary>
    public async Task<OoklaResult> RunAsync(bool direct, IProgress<OoklaProgress>? progress = null, CancellationToken ct = default)
    {
        if (!IsInstalled)
            throw new InvalidOperationException("Speedtest by Ookla is not installed.");

        var psi = new ProcessStartInfo(direct ? DirectExePath : TunnelExePath)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = Folder,
        };
        foreach (var arg in new[] { "--accept-license", "--accept-gdpr", "--format=jsonl", "--progress=yes", "--progress-update-interval=250" })
            psi.ArgumentList.Add(arg);

        using var proc = new Process { StartInfo = psi };
        var errors = new List<string>();
        proc.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data))
                lock (errors) errors.Add(ParseLogMessage(e.Data) ?? e.Data);
        };
        proc.Start();
        proc.BeginErrorReadLine();

        using var reg = ct.Register(() => { try { if (!proc.HasExited) proc.Kill(true); } catch { } });
        var result = new OoklaResult();

        while (await proc.StandardOutput.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line) || line[0] != '{')
                continue;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                var type = root.TryGetProperty("type", out var t) ? t.GetString() : null;
                switch (type)
                {
                    case "testStart":
                        ReadServer(root, result);
                        progress?.Report(new OoklaProgress(OoklaPhase.Connecting, 0, 0, result));
                        break;
                    case "ping":
                        if (root.TryGetProperty("ping", out var p))
                        {
                            result.PingMs = Num(p, "latency");
                            result.JitterMs = Num(p, "jitter");
                            progress?.Report(new OoklaProgress(OoklaPhase.Ping, Num(p, "progress"), result.PingMs, result));
                        }
                        break;
                    case "download":
                        if (root.TryGetProperty("download", out var d))
                        {
                            result.DownloadMbps = Mbps(d);
                            progress?.Report(new OoklaProgress(OoklaPhase.Download, Num(d, "progress"), result.DownloadMbps, result));
                        }
                        break;
                    case "upload":
                        if (root.TryGetProperty("upload", out var u))
                        {
                            result.UploadMbps = Mbps(u);
                            progress?.Report(new OoklaProgress(OoklaPhase.Upload, Num(u, "progress"), result.UploadMbps, result));
                        }
                        break;
                    case "result":
                        ReadServer(root, result);
                        if (root.TryGetProperty("ping", out var rp)) { result.PingMs = Num(rp, "latency"); result.JitterMs = Num(rp, "jitter"); }
                        if (root.TryGetProperty("download", out var rd)) result.DownloadMbps = Mbps(rd);
                        if (root.TryGetProperty("upload", out var ru)) result.UploadMbps = Mbps(ru);
                        if (root.TryGetProperty("packetLoss", out var pl) && pl.ValueKind == JsonValueKind.Number) result.PacketLoss = pl.GetDouble();
                        if (root.TryGetProperty("result", out var rr) && rr.TryGetProperty("url", out var url)) result.ResultUrl = url.GetString();
                        result.Completed = true;
                        progress?.Report(new OoklaProgress(OoklaPhase.Done, 1, result.DownloadMbps, result));
                        break;
                    case "log":
                        if (root.TryGetProperty("level", out var lvl) && lvl.GetString() == "error" && root.TryGetProperty("message", out var msg))
                            lock (errors) errors.Add(msg.GetString() ?? "");
                        break;
                }
            }
            catch (JsonException)
            {
                // Ignore non-JSON chatter (license banners on some builds).
            }
        }

        await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();

        if (!result.Completed)
        {
            string detail;
            lock (errors) detail = errors.LastOrDefault(e => !string.IsNullOrWhiteSpace(e)) ?? $"exit code {proc.ExitCode}";
            throw new InvalidOperationException($"Speedtest failed: {detail}");
        }
        return result;
    }

    private static void ReadServer(JsonElement root, OoklaResult r)
    {
        if (root.TryGetProperty("isp", out var isp)) r.Isp = isp.GetString() ?? r.Isp;
        if (root.TryGetProperty("interface", out var itf) && itf.TryGetProperty("externalIp", out var ip)) r.ExternalIp = ip.GetString() ?? r.ExternalIp;
        if (root.TryGetProperty("server", out var s))
        {
            if (s.TryGetProperty("name", out var n)) r.ServerName = n.GetString() ?? r.ServerName;
            if (s.TryGetProperty("location", out var l)) r.ServerLocation = l.GetString() ?? r.ServerLocation;
            if (s.TryGetProperty("country", out var c)) r.ServerCountry = c.GetString() ?? r.ServerCountry;
        }
    }

    private static double Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;

    /// <summary>Ookla reports bandwidth in bytes per second.</summary>
    private static double Mbps(JsonElement e) => Num(e, "bandwidth") * 8 / 1_000_000d;

    private static string? ParseLogMessage(string line)
    {
        if (!line.StartsWith('{'))
            return null;
        try
        {
            using var doc = JsonDocument.Parse(line);
            return doc.RootElement.TryGetProperty("message", out var m) ? m.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

public enum OoklaPhase { Connecting, Ping, Download, Upload, Done }

public sealed record OoklaProgress(OoklaPhase Phase, double PhaseProgress, double Value, OoklaResult Snapshot);

public sealed class OoklaResult
{
    public double PingMs { get; set; }
    public double JitterMs { get; set; }
    public double DownloadMbps { get; set; }
    public double UploadMbps { get; set; }
    public double? PacketLoss { get; set; }
    public string Isp { get; set; } = "";
    public string ExternalIp { get; set; } = "";
    public string ServerName { get; set; } = "";
    public string ServerLocation { get; set; } = "";
    public string ServerCountry { get; set; } = "";
    public string? ResultUrl { get; set; }
    public bool Completed { get; set; }
}
