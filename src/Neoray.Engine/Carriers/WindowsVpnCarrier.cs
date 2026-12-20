using Neoray.Protocols.Models;
using Neoray.Protocols.Parsing;

namespace Neoray.Engine.Carriers;

/// <summary>
/// L2TP/IPsec, IKEv2, SSTP and PPTP through Windows' own VPN client: a "Neoray VPN" entry is
/// written for each connection (split tunneling, so Windows keeps its routes) and dialled with
/// rasdial. Nothing to install.
/// </summary>
public sealed class WindowsVpnCarrier : ICarrier
{
    public const string EntryName = "Neoray VPN";
    private static readonly TimeSpan DialTimeout = TimeSpan.FromSeconds(120);

    /// <summary>Entry in use: the second name when Windows still holds a dial on the first (error 756).</summary>
    private string _entry = EntryName;

    private CarrierLink? _link;
    private CancellationTokenSource? _watch;
    private ProtocolType _type;

    public string Label => Describe(_type);

    public event EventHandler<string>? Output;
    public event EventHandler<string>? Dropped;

    public static string Describe(ProtocolType type) => type switch
    {
        ProtocolType.L2TP => "L2TP/IPsec",
        ProtocolType.IKEv2 => "IKEv2",
        ProtocolType.SSTP => "SSTP",
        ProtocolType.PPTP => "PPTP",
        _ => type.ToString(),
    };

