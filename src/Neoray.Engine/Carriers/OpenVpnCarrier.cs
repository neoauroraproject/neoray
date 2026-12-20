using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Neoray.Engine.Services;
using Neoray.Protocols.Models;
using Neoray.Protocols.Parsing;

namespace Neoray.Engine.Carriers;

/// <summary>
/// Runs the OpenVPN 2.6 client (openvpn.exe) with the server's .ovpn, minus anything that would
/// take over the PC's routing or DNS: Neoray decides what goes through the tunnel.
/// </summary>
public sealed class OpenVpnCarrier : ICarrier
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(60);

    /// <summary>Options that would fight Neoray for routes, DNS or the console.</summary>
    private static readonly HashSet<string> Dropped_ = new(StringComparer.OrdinalIgnoreCase)
    {
        "redirect-gateway", "redirect-private", "route", "route-ipv6", "route-gateway", "block-outside-dns",
        "dhcp-option", "register-dns", "up", "down", "route-up", "ipchange", "script-security",
        "management", "management-hold", "management-query-passwords", "log", "log-append", "daemon",
        "service", "askpass", "auth-user-pass", "status", "writepid", "pull-filter",
    };

    private readonly PathsService _paths;
    private readonly List<string> _recent = [];
    private Process? _process;
    private int _managementPort;
    private CarrierLink? _link;
    private string? _workDir;
    private volatile bool _stopping;

    public OpenVpnCarrier(PathsService paths) => _paths = paths;

    public string Label => "OpenVPN";

    public event EventHandler<string>? Output;
    public event EventHandler<string>? Dropped;

    /// <summary>openvpn.exe: Neoray's own copy, then the official install.</summary>
    public static string? Locate(PathsService paths)
    {
        var candidates = new List<string> { Path.Combine(paths.Bin, "openvpn", "openvpn.exe") };
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\OpenVPN");
                if (key?.GetValue("exe_path") is string exe) candidates.Add(exe);
                if (key?.GetValue(null) is string dir) candidates.Add(Path.Combine(dir, "bin", "openvpn.exe"));
            }
            catch
            {
                // No access or no key: fall back to the default folder.
            }
        }
        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "OpenVPN", "bin", "openvpn.exe"));
        return candidates.FirstOrDefault(File.Exists);
    }

    public async Task<CarrierLink> ConnectAsync(ProxyProfile profile, IReadOnlyList<string> serverIps, CancellationToken cancellationToken)
    {
        var exe = Locate(_paths) ?? throw new FileNotFoundException(
            "OpenVPN isn't installed. Open Settings → Logs and components and click “Get OpenVPN”, or install OpenVPN 2.6 from openvpn.net.");
        var config = VpnConfigParser.OpenVpnConfigOf(profile)
                     ?? throw new InvalidOperationException("This OpenVPN server has no config. Import its .ovpn file again.");
        // Neoray drops the file's auth-user-pass (it would prompt on a console nobody sees); without
        // a saved login the server would answer AUTH_FAILED, which reads like a wrong password.
        if (string.IsNullOrEmpty(profile.Username) && NeedsLogin(config))
            throw new InvalidOperationException("This OpenVPN server needs a username and password. Edit the server and add them.");

        _workDir = Path.Combine(_paths.Data, "openvpn");
        Directory.CreateDirectory(_workDir);
        var configPath = Path.Combine(_workDir, "neoray.ovpn");
        var authPath = Path.Combine(_workDir, "neoray.auth");
        var hasLogin = !string.IsNullOrEmpty(profile.Username);
        await File.WriteAllTextAsync(configPath, PrepareConfig(config, profile), cancellationToken).ConfigureAwait(false);
        if (hasLogin)
            await File.WriteAllTextAsync(authPath, $"{profile.Username}\n{profile.Password}\n", cancellationToken).ConfigureAwait(false);

        _managementPort = FreeLoopbackPort();
        var args = new StringBuilder()
            .Append($"--config \"{configPath}\" ")
            .Append("--route-nopull --pull-filter ignore redirect-gateway --pull-filter ignore dhcp-option --pull-filter ignore block-outside-dns ")
            .Append($"--management 127.0.0.1 {_managementPort} ")
            .Append("--verb 3 --suppress-timestamps --connect-retry-max 2 --auth-nocache ")
            .Append(hasLogin ? $"--auth-user-pass \"{authPath}\" " : "")
            .ToString();

        var ready = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var psi = new ProcessStartInfo(exe, args)
        {
            WorkingDirectory = _workDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true, // closed at once: a prompt fails instead of hanging
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        void OnLine(string? line)
        {
            if (string.IsNullOrEmpty(line)) return;
            // The management port is loopback-only and lives for one connection; OpenVPN warns once per <connection>.
            if (line.Contains("STRONGLY discouraged", StringComparison.Ordinal)) return;
            Output?.Invoke(this, "[openvpn] " + line);
            lock (_recent)
            {
                _recent.Add(line);
                if (_recent.Count > 30) _recent.RemoveAt(0);
            }
            if (line.Contains("Initialization Sequence Completed", StringComparison.OrdinalIgnoreCase))
                ready.TrySetResult(null);
            else if (line.Contains("AUTH_FAILED", StringComparison.OrdinalIgnoreCase))
                ready.TrySetResult("The server turned down the username or password.");
            else if (line.Contains("Auth username", StringComparison.OrdinalIgnoreCase) && line.Contains("ERROR", StringComparison.OrdinalIgnoreCase))
                ready.TrySetResult("This OpenVPN server needs a username and password. Edit the server and add them.");
            else if (line.Contains("Private Key Password", StringComparison.OrdinalIgnoreCase))
                ready.TrySetResult("This config's private key is protected by a password, which Neoray can't enter yet. Export the config without one.");
            else if (line.Contains("All TAP-Windows adapters", StringComparison.OrdinalIgnoreCase)
                     || line.Contains("no adapter", StringComparison.OrdinalIgnoreCase) && line.Contains("wintun", StringComparison.OrdinalIgnoreCase))
                ready.TrySetResult("Every OpenVPN adapter is busy. Disconnect OpenVPN GUI or OpenVPN Connect and try again.");
        }
        process.OutputDataReceived += (_, e) => OnLine(e.Data);
        process.ErrorDataReceived += (_, e) => OnLine(e.Data);
        process.Exited += (_, _) =>
        {
            ready.TrySetResult("OpenVPN stopped: " + LastLines());
            if (_link is not null && !_stopping)
                Dropped?.Invoke(this, "OpenVPN disconnected: " + LastLines());
        };

        if (!process.Start())
            throw new InvalidOperationException("OpenVPN could not start.");
        _process = process;
        process.StandardInput.Close();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(ConnectTimeout);
            string? error;
            try
            {
                error = await ready.Task.WaitAsync(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException($"OpenVPN didn't connect in {ConnectTimeout.TotalSeconds:0} seconds. {LastLines()}");
            }
            if (error is not null)
                throw new InvalidOperationException(error);

            var local = await QueryLocalAddressAsync(cancellationToken).ConfigureAwait(false)
                        ?? throw new InvalidOperationException("OpenVPN connected but didn't report its address.");
            var nic = CarrierNet.FindByAddress(local)
                      ?? throw new InvalidOperationException($"OpenVPN's adapter ({local}) wasn't found.");
            await CarrierNet.AddFallbackRouteAsync(nic.Index, cancellationToken).ConfigureAwait(false);
            await CarrierNet.WaitUntilPassingAsync(local, Label, l => Output?.Invoke(this, l), cancellationToken).ConfigureAwait(false);
            _link = new CarrierLink(nic.Name, nic.Index, local, exe);
            return _link;
        }
        catch
        {
            await DisconnectAsync().ConfigureAwait(false);
            throw;
        }
        finally
        {
            // Keys and passwords live on disk only while openvpn.exe reads them.
            TryDelete(authPath);
        }
    }

    /// <summary>
    /// The .ovpn without route/DNS takeovers, scripts and prompts; the profile's server
    /// replaces the file's when it was edited in Neoray.
    /// </summary>
    internal static string PrepareConfig(string config, ProxyProfile profile)
    {
        var parsed = VpnConfigParser.ParseOpenVpnConfig(config);
        var replaceRemote = parsed is not null && !string.IsNullOrWhiteSpace(profile.Address)
                            && (!parsed.Address.Equals(profile.Address, StringComparison.OrdinalIgnoreCase) || parsed.Port != profile.Port);
        var sb = new StringBuilder();
        var inBlock = false;
        var inConnection = false;
        foreach (var raw in config.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            var trimmed = line.Trim();
            // An edited server replaces the file's whole list of <connection> servers.
            if (replaceRemote && trimmed.Equals("<connection>", StringComparison.OrdinalIgnoreCase)) { inConnection = true; continue; }
            if (inConnection)
            {
                if (trimmed.Equals("</connection>", StringComparison.OrdinalIgnoreCase)) inConnection = false;
                continue;
            }
            if (trimmed.Equals("<connection>", StringComparison.OrdinalIgnoreCase) || trimmed.Equals("</connection>", StringComparison.OrdinalIgnoreCase))
            {
                sb.Append(line).Append('\n');
                continue;
            }
            if (trimmed.StartsWith("</", StringComparison.Ordinal)) inBlock = false;
            else if (trimmed.StartsWith('<') && !trimmed.StartsWith("</", StringComparison.Ordinal)) inBlock = true;
            else if (!inBlock && trimmed.Length > 0 && !trimmed.StartsWith('#') && !trimmed.StartsWith(';'))
            {
                var word = trimmed.Split(' ', '\t')[0];
                if (Dropped_.Contains(word)) continue;
                if (replaceRemote && word.Equals("remote", StringComparison.OrdinalIgnoreCase)) continue;
                if (replaceRemote && word.Equals("remote-random", StringComparison.OrdinalIgnoreCase)) continue;
            }
            sb.Append(line).Append('\n');
        }
        if (replaceRemote)
            sb.Append($"remote {profile.Address} {(profile.Port > 0 ? profile.Port : 1194)} {(string.Equals(profile.Network, "tcp", StringComparison.OrdinalIgnoreCase) ? "tcp-client" : "udp")}\n");
        return sb.ToString();
    }

    /// <summary>The .ovpn asks for a username and password (auth-user-pass with no inline login).</summary>
    internal static bool NeedsLogin(string config)
    {
        var asks = false;
        var inBlock = false;
        foreach (var raw in config.Replace("\r\n", "\n").Split('\n'))
        {
            var t = raw.Trim();
            if (t.StartsWith("<auth-user-pass>", StringComparison.OrdinalIgnoreCase))
                return false; // the login is inside the file
            if (t.StartsWith("</", StringComparison.Ordinal)) { inBlock = false; continue; }
            if (t.StartsWith('<')) { inBlock = !t.Equals("<connection>", StringComparison.OrdinalIgnoreCase); continue; }
            if (inBlock || t.Length == 0 || t[0] is '#' or ';')
                continue;
            var word = t.Split(' ', '\t')[0];
            if (!word.Equals("auth-user-pass", StringComparison.OrdinalIgnoreCase))
                continue;
            // "auth-user-pass file" reads a file next to the .ovpn, which Neoray doesn't keep: still a login to ask for.
            asks = true;
        }
        return asks;
    }

    /// <summary>Asks the management interface for the tunnel's own address ("state" → …,CONNECTED,SUCCESS,10.8.0.6,…).</summary>
    private async Task<string?> QueryLocalAddressAsync(CancellationToken ct)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                using var client = new TcpClient();
                await client.ConnectAsync(IPAddress.Loopback, _managementPort, ct).ConfigureAwait(false);
                using var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII);
                await using var writer = new StreamWriter(stream, Encoding.ASCII) { AutoFlush = true, NewLine = "\n" };
                await writer.WriteLineAsync("state").ConfigureAwait(false);
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(5));
                while (await reader.ReadLineAsync(cts.Token).ConfigureAwait(false) is { } line)
                {
                    if (line == "END") break;
                    var parts = line.Split(',');
                    if (parts.Length >= 4 && parts[1] == "CONNECTED" && IPAddress.TryParse(parts[3], out _))
                        return parts[3];
                }
            }
            catch (Exception e) when (e is SocketException or IOException or OperationCanceledException && !ct.IsCancellationRequested)
            {
                // Not listening yet.
            }
            await Task.Delay(400, ct).ConfigureAwait(false);
        }
        return null;
    }

    public async Task DisconnectAsync()
    {
        _stopping = true;
        var link = _link;
        _link = null;
        var p = _process;
        _process = null;
        if (p is not null)
        {
            try
            {
                if (!p.HasExited)
                {
                    // A clean exit tells the server and removes the adapter's address.
                    try
                    {
                        using var client = new TcpClient();
                        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                        await client.ConnectAsync(IPAddress.Loopback, _managementPort, cts.Token).ConfigureAwait(false);
                        await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes("signal SIGTERM\n"), cts.Token).ConfigureAwait(false);
                        await p.WaitForExitAsync(new CancellationTokenSource(TimeSpan.FromSeconds(5)).Token).ConfigureAwait(false);
                    }
                    catch
                    {
                        // Fall through to kill.
                    }
                    if (!p.HasExited)
                        p.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // Already gone.
            }
            p.Dispose();
        }
        if (link is not null)
            await CarrierNet.RemoveFallbackRouteAsync(link.InterfaceIndex).ConfigureAwait(false);
        if (_workDir is not null)
        {
            TryDelete(Path.Combine(_workDir, "neoray.ovpn"));
            TryDelete(Path.Combine(_workDir, "neoray.auth"));
        }
        _stopping = false;
    }

    private string LastLines()
    {
        lock (_recent)
        {
            var useful = _recent.Where(l => l.Contains("error", StringComparison.OrdinalIgnoreCase)
                                            || l.Contains("fatal", StringComparison.OrdinalIgnoreCase)
                                            || l.Contains("failed", StringComparison.OrdinalIgnoreCase)).TakeLast(2).ToList();
            return string.Join(" · ", useful.Count > 0 ? useful : _recent.TakeLast(2));
        }
    }

    private static int FreeLoopbackPort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        try { return ((IPEndPoint)l.LocalEndpoint).Port; }
        finally { l.Stop(); }
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { /* ignore */ }
    }

    public ValueTask DisposeAsync() => new(DisconnectAsync());
}
