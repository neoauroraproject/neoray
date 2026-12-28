using Neoray.Engine.Models;
using Neoray.Protocols.Models;

namespace Neoray.Engine.Services;

/// <summary>
/// Chooses sing-box vs Xray based on protocol capabilities and user preference.
/// </summary>
public sealed class CoreSelector
{
    /// <summary>
    /// Protocols that require sing-box (not available or incomplete on stock Xray).
    /// </summary>
    public static bool RequiresSingBox(ProtocolType type) =>
        type is ProtocolType.Hysteria
            or ProtocolType.Hysteria2
            or ProtocolType.TUIC
            or ProtocolType.Anytls
            or ProtocolType.Naive
            or ProtocolType.WireGuard
            // OpenVPN and Windows VPNs run on their own; sing-box rides on top of them.
            || Neoray.Protocols.Parsing.VpnConfigParser.IsCarrier(type);

    /// <summary>
    /// Profiles that go to Xray: REALITY (sing-box's handshake is rejected by newer servers), VLESS
    /// post-quantum encryption (mlkem768x25519plus...) and the XHTTP / mKCP / TCP-HTTP-header
    /// transports, which sing-box would silently drop so the server resets every connection.
    /// </summary>
    public static bool RequiresXray(ProxyProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (profile.Type == ProtocolType.VLESS
            && !string.IsNullOrWhiteSpace(profile.Encryption)
            && !profile.Encryption.Equals("none", StringComparison.OrdinalIgnoreCase))
            return true;

        // REALITY is Xray's own protocol. Newer Xray servers turn away sing-box's REALITY handshake
        // ("reality verification failed") while Xray connects, so Xray always speaks it.
        if (string.Equals(profile.Security, "reality", StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrEmpty(profile.PublicKey) && profile.Type is ProtocolType.VLESS or ProtocolType.Trojan)
            return true;

        // XHTTP, mKCP and TCP's HTTP-header camouflage exist only in Xray.
        var net = (profile.Network ?? "").ToLowerInvariant();
        if (net is "xhttp" or "splithttp" or "kcp" or "mkcp")
            return true;
        return net is "" or "tcp" or "raw" && ProfileExtras.HeaderType(profile) == "http";
    }

    public CoreKind Select(ProxyProfile profile, AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(settings);

        if (RequiresSingBox(profile.Type))
            return CoreKind.SingBox;
        if (RequiresXray(profile))
            return CoreKind.Xray;
        // Xray dropped "allow insecure"; sing-box still has it.
        if (ProfileExtras.Insecure(profile))
            return CoreKind.SingBox;

        return settings.CorePreference;
    }

    public string ResolveExecutable(CoreKind kind, PathsService paths, AppSettings? settings = null)
    {
        // A user-supplied binary wins over the managed one in AppData.
        var custom = settings?.ExtraCorePath;
        if (!string.IsNullOrWhiteSpace(custom))
        {
            var path = custom.Trim();
            if (Directory.Exists(path))
            {
                var candidate = Path.Combine(path, kind == CoreKind.Xray ? "xray.exe" : "sing-box.exe");
                if (File.Exists(candidate))
                    return candidate;
            }
            else if (File.Exists(path))
            {
                var name = Path.GetFileNameWithoutExtension(path);
                var matchesKind = kind == CoreKind.Xray
                    ? name.Contains("xray", StringComparison.OrdinalIgnoreCase)
                    : name.Contains("sing-box", StringComparison.OrdinalIgnoreCase);
                if (matchesKind)
                    return path;
            }
        }

        return kind switch
        {
            CoreKind.Xray => paths.XrayExe,
            _ => paths.SingBoxExe,
        };
    }
}