    public async Task<CarrierLink> ConnectAsync(ProxyProfile profile, IReadOnlyList<string> serverIps, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Windows VPNs need Windows.");
        _type = profile.Type;
        if (string.IsNullOrEmpty(profile.Username))
            throw new InvalidOperationException($"{Label} needs a username and password. Edit the server and add them.");

        await DisconnectAsync().ConfigureAwait(false);
        if (profile.Type is ProtocolType.L2TP or ProtocolType.IKEv2)
            await EnsureIpsecServicesAsync(cancellationToken).ConfigureAwait(false);

        int code = -1;
        string output = "";
        foreach (var entry in new[] { EntryName, EntryName + " 2" })
        {
            _entry = entry;
            (code, output) = await CarrierNet.RunAsync("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command -",
                TimeSpan.FromSeconds(40), cancellationToken, BuildEntryScript(profile, entry)).ConfigureAwait(false);
            Log(output);
            if (code != 0)
                throw new InvalidOperationException($"Windows refused the {Label} settings: {FirstLine(output)}");

            // The password is on rasdial's command line for the second it runs; it is never saved.
            // A dial that takes too long (or is cancelled) is hung up, never killed: killing rasdial
            // leaves Windows holding a half-made connection that blocks the entry ("already being dialed").
            var hungUp = false;
            using (var giveUp = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                giveUp.CancelAfter(DialTimeout);
                using var hangup = giveUp.Token.Register(() =>
                {
                    hungUp = true;
                    _ = CarrierNet.RunAsync("rasdial.exe", $"\"{entry}\" /disconnect", TimeSpan.FromSeconds(20), CancellationToken.None);
                });
                try
                {
                    (code, output) = await CarrierNet.RunAsync("rasdial.exe",
                        $"\"{entry}\" \"{profile.Username}\" \"{profile.Password ?? ""}\"",
                        DialTimeout + TimeSpan.FromSeconds(45), CancellationToken.None).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    hungUp = true;
                }
            }
            if (hungUp)
            {
                await RemoveEntryAsync(entry).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                throw new TimeoutException($"The {Label} server didn't finish logging in within {DialTimeout.TotalSeconds:0} seconds. Try again, or try another protocol.");
            }
            Log(output.Replace(profile.Password ?? "\u0000", "••••"));
            if (code == 756)
                continue; // Windows is still busy with an earlier dial of this entry: use the other one.
            if (code != 0)
            {
                await RemoveEntryAsync(entry).ConfigureAwait(false);
                throw new InvalidOperationException(ExplainRasError(code, output, profile.Type));
            }
            break;
        }
        if (code != 0)
            throw new InvalidOperationException("Windows is still finishing an earlier VPN dial. Wait a minute and try again.");

        (string Name, int Index, string Address)? nic = null;
        for (var i = 0; i < 20 && nic is null; i++)
        {
            nic = CarrierNet.FindByName(_entry);
            if (nic is null)
                await Task.Delay(250, cancellationToken).ConfigureAwait(false);
        }
        if (nic is null)
        {
            await DisconnectAsync().ConfigureAwait(false);
            throw new InvalidOperationException($"{Label} connected but its adapter has no address.");
        }

        await CarrierNet.AddFallbackRouteAsync(nic.Value.Index, cancellationToken).ConfigureAwait(false);
        try
        {
            await CarrierNet.WaitUntilPassingAsync(nic.Value.Address, Label, Log, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await DisconnectAsync().ConfigureAwait(false);
            throw;
        }
        _link = new CarrierLink(nic.Value.Name, nic.Value.Index, nic.Value.Address, null);
        StartWatch();
        return _link;
    }

    /// <summary>PowerShell that (re)creates the phonebook entry. Values are single-quoted, so nothing in them runs.</summary>
    internal static string BuildEntryScript(ProxyProfile profile, string entry = EntryName)
    {
        static string Q(string? s) => "'" + (s ?? "").Replace("'", "''") + "'";
        var server = profile.Type == ProtocolType.SSTP && profile.Port is > 0 and not 443
            ? $"{profile.Address}:{profile.Port}"
            : profile.Address;
        var tunnel = profile.Type switch
        {
            ProtocolType.L2TP => "L2tp",
            ProtocolType.IKEv2 => "Ikev2",
            ProtocolType.SSTP => "Sstp",
            _ => "Pptp",
        };
        string auth, encryption;
        if (VpnConfigParser.UsesPpp(profile.Type))
        {
            auth = VpnConfigParser.PppAuthOf(profile) switch { "pap" => "Pap", "chap" => "Chap", _ => "MSChapv2" };
            encryption = VpnConfigParser.EncryptionOf(profile) switch { "maximum" => "Maximum", "required" => "Required", _ => "Optional" };
            // PPP encryption (MPPE) takes its keys from MS-CHAP v2: Windows refuses PAP/CHAP with it
            // required. L2TP is still encrypted by IPsec; PPTP and SSTP then rely on the server.
            if (auth is "Pap" or "Chap" && encryption != "Optional")
                encryption = "Optional";
        }
        else
        {
            auth = "Eap";
            encryption = "Required";
        }
        var lines = new List<string>
        {
            "$ErrorActionPreference = 'Stop'",
            $"rasdial {Q(entry)} /disconnect | Out-Null",
            $"$p = @{{ Name = {Q(entry)}; ServerAddress = {Q(server)}; TunnelType = {Q(tunnel)}; AuthenticationMethod = {Q(auth)}; EncryptionLevel = {Q(encryption)}; SplitTunneling = $true; RememberCredential = $false; Force = $true }}",
        };
        if (profile.Type == ProtocolType.L2TP && VpnConfigParser.PskOf(profile) is { Length: > 0 } psk)
            lines.Add($"$p.L2tpPsk = {Q(psk)}");
        // An entry left by an earlier run is updated in place (removing one Windows still holds can fail).
        lines.Add($"if (Get-VpnConnection -Name {Q(entry)} -ErrorAction SilentlyContinue) {{ $p.Remove('Name'); Set-VpnConnection -Name {Q(entry)} @p }} else {{ Add-VpnConnection @p }}");
        // No class-based route either: Neoray decides what goes through the tunnel.
        lines.Add($"try {{ Set-VpnConnection -Name {Q(entry)} -SplitTunneling $true -Force }} catch {{ }}");
        return string.Join("\n", lines) + "\n";
    }

    internal static string ExplainRasError(int code, string output, ProtocolType type = ProtocolType.L2TP) => code switch
    {
        691 => "The server turned down the username or password.",
        718 or 734 => "The server stopped answering while logging in. Check the username and password.",
        789 or 13806 when type == ProtocolType.L2TP =>
            "L2TP failed at the IPsec step. Check the pre-shared key, or switch IPsec to Certificate if the server uses one.",
        788 or 792 or 13801 when type == ProtocolType.L2TP =>
            "IPsec couldn't agree on security with the server. Check the pre-shared key and that the server allows L2TP/IPsec from Windows.",
        809 when type == ProtocolType.L2TP && !L2tpNatTraversal.IsEnabled() =>
            "The server didn't answer. L2TP servers behind NAT need Windows' NAT-T setting: edit the server and click “Allow NAT-T”, then restart Windows.",
        809 => "The server didn't answer. Check that UDP 500, 4500 and 1701 are open on the server, or try SSTP or IKEv2.",
        812 or 919 or 917 or 930 => "The server's sign-in settings don't match. Edit the server and try another sign-in method (MS-CHAP v2, CHAP or PAP).",
        741 or 742 => "The server doesn't accept this encryption level. Edit the server and set encryption to Optional.",
        800 => "Couldn't reach the server. Check the address, or try another protocol.",
        13801 or 13806 => "IKEv2 couldn't check the server's certificate. Its certificate authority must be installed on this PC.",
        868 => "The server name couldn't be found.",
        720 => "The server accepted the login but couldn't give this PC an address. The account may already be connected somewhere else (or an old session hasn't closed yet): wait a few minutes and try again.",
        _ => $"Windows couldn't connect (error {code}). {ErrorLine(output)}",
    };

    /// <summary>rasdial's "Remote Access error N - …" line, not its "Connecting to…" progress.</summary>
    private static string ErrorLine(string output) =>
        output.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Contains("error", StringComparison.OrdinalIgnoreCase))
        ?? FirstLine(output);

