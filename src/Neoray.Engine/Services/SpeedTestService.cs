using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Neoray.Engine.Models;
using Neoray.Protocols.Models;
using ProtocolType = Neoray.Protocols.Models.ProtocolType;

namespace Neoray.Engine.Services;

/// <summary>
/// Latency and download speed testing helpers.
/// </summary>
public sealed class SpeedTestService
{
    private readonly PathsService _paths;

    public SpeedTestService(PathsService paths)
    {
        _paths = paths;
    }

    /// <summary>
    /// TCP connect latency to the node address/port.
    /// </summary>
    public async Task<int?> MeasureTcpLatencyAsync(
        ProxyProfile profile,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        timeout ??= TimeSpan.FromSeconds(5);

        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(timeout.Value);

            var sw = Stopwatch.StartNew();
            using var client = new TcpClient();
            await client.ConnectAsync(profile.Address, profile.Port, cts.Token).ConfigureAwait(false);
            sw.Stop();
            return (int)sw.ElapsedMilliseconds;
        }
        catch when (IsUdpOnly(profile) && !cancellationToken.IsCancellationRequested)
        {
            // Nothing listens on TCP for UDP-only servers (WireGuard, Hysteria, L2TP…): ask the host instead.
            return await IcmpLatencyAsync(profile.Address, timeout.Value).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    private static bool IsUdpOnly(ProxyProfile p) =>
        p.Type is ProtocolType.WireGuard or ProtocolType.Hysteria or ProtocolType.Hysteria2 or ProtocolType.TUIC
            or ProtocolType.L2TP or ProtocolType.IKEv2
        || p.Type == ProtocolType.OpenVPN && !string.Equals(p.Network, "tcp", StringComparison.OrdinalIgnoreCase);

    private static async Task<int?> IcmpLatencyAsync(string host, TimeSpan timeout)
    {
        try
        {
            using var ping = new System.Net.NetworkInformation.Ping();
            var reply = await ping.SendPingAsync(host, timeout).ConfigureAwait(false);
            return reply.Status == System.Net.NetworkInformation.IPStatus.Success ? (int)Math.Max(1, reply.RoundtripTime) : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// HTTP HEAD/GET latency via a direct connection to a URL (not through proxy).
    /// </summary>
    public async Task<int?> MeasureHttpLatencyAsync(
        string url,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        timeout ??= TimeSpan.FromSeconds(8);
        try
        {
            using var handler = new HttpClientHandler { AllowAutoRedirect = true };
            using var client = new HttpClient(handler) { Timeout = timeout.Value };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Neoray/0.1");

            var sw = Stopwatch.StartNew();
            using var req = new HttpRequestMessage(HttpMethod.Head, url);
            using var response = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                // Some hosts reject HEAD — fall back to GET.
                using var get = new HttpRequestMessage(HttpMethod.Get, url);
                using var getResponse = await client.SendAsync(get, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                    .ConfigureAwait(false);
                getResponse.EnsureSuccessStatusCode();
            }

            sw.Stop();
            return (int)sw.ElapsedMilliseconds;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Download throughput (bytes/sec) through the local mixed proxy at 127.0.0.1:mixedPort.
    /// </summary>
    public async Task<SpeedTestResult> MeasureDownloadThroughProxyAsync(
        string url,
        AppSettings settings,
        long maxBytes = 5 * 1024 * 1024,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var proxy = new WebProxy($"http://127.0.0.1:{settings.MixedPort}");
        using var handler = new HttpClientHandler
        {
            Proxy = proxy,
            UseProxy = true,
            AllowAutoRedirect = true,
        };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Neoray/0.1");

        var sw = Stopwatch.StartNew();
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while (total < maxBytes &&
               (read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken).ConfigureAwait(false)) > 0)
        {
            total += read;
        }

        sw.Stop();
        var seconds = Math.Max(sw.Elapsed.TotalSeconds, 0.001);
        return new SpeedTestResult(total, sw.Elapsed, total / seconds);
    }

    public async Task<int?> MeasureAndStoreAsync(
        ProfileEntity entity,
        DatabaseService db,
        CancellationToken cancellationToken = default)
    {
        var profile = ProfileMapper.ToProxyProfile(entity);
        var latency = await MeasureTcpLatencyAsync(profile, cancellationToken: cancellationToken).ConfigureAwait(false);
        await db.UpdateLatencyAsync(entity.Id, latency, cancellationToken).ConfigureAwait(false);
        return latency;
    }

    /// <summary>
    /// Per-node download speed test: spins a temporary sing-box instance for a single
    /// profile on an ephemeral port, downloads a payload through it, and returns Mbps.
    /// </summary>
    public async Task<ProfileSpeedResult> MeasureDownloadForProfileAsync(
        ProxyProfile profile,
        AppSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(settings);

        // OpenVPN and Windows VPNs need their tunnel up first: they are tested while connected.
        if (Neoray.Protocols.Parsing.VpnConfigParser.IsCarrier(profile.Type))
            return ProfileSpeedResult.Fail("Connect to this server to test its speed (OpenVPN and Windows VPNs can't be tested in the background).");

        // VLESS post-quantum encryption / XHTTP only work on Xray; sing-box would test a broken link.
        var useXray = CoreSelector.RequiresXray(profile) && !CoreSelector.RequiresSingBox(profile.Type);
        var exe = useXray ? _paths.XrayExe : _paths.SingBoxExe;
        if (!File.Exists(exe))
            return ProfileSpeedResult.Fail($"{Path.GetFileName(exe)} missing — download cores from Tools.");

        var tempPort = GetFreePort();
        var tempSettings = CloneSettings(settings, tempPort, GetFreePort());

        var json = useXray
            ? new XrayConfigBuilder().Build(profile, tempSettings, routeRules: null)
            : new SingBoxConfigBuilder().Build(profile, tempSettings, routeRules: null, includeTun: false);

        _paths.EnsureDirectories();
        var cfgPath = Path.Combine(_paths.Configs, $"speedtest-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(cfgPath, json, cancellationToken).ConfigureAwait(false);

        var psi = new ProcessStartInfo
        {
            FileName = exe,
            Arguments = $"run -c \"{cfgPath}\"",
            WorkingDirectory = _paths.Bin,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        var stderr = new System.Text.StringBuilder();
        using var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        proc.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data) && stderr.Length < 2000)
                stderr.AppendLine(e.Data);
        };

        if (!proc.Start())
            return ProfileSpeedResult.Fail("Failed to start temporary core.");
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        try
        {
            if (!await WaitForPortAsync(tempPort, TimeSpan.FromSeconds(8), cancellationToken).ConfigureAwait(false))
            {
                var reason = LastMeaningfulLine(stderr.ToString());
                return ProfileSpeedResult.Fail(reason is null
                    ? "Proxy port did not become ready (node may be unreachable)."
                    : $"Core rejected this node: {reason}");
            }

            try
            {
                var result = await MeasureDownloadThroughProxyAsync(
                    "https://speed.cloudflare.com/__down?bytes=5000000",
                    tempSettings,
                    maxBytes: 3 * 1024 * 1024,
                    cancellationToken).ConfigureAwait(false);

                return ProfileSpeedResult.Ok(result.MegabitsPerSecond);
            }
            catch (Exception ex)
            {
                var root = ConnectivityService.Unwrap(ex).Message;
                var reason = LastMeaningfulLine(stderr.ToString());
                return ProfileSpeedResult.Fail(reason is null ? $"Node unreachable: {root}" : $"Node unreachable: {reason}");
            }
        }
        finally
        {
            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { /* ignore */ }
            try { File.Delete(cfgPath); } catch { /* ignore */ }
        }
    }

    private static string? LastMeaningfulLine(string text)
    {
        var line = text
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .LastOrDefault(l => l.Contains("error", StringComparison.OrdinalIgnoreCase)
                                || l.Contains("FATAL", StringComparison.OrdinalIgnoreCase));

        if (line is null)
            return null;

        return line.Length > 220 ? line[..220] : line;
    }

    private static int GetFreePort()
    {
        using var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private static async Task<bool> WaitForPortAsync(int port, TimeSpan timeout, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                using var c = new TcpClient();
                await c.ConnectAsync(IPAddress.Loopback, port, ct).ConfigureAwait(false);
                return true;
            }
            catch { await Task.Delay(120, ct).ConfigureAwait(false); }
        }
        return false;
    }

    private static AppSettings CloneSettings(AppSettings s, int mixedPort, int httpPort) => new()
    {
        MixedPort = mixedPort,
        HttpPort = httpPort,
        // A port the OS just handed out, not httpPort + 1 (which can sit in a reserved range).
        SocksPort = GetFreePort(),
        ClashApiPort = 0,
        RemoteDns = s.RemoteDns,
        DirectDns = s.DirectDns,
        DnsStrategy = s.DnsStrategy,
        SniffingEnabled = s.SniffingEnabled,
        MuxEnabled = s.MuxEnabled,
        CorePreference = s.CorePreference,
        ConnectionMode = ConnectionMode.Proxy,
        RoutingMode = RoutingMode.Global,
        ProxyBypass = s.ProxyBypass,
        // Never inherit inbound auth or LAN exposure for a throwaway instance.
        AllowLan = false,
        InboundUser = "",
        InboundPass = "",
        FakeDns = false,
    };
}

public readonly record struct SpeedTestResult(long BytesDownloaded, TimeSpan Elapsed, double BytesPerSecond)
{
    public double MegabitsPerSecond => BytesPerSecond * 8.0 / 1_000_000.0;
}

public readonly record struct ProfileSpeedResult(bool Success, double? MegabitsPerSecond, string? Error)
{
    public static ProfileSpeedResult Ok(double mbps) => new(true, mbps, null);
    public static ProfileSpeedResult Fail(string error) => new(false, null, error);
}
