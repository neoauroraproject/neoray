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

            // The name lookup is not part of the delay.
            var addresses = IPAddress.TryParse(profile.Address, out var ip)
                ? [ip]
                : await Dns.GetHostAddressesAsync(profile.Address, cts.Token).ConfigureAwait(false);

            // The better of two: one lost packet alone costs a second.
            var best = await ConnectTimeAsync(addresses, profile.Port, cts.Token).ConfigureAwait(false);
            try
            {
                best = Math.Min(best, await ConnectTimeAsync(addresses, profile.Port, cts.Token).ConfigureAwait(false));
            }
            catch when (!cancellationToken.IsCancellationRequested)
            {
                // The first answer stands.
            }
            return best;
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

    private static async Task<int> ConnectTimeAsync(IPAddress[] addresses, int port, CancellationToken ct)
    {
        using var client = new TcpClient();
        var sw = Stopwatch.StartNew();
        await client.ConnectAsync(addresses, port, ct).ConfigureAwait(false);
        return (int)sw.ElapsedMilliseconds;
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
        => await MeasureAndStoreAsync(entity, db, settings: null, method: null, cancellationToken).ConfigureAwait(false);

    /// <summary>
    /// Pings one server and stores the result. <paramref name="method"/> is "RealDelay" or "Tcp";
    /// null takes the method from settings. A server that cannot be real-delay tested in the
    /// background (OpenVPN, Windows VPN) falls back to a TCP ping.
    /// </summary>
    public async Task<int?> MeasureAndStoreAsync(
        ProfileEntity entity,
        DatabaseService db,
        AppSettings? settings,
        string? method,
        CancellationToken cancellationToken = default)
    {
        var profile = ProfileMapper.ToProxyProfile(entity);
        method ??= settings?.PingMethod ?? "Tcp";
        int? latency;
        if (settings is not null && method.Equals("RealDelay", StringComparison.OrdinalIgnoreCase)
            && !Neoray.Protocols.Parsing.VpnConfigParser.IsCarrier(profile.Type))
        {
            latency = await MeasureRealDelayAsync(profile, settings, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            latency = await MeasureTcpLatencyAsync(profile, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        await db.UpdateLatencyAsync(entity.Id, latency, cancellationToken).ConfigureAwait(false);
        return latency;
    }

    /// <summary>
    /// Pings many servers and stores the results. <paramref name="onResult"/> is called as each one
    /// is known, from any thread.
    /// <para>Real delay runs in rounds of <see cref="AppSettings.PingConcurrency"/>. Starting cores and
    /// shaking hands with 16 servers at once fills the processor and the line, and a delay timed during
    /// that says 1000+ ms for a server that takes 200. So each round first opens its paths all together,
    /// and only then times them, a few at a time, while nothing else is starting.</para>
    /// </summary>
    public async Task MeasureManyAsync(
        IReadOnlyList<ProfileEntity> entities,
        DatabaseService db,
        AppSettings settings,
        string? method,
        Action<ProfileEntity, int?> onResult,
        CancellationToken cancellationToken = default)
    {
        method ??= settings.PingMethod;
        var concurrency = Math.Clamp(settings.PingConcurrency, 1, 64);

        async Task ReportAsync(ProfileEntity entity, int? ms)
        {
            await db.UpdateLatencyAsync(entity.Id, ms, cancellationToken).ConfigureAwait(false);
            onResult(entity, ms);
        }

        var real = new List<(ProfileEntity Entity, ProxyProfile Profile)>();
        var simple = new List<ProfileEntity>();
        foreach (var entity in entities)
        {
            ProxyProfile profile;
            try
            {
                profile = ProfileMapper.ToProxyProfile(entity);
            }
            catch
            {
                await ReportAsync(entity, null).ConfigureAwait(false); // unreadable server
                continue;
            }

            if (method.Equals("RealDelay", StringComparison.OrdinalIgnoreCase)
                && !Neoray.Protocols.Parsing.VpnConfigParser.IsCarrier(profile.Type))
                real.Add((entity, profile));
            else
                simple.Add(entity);
        }

        await Parallel.ForEachAsync(
            simple,
            new ParallelOptions { MaxDegreeOfParallelism = concurrency, CancellationToken = cancellationToken },
            async (entity, ct) =>
            {
                var ms = await MeasureTcpLatencyAsync(ProfileMapper.ToProxyProfile(entity), cancellationToken: ct).ConfigureAwait(false);
                await ReportAsync(entity, ms).ConfigureAwait(false);
            }).ConfigureAwait(false);

        foreach (var round in real.Chunk(concurrency))
        {
            using var timing = new SemaphoreSlim(TimedAtOnce);
            var started = round.Select(_ => new TaskCompletionSource()).ToList();
            var opening = round.Select((r, i) => OpenPathAsync(r.Profile, settings, cancellationToken, started[i])).ToList();
            var settled = SettleAsync(started.Select(s => s.Task), opening, cancellationToken);

            await Task.WhenAll(round.Select(async (r, i) =>
            {
                await using var path = await opening[i].ConfigureAwait(false);
                int? ms = null;
                if (path is not null)
                {
                    await settled.ConfigureAwait(false);
                    await timing.WaitAsync(cancellationToken).ConfigureAwait(false);
                    try { ms = await path.TimeAsync(cancellationToken).ConfigureAwait(false); }
                    finally { timing.Release(); }
                }
                await ReportAsync(r.Entity, ms).ConfigureAwait(false);
            })).ConfigureAwait(false);
        }
    }

    /// <summary>Servers timed at the same moment: small enough not to get in each other's way.</summary>
    private const int TimedAtOnce = 4;

    /// <summary>
    /// The moment a round may be timed: every core has started and the paths are open. Most open within
    /// a second or two; the slow and the dead ones don't hold up the rest, they keep trying quietly and
    /// are timed when they get there.
    /// </summary>
    private static async Task SettleAsync(IEnumerable<Task> started, IEnumerable<Task> opening, CancellationToken ct)
    {
        await Task.WhenAll(started).ConfigureAwait(false);
        await Task.WhenAny(Task.WhenAll(opening), Task.Delay(TimeSpan.FromSeconds(3), ct)).ConfigureAwait(false);
    }

    /// <summary>
    /// Real delay through the server, the way other clients report it: one warm-up request opens the
    /// path (server handshake, tunnel, TLS to the test site), then more requests go over that same
    /// connection and the fastest one is the delay. Null when the server does not answer.
    /// </summary>
    public async Task<int?> MeasureRealDelayAsync(
        ProxyProfile profile,
        AppSettings settings,
        CancellationToken cancellationToken = default)
    {
        await using var path = await OpenPathAsync(profile, settings, cancellationToken).ConfigureAwait(false);
        return path is null ? null : await path.TimeAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The same real-delay measurement through a proxy that is already running (the connected core's
    /// mixed port), so Home shows the number the server list shows.
    /// </summary>
    public async Task<int?> MeasureRealDelayViaProxyAsync(int port, string? pingUrl, CancellationToken cancellationToken = default)
    {
        await using var path = new WarmPath(port, pingUrl, core: null);
        return await path.OpenAsync(cancellationToken).ConfigureAwait(false)
            ? await path.TimeAsync(cancellationToken).ConfigureAwait(false)
            : null;
    }

    /// <summary>Starts a core for the server and opens the path through it. Null when no traffic passes.</summary>
    private async Task<WarmPath?> OpenPathAsync(
        ProxyProfile profile, AppSettings settings, CancellationToken ct, TaskCompletionSource? started = null)
    {
        TempCore? core = null;
        try
        {
            core = await TempCore.StartAsync(this, profile, settings, ct).ConfigureAwait(false);
            started?.TrySetResult();
            if (core.Error is null)
            {
                var path = new WarmPath(core.Port, settings.PingTestUrl, core);
                core = null; // the path stops it now
                if (await path.OpenAsync(ct).ConfigureAwait(false))
                    return path;
                await path.DisposeAsync().ConfigureAwait(false);
            }
            return null;
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            return null;
        }
        finally
        {
            started?.TrySetResult();
            if (core is not null)
                await core.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>One kept-open connection to the test site through a local proxy, ready to be timed.</summary>
    private sealed class WarmPath : IAsyncDisposable
    {
        private readonly TempCore? _core;
        private readonly HttpClient _client;
        private readonly string _url;

        public WarmPath(int port, string? pingUrl, TempCore? core)
        {
            _core = core;
            _url = string.IsNullOrWhiteSpace(pingUrl) ? "https://www.gstatic.com/generate_204" : pingUrl.Trim();
            _client = new HttpClient(new SocketsHttpHandler
            {
                // SOCKS keeps one tunnel open for http:// test addresses too; an HTTP proxy may dial the
                // server again for each of those requests.
                Proxy = new WebProxy($"socks5://127.0.0.1:{port}"),
                UseProxy = true,
                AllowAutoRedirect = false,
                MaxConnectionsPerServer = 1, // every request rides the one warmed-up connection
                PooledConnectionLifetime = TimeSpan.FromMinutes(1),
            })
            { Timeout = TimeSpan.FromSeconds(8) };
            _client.DefaultRequestHeaders.UserAgent.ParseAdd("Neoray");
        }

        public async Task<bool> OpenAsync(CancellationToken ct) =>
            await TimeRequestAsync(_client, _url, ct).ConfigureAwait(false) is not null;

        /// <summary>The fastest of three requests: whatever else is going on only ever adds time.</summary>
        public async Task<int?> TimeAsync(CancellationToken ct)
        {
            int? best = null;
            for (var i = 0; i < 3; i++)
            {
                var ms = await TimeRequestAsync(_client, _url, ct).ConfigureAwait(false);
                if (ms is { } v && (best is null || v < best))
                    best = v;
            }
            return best;
        }

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            if (_core is not null)
                await _core.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static async Task<int?> TimeRequestAsync(HttpClient client, string url, CancellationToken ct)
    {
        try
        {
            var sw = Stopwatch.StartNew();
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
            sw.Stop();
            var code = (int)response.StatusCode;
            return code is >= 200 and < 400 ? (int)Math.Max(1, sw.ElapsedMilliseconds) : null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Per-node download speed test: a throwaway core streams a large file through the server for
    /// <see cref="AppSettings.SpeedTestSeconds"/> seconds. The bytes are only counted, never stored.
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

        await using var core = await TempCore.StartAsync(this, profile, settings, cancellationToken).ConfigureAwait(false);
        if (core.Error is not null)
            return ProfileSpeedResult.Fail(core.Error);

        var url = string.IsNullOrWhiteSpace(settings.SpeedTestUrl)
            ? "https://speed.cloudflare.com/__down?bytes=1000000000"
            : settings.SpeedTestUrl.Trim();
        var seconds = Math.Clamp(settings.SpeedTestSeconds, 5, 120);
        try
        {
            var result = await DownloadForAsync(url, core.Port, TimeSpan.FromSeconds(seconds), cancellationToken)
                .ConfigureAwait(false);
            return result.BytesDownloaded > 0
                ? ProfileSpeedResult.Ok(result.MegabitsPerSecond)
                : ProfileSpeedResult.Fail("No data came through this server.");
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            var root = ConnectivityService.Unwrap(ex).Message;
            var reason = core.LastError();
            return ProfileSpeedResult.Fail(reason is null ? $"Node unreachable: {root}" : $"Node unreachable: {reason}");
        }
    }

    /// <summary>Streams <paramref name="url"/> through a local proxy for a fixed time, counting bytes.</summary>
    private static async Task<SpeedTestResult> DownloadForAsync(string url, int proxyPort, TimeSpan duration, CancellationToken ct)
    {
        using var handler = new HttpClientHandler
        {
            Proxy = new WebProxy($"http://127.0.0.1:{proxyPort}"),
            UseProxy = true,
            AllowAutoRedirect = true,
        };
        using var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Neoray");

        using var window = CancellationTokenSource.CreateLinkedTokenSource(ct);
        window.CancelAfter(duration + TimeSpan.FromSeconds(10)); // connect + first byte allowance

        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, window.Token)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(window.Token).ConfigureAwait(false);

        var buffer = new byte[128 * 1024];
        long total = 0;
        var sw = Stopwatch.StartNew();
        try
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
            stop.CancelAfter(duration);
            int read;
            while ((read = await stream.ReadAsync(buffer, stop.Token).ConfigureAwait(false)) > 0)
                total += read;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // The time window ended: that is the normal way out.
        }

        sw.Stop();
        var secs = Math.Max(sw.Elapsed.TotalSeconds, 0.001);
        return new SpeedTestResult(total, sw.Elapsed, total / secs);
    }

    /// <summary>A core started for one test on a free loopback port; killed and its config deleted on dispose.</summary>
    private sealed class TempCore : IAsyncDisposable
    {
        private Process? _proc;
        private string? _cfgPath;
        private readonly System.Text.StringBuilder _stderr = new();

        public int Port { get; private set; }
        public string? Error { get; private set; }

        public string? LastError()
        {
            lock (_stderr) return LastMeaningfulLine(_stderr.ToString());
        }

        public static async Task<TempCore> StartAsync(SpeedTestService owner, ProxyProfile profile, AppSettings settings, CancellationToken ct)
        {
            var core = new TempCore();
            // VLESS post-quantum encryption / XHTTP only work on Xray; sing-box would test a broken link.
            var useXray = CoreSelector.RequiresXray(profile) && !CoreSelector.RequiresSingBox(profile.Type);
            var exe = useXray ? owner._paths.XrayExe : owner._paths.SingBoxExe;
            if (!File.Exists(exe))
            {
                core.Error = $"{Path.GetFileName(exe)} missing — download cores from Tools.";
                return core;
            }

            if (useXray)
                await InsecureCertPin.ApplyAsync(profile, ct).ConfigureAwait(false);

            core.Port = GetFreePort();
            var tempSettings = CloneSettings(settings, core.Port, GetFreePort());
            string json;
            try
            {
                json = useXray
                    ? new XrayConfigBuilder().Build(profile, tempSettings, routeRules: null)
                    : new SingBoxConfigBuilder().Build(profile, tempSettings, routeRules: null, includeTun: false);
            }
            catch (Exception ex)
            {
                core.Error = ex.Message;
                return core;
            }

            owner._paths.EnsureDirectories();
            core._cfgPath = Path.Combine(owner._paths.Configs, $"test-{Guid.NewGuid():N}.json");
            await File.WriteAllTextAsync(core._cfgPath, json, ct).ConfigureAwait(false);

            var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = $"run -c \"{core._cfgPath}\"",
                    WorkingDirectory = owner._paths.Bin,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                },
                EnableRaisingEvents = true,
            };
            proc.ErrorDataReceived += (_, e) =>
            {
                if (string.IsNullOrWhiteSpace(e.Data))
                    return;
                lock (core._stderr)
                {
                    if (core._stderr.Length < 4000)
                        core._stderr.AppendLine(e.Data);
                }
            };
            proc.OutputDataReceived += (_, _) => { };

            if (!proc.Start())
            {
                proc.Dispose();
                core.Error = "Failed to start temporary core.";
                return core;
            }
            core._proc = proc;
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            // The first start after an update is slow (antivirus reads the new file); a core that gave up ends the wait.
            if (!await WaitForPortAsync(core.Port, TimeSpan.FromSeconds(15), ct, () => proc.HasExited).ConfigureAwait(false))
            {
                var reason = core.LastError();
                core.Error = reason is null
                    ? "Proxy port did not become ready (node may be unreachable)."
                    : $"Core rejected this node: {reason}";
            }
            return core;
        }

        public ValueTask DisposeAsync()
        {
            try { if (_proc is { HasExited: false }) _proc.Kill(entireProcessTree: true); } catch { /* ignore */ }
            try { _proc?.Dispose(); } catch { /* ignore */ }
            try { if (_cfgPath is not null) File.Delete(_cfgPath); } catch { /* ignore */ }
            return ValueTask.CompletedTask;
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

    private static readonly Queue<int> RecentPorts = new();

    /// <summary>
    /// A free loopback port no other test got lately. The system may hand the same one to two cores that
    /// start together: one of them then fails, or its test runs through the other's server.
    /// </summary>
    private static int GetFreePort()
    {
        lock (RecentPorts)
        {
            while (true)
            {
                using var l = new TcpListener(IPAddress.Loopback, 0);
                l.Start();
                var port = ((IPEndPoint)l.LocalEndpoint).Port;
                l.Stop();
                if (RecentPorts.Contains(port))
                    continue;
                RecentPorts.Enqueue(port);
                if (RecentPorts.Count > 512)
                    RecentPorts.Dequeue();
                return port;
            }
        }
    }

    private static async Task<bool> WaitForPortAsync(int port, TimeSpan timeout, CancellationToken ct, Func<bool> hasExited)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline && !hasExited())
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
