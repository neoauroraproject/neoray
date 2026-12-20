using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Neoray.Protocols.Models;

namespace Neoray.Protocols.Parsing;

/// <summary>
/// Classic VPNs next to the proxy protocols: WireGuard and OpenVPN config files, and the
/// Windows-built-in tunnels (L2TP/IPsec, IKEv2, SSTP, PPTP). Each becomes a normal
/// <see cref="ProxyProfile"/> with a share link of its own, so they import, share, lock and
/// subscribe like every other server:
/// <code>
/// openvpn://[user:pass@]host:port?cfg=&lt;deflate+base64url .ovpn&gt;#name
/// l2tp://user:pass@host?psk=secret[&auth=chap][&enc=required]#name     ikev2://user:pass@host#name
/// sstp://user:pass@host:443#name            pptp://user:pass@host#name
/// </code>
/// </summary>
public static class VpnConfigParser
{
    public const string OpenVpnConfigKey = "ovpn";
    public const string PskKey = "psk";

    /// <summary>PPP sign-in method for L2TP, SSTP and PPTP: mschapv2 (default), chap or pap.</summary>
    public const string AuthKey = "auth";

    /// <summary>PPP data encryption: optional, required or maximum (default: optional for L2TP, required otherwise).</summary>
    public const string EncryptionKey = "enc";

    public static readonly string[] PppAuthMethods = ["mschapv2", "chap", "pap"];
    public static readonly string[] EncryptionLevels = ["optional", "required", "maximum"];

    public static readonly string[] Schemes = ["openvpn://", "ovpn://", "l2tp://", "ikev2://", "sstp://", "pptp://"];

    /// <summary>The protocols Windows itself dials (RAS).</summary>
    public static bool IsWindowsVpn(ProtocolType type) =>
        type is ProtocolType.L2TP or ProtocolType.IKEv2 or ProtocolType.SSTP or ProtocolType.PPTP;

    /// <summary>Tunnels that run outside sing-box and carry its traffic (OpenVPN, Windows VPNs).</summary>
    public static bool IsCarrier(ProtocolType type) => type == ProtocolType.OpenVPN || IsWindowsVpn(type);

    // ── Whole config files (pasted or dropped) ──────────────────────────────