    private void StartWatch()
    {
        _watch = new CancellationTokenSource();
        var token = _watch.Token;
        _ = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try { await Task.Delay(3000, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
                if (!CarrierNet.IsUp(_entry))
                {
                    _link = null;
                    Dropped?.Invoke(this, $"{Label} disconnected.");
                    return;
                }
            }
        }, token);
    }

    public async Task DisconnectAsync()
    {
        _watch?.Cancel();
        _watch = null;
        var link = _link;
        _link = null;
        if (link is not null)
            await CarrierNet.RemoveFallbackRouteAsync(link.InterfaceIndex).ConfigureAwait(false);
        if (OperatingSystem.IsWindows())
            await RemoveEntryAsync(_entry).ConfigureAwait(false);
    }

    /// <summary>
    /// IPsec (L2TP/IPsec and IKEv2) runs on two Windows services; dialing with them stopped fails
    /// with a vague security error. Starts them; a service someone disabled is reported, not changed.
    /// </summary>
    private async Task EnsureIpsecServicesAsync(CancellationToken ct)
    {
        const string script = """
            $ErrorActionPreference = 'Continue'
            foreach ($n in 'IKEEXT', 'PolicyAgent') {
              $s = Get-Service -Name $n -ErrorAction SilentlyContinue
              if (-not $s) { continue }
              if ($s.Status -eq 'Running') { continue }
              if ($s.StartType -eq 'Disabled') { Write-Output "DISABLED $n"; continue }
              try { Start-Service -Name $n -ErrorAction Stop; Write-Output "STARTED $n" } catch { Write-Output "FAILED $n $($_.Exception.Message)" }
            }
            """;
        var (_, output) = await CarrierNet.RunAsync("powershell.exe", "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command -",
            TimeSpan.FromSeconds(30), ct, script).ConfigureAwait(false);
        Log(output);
        if (output.Contains("DISABLED", StringComparison.Ordinal))
            throw new InvalidOperationException(
                $"{Label} needs Windows' IPsec services (“IKE and AuthIP IPsec Keying Modules” and “IPsec Policy Agent”), and they are disabled. Set them to Manual in services.msc and try again.");
    }

    private static async Task RemoveEntryAsync(string entry)
    {
        try
        {
            await CarrierNet.RunAsync("rasdial.exe", $"\"{entry}\" /disconnect", TimeSpan.FromSeconds(15), CancellationToken.None)
                .ConfigureAwait(false);
            await CarrierNet.RunAsync("powershell.exe", "-NoProfile -NonInteractive -Command -", TimeSpan.FromSeconds(20),
                CancellationToken.None,
                $"Remove-VpnConnection -Name '{entry}' -Force -ErrorAction SilentlyContinue\n").ConfigureAwait(false);
        }
        catch
        {
            // Nothing to remove.
        }
    }

    private void Log(string text)
    {
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            Output?.Invoke(this, $"[{Label}] {line}");
    }

    private static string FirstLine(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";

    public ValueTask DisposeAsync() => new(DisconnectAsync());
}