    /// <summary>A WireGuard .conf or an OpenVPN .ovpn; null when the text is neither.</summary>
    public static ProxyProfile? ParseConfigFile(string? text, string? name = null)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        if (LooksLikeWireGuardConf(text))
            return ParseWireGuardConf(text, name);
        if (LooksLikeOpenVpnConfig(text))
            return ParseOpenVpnConfig(text, name);
        return null;
    }

    public static bool LooksLikeWireGuardConf(string text) =>
        text.Contains("[Interface]", StringComparison.OrdinalIgnoreCase)
        && text.Contains("[Peer]", StringComparison.OrdinalIgnoreCase)
        && text.Contains("PrivateKey", StringComparison.OrdinalIgnoreCase);

    public static bool LooksLikeOpenVpnConfig(string text)
    {
        var hasRemote = false;
        var hasClientHint = false;
        foreach (var line in Lines(text))
        {
            var word = FirstWord(line);
            if (word == "remote" && line.Split(' ', '\t', StringSplitOptions.RemoveEmptyEntries).Length >= 2)
                hasRemote = true;
            else if (word is "client" or "dev" or "<ca>" or "ca" or "tls-client" or "auth-user-pass" or "proto")
                hasClientHint = true;
        }
        return hasRemote && hasClientHint;
    }

    public static ProxyProfile? ParseWireGuardConf(string text, string? name = null)
    {
        string? section = null;
        var iface = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var peer = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? nameComment = null;

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim().TrimEnd('\r');
            if (line.Length == 0)
                continue;
            if (line.StartsWith('#') || line.StartsWith(';'))
            {
                // wg-quick files from many panels carry "# Name = ..." comments.
                var c = line.TrimStart('#', ';').Trim();
                if (c.StartsWith("Name", StringComparison.OrdinalIgnoreCase) && c.Contains('='))
                    nameComment ??= c[(c.IndexOf('=') + 1)..].Trim();
                continue;
            }
            if (line.StartsWith('['))
            {
                section = line.Trim('[', ']').Trim().ToLowerInvariant();
                continue;
            }
            var eq = line.IndexOf('=');
            if (eq <= 0)
                continue;
            var key = line[..eq].Trim();
            var value = line[(eq + 1)..].Trim();
            var target = section == "peer" ? peer : section == "interface" ? iface : null;
            if (target is null)
                continue;
            // First peer wins; a second [Peer] block does not overwrite it.
            if (!target.ContainsKey(key))
                target[key] = value;
        }

        if (!iface.TryGetValue("PrivateKey", out var privateKey) || !peer.TryGetValue("PublicKey", out var publicKey)
            || !peer.TryGetValue("Endpoint", out var endpoint) || !UriQueryHelper.TrySplitHostPort(endpoint, out var host, out var port))
            return null;

        var q = new List<string> { "publickey=" + Esc(publicKey) };
        if (iface.TryGetValue("Address", out var address)) q.Add("address=" + Esc(address.Replace(" ", "")));
        if (iface.TryGetValue("MTU", out var mtu)) q.Add("mtu=" + Esc(mtu));
        if (peer.TryGetValue("PresharedKey", out var psk)) q.Add("presharedkey=" + Esc(psk));
        if (peer.TryGetValue("PersistentKeepalive", out var ka)) q.Add("keepalive=" + Esc(ka));
        if (peer.TryGetValue("Reserved", out var reserved)) q.Add("reserved=" + Esc(reserved.Replace(" ", "")));

        var display = FirstNonEmpty(name, nameComment, host)!;
        var link = $"wireguard://{Esc(privateKey)}@{HostForUri(host)}:{port}?{string.Join('&', q)}#{Esc(display)}";
        return ShareLinkParser.Parse(link);
    }

    public static ProxyProfile? ParseOpenVpnConfig(string text, string? name = null, string? username = null, string? password = null)
    {
        string? host = null;
        int? port = null;
        int defaultPort = 1194;
        var proto = "udp";
        var protoOfFirst = false;

        foreach (var line in Lines(text))
        {
            var parts = line.Split(' ', '\t', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0)
                continue;
            switch (parts[0].ToLowerInvariant())
            {
                case "remote" when host is null && parts.Length >= 2:
                    host = parts[1];
                    if (parts.Length >= 3 && int.TryParse(parts[2], out var p)) port = p;
                    if (parts.Length >= 4) proto = parts[3];
                    break;
                case "port" when parts.Length >= 2 && int.TryParse(parts[1], out var dp):
                    defaultPort = dp;
                    break;
                case "proto" when parts.Length >= 2:
                    // Before any server: the default. After the first one: only its own (a
                    // <connection> block), not the protos of the servers that follow.
                    if (host is null) proto = parts[1];
                    else if (!protoOfFirst) { proto = parts[1]; protoOfFirst = true; }
                    break;
            }
        }
        if (string.IsNullOrWhiteSpace(host))
            return null;

        var remotes = Lines(text).Count(l => FirstWord(l) == "remote");
        var extra = new JsonObject
        {
            ["remotes"] = remotes,
            [OpenVpnConfigKey] = text.Replace("\r\n", "\n").Trim() + "\n",
            ["proto"] = proto.StartsWith("tcp", StringComparison.OrdinalIgnoreCase) ? "tcp" : "udp",
        };
        var profile = new ProxyProfile
        {
            Name = FirstNonEmpty(name, host)!,
            Type = ProtocolType.OpenVPN,
            Address = host,
            Port = port ?? defaultPort,
            Network = extra["proto"]!.GetValue<string>(),
            Username = string.IsNullOrWhiteSpace(username) ? null : username,
            Password = string.IsNullOrWhiteSpace(password) ? null : password,
            ExtraJson = extra.ToJsonString(),
        };
        profile.RawShareLink = WriteOpenVpnLink(profile);
        return profile;
    }

    /// <summary>The .ovpn text kept in the profile.</summary>
    public static string? OpenVpnConfigOf(ProxyProfile profile) => ExtraString(profile, OpenVpnConfigKey);

    public static string? PskOf(ProxyProfile profile) => ExtraString(profile, PskKey);

    /// <summary>Whether the type signs in over PPP (and so takes a PPP method and encryption level).</summary>
    public static bool UsesPpp(ProtocolType type) => type is ProtocolType.L2TP or ProtocolType.SSTP or ProtocolType.PPTP;

    /// <summary>PPP sign-in method: one of <see cref="PppAuthMethods"/>.</summary>
    public static string PppAuthOf(ProxyProfile profile) =>
        Normalize(ExtraString(profile, AuthKey), PppAuthMethods) ?? PppAuthMethods[0];

    /// <summary>PPP encryption level: one of <see cref="EncryptionLevels"/>.</summary>
    public static string EncryptionOf(ProxyProfile profile) =>
        Normalize(ExtraString(profile, EncryptionKey), EncryptionLevels) ?? DefaultEncryption(profile.Type);

    /// <summary>L2TP's own encryption is IPsec, so PPP's is optional there; the others need it.</summary>
    public static string DefaultEncryption(ProtocolType type) => type == ProtocolType.L2TP ? "optional" : "required";

    private static string? Normalize(string? value, string[] allowed)
    {
        var v = value?.Trim().ToLowerInvariant().Replace("-", "").Replace("_", "");
        if (v is "mschap2" or "mschapv2") v = "mschapv2";
        return allowed.FirstOrDefault(a => a == v);
    }

    // ── Links ───────────────────────────────────────────────────────────────

    /// <summary>Parses openvpn://, l2tp://, ikev2://, sstp:// and pptp:// links; null for anything else.</summary>
    public static ProxyProfile? ParseLink(string link)
    {
        var scheme = link[..Math.Max(0, link.IndexOf("://", StringComparison.Ordinal))].ToLowerInvariant();
        return scheme switch
        {
            "openvpn" or "ovpn" => ParseOpenVpnLink(link),
            "l2tp" => ParseWindowsVpnLink(link, ProtocolType.L2TP, DefaultPort(ProtocolType.L2TP)),
            "ikev2" => ParseWindowsVpnLink(link, ProtocolType.IKEv2, DefaultPort(ProtocolType.IKEv2)),
            "sstp" => ParseWindowsVpnLink(link, ProtocolType.SSTP, DefaultPort(ProtocolType.SSTP)),
            "pptp" => ParseWindowsVpnLink(link, ProtocolType.PPTP, DefaultPort(ProtocolType.PPTP)),
            _ => null,
        };
    }

    private static ProxyProfile? ParseOpenVpnLink(string link)
    {
        if (!Split(link, out var user, out var pass, out var host, out var port, out var query, out var fragment))
            return null;
        var cfg = UriQueryHelper.GetAny(query, "cfg", "config");
        if (string.IsNullOrWhiteSpace(cfg) || Inflate(cfg) is not { } text)
            return null;

        var profile = ParseOpenVpnConfig(text, string.IsNullOrWhiteSpace(fragment) ? null : fragment, user, pass);
        if (profile is null)
            return null;
        // The link's own host:port wins (a panel may hand out one config for several servers).
        if (!string.IsNullOrWhiteSpace(host))
            profile.Address = host;
        if (port > 0)
            profile.Port = port;
        profile.RawShareLink = link;
        return profile;
    }

    private static ProxyProfile? ParseWindowsVpnLink(string link, ProtocolType type, int defaultPort)
    {
        if (!Split(link, out var user, out var pass, out var host, out var port, out var query, out var fragment)
            || string.IsNullOrWhiteSpace(host))
            return null;
        var extra = new JsonObject();
        if (UriQueryHelper.GetAny(query, "psk", "secret", "key") is { Length: > 0 } psk)
            extra[PskKey] = psk;
        if (UsesPpp(type))
        {
            if (Normalize(UriQueryHelper.GetAny(query, "auth"), PppAuthMethods) is { } auth && auth != PppAuthMethods[0])
                extra[AuthKey] = auth;
            if (Normalize(UriQueryHelper.GetAny(query, "enc", "encryption"), EncryptionLevels) is { } enc && enc != DefaultEncryption(type))
                extra[EncryptionKey] = enc;
        }
        return new ProxyProfile
        {
            Name = string.IsNullOrWhiteSpace(fragment) ? host : fragment,
            Type = type,
            Address = host,
            Port = port > 0 ? port : defaultPort,
            Username = string.IsNullOrWhiteSpace(user) ? null : user,
            Password = string.IsNullOrWhiteSpace(pass) ? null : pass,
            ExtraJson = extra.Count > 0 ? extra.ToJsonString() : null,
            RawShareLink = link,
        };
    }

    public static string WriteOpenVpnLink(ProxyProfile p)
    {
        var cfg = OpenVpnConfigOf(p) ?? "";
        return $"openvpn://{UserInfo(p)}{HostForUri(p.Address)}:{(p.Port > 0 ? p.Port : 1194)}?cfg={Deflate(cfg)}#{Esc(p.Name)}";
    }

    public static string WriteWindowsVpnLink(ProxyProfile p)
    {
        var scheme = p.Type switch
        {
            ProtocolType.L2TP => "l2tp",
            ProtocolType.IKEv2 => "ikev2",
            ProtocolType.SSTP => "sstp",
            _ => "pptp",
        };
        var port = p.Port > 0 && p.Port != DefaultPort(p.Type) ? $":{p.Port}" : "";
        var q = new List<string>();
        if (PskOf(p) is { Length: > 0 } s)
            q.Add("psk=" + Esc(s));
        if (UsesPpp(p.Type))
        {
            if (PppAuthOf(p) is var auth && auth != PppAuthMethods[0])
                q.Add("auth=" + auth);
            if (EncryptionOf(p) is var enc && enc != DefaultEncryption(p.Type))
                q.Add("enc=" + enc);
        }
        var query = q.Count > 0 ? "?" + string.Join('&', q) : "";
        return $"{scheme}://{UserInfo(p)}{HostForUri(p.Address)}{port}{query}#{Esc(p.Name)}";
    }

    /// <summary>The port each Windows VPN uses (shown in the editor; only SSTP's can change).</summary>
    public static int DefaultPort(ProtocolType type) => type switch
    {
        ProtocolType.L2TP => 1701,
        ProtocolType.IKEv2 => 500,
        ProtocolType.SSTP => 443,
        ProtocolType.PPTP => 1723,
        ProtocolType.OpenVPN => 1194,
        _ => 0,
    };

    // ── Helpers ─────────────────────────────────────────────────────────────

    private static bool Split(string link, out string? user, out string? pass, out string host, out int port,
        out Dictionary<string, string> query, out string fragment)
    {
        user = pass = null;
        host = "";
        port = 0;
        query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        fragment = "";

        var rest = link[(link.IndexOf("://", StringComparison.Ordinal) + 3)..];
        var hash = rest.IndexOf('#');
        if (hash >= 0)
        {
            fragment = UriQueryHelper.DecodeFragment(rest[hash..]);
            rest = rest[..hash];
        }
        var q = rest.IndexOf('?');
        if (q >= 0)
        {
            query = UriQueryHelper.ParseQuery(rest[q..]);
            rest = rest[..q];
        }
        rest = rest.TrimEnd('/');
        var at = rest.LastIndexOf('@');
        if (at >= 0)
        {
            var info = rest[..at];
            rest = rest[(at + 1)..];
            var colon = info.IndexOf(':');
            user = UriQueryHelper.UrlDecode(colon >= 0 ? info[..colon] : info);
            pass = colon >= 0 ? UriQueryHelper.UrlDecode(info[(colon + 1)..]) : null;
        }
        if (rest.Length == 0)
            return false;
        if (UriQueryHelper.TrySplitHostPort(rest, out var h, out var p))
        {
            host = h;
            port = p;
        }
        else
            host = rest.Trim('[', ']');
        return host.Length > 0;
    }

    private static string UserInfo(ProxyProfile p)
    {
        if (string.IsNullOrEmpty(p.Username) && string.IsNullOrEmpty(p.Password))
            return "";
        return string.IsNullOrEmpty(p.Password) ? $"{Esc(p.Username)}@" : $"{Esc(p.Username)}:{Esc(p.Password)}@";
    }

    private static string? ExtraString(ProxyProfile profile, string key)
    {
        if (string.IsNullOrWhiteSpace(profile.ExtraJson))
            return null;
        try
        {
            return JsonNode.Parse(profile.ExtraJson) is JsonObject o && o[key] is JsonValue v && v.TryGetValue<string>(out var s)
                ? s
                : null;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    internal static string Deflate(string text)
    {
        using var ms = new MemoryStream();
        using (var z = new DeflateStream(ms, CompressionLevel.SmallestSize, leaveOpen: true))
            z.Write(Encoding.UTF8.GetBytes(text));
        return Convert.ToBase64String(ms.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    internal static string? Inflate(string value)
    {
        try
        {
            var b64 = value.Replace('-', '+').Replace('_', '/');
            b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
            using var z = new DeflateStream(new MemoryStream(Convert.FromBase64String(b64)), CompressionMode.Decompress);
            using var reader = new StreamReader(z, Encoding.UTF8);
            return reader.ReadToEnd();
        }
        catch (Exception e) when (e is FormatException or InvalidDataException)
        {
            return null;
        }
    }

    private static IEnumerable<string> Lines(string text)
    {
        var inBlock = false;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';'))
                continue;
            // Inline <ca>…</ca> blocks hold certificates, not options; <connection> blocks hold
            // options (one server each) and are read like the rest.
            if (line.StartsWith("</", StringComparison.Ordinal)) { inBlock = false; continue; }
            if (line.StartsWith('<'))
            {
                inBlock = !line.Equals("<connection>", StringComparison.OrdinalIgnoreCase);
                yield return line;
                continue;
            }
            if (!inBlock)
                yield return line;
        }
    }

    private static string FirstWord(string line)
    {
        var i = line.IndexOfAny([' ', '\t']);
        return (i < 0 ? line : line[..i]).ToLowerInvariant();
    }

    private static string? FirstNonEmpty(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    private static string HostForUri(string host) => host.Contains(':') && !host.StartsWith('[') ? $"[{host}]" : host;

    private static string Esc(string? value) => Uri.EscapeDataString(value ?? string.Empty);
}
