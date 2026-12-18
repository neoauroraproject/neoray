using System.Text;
using System.Text.Json;
using Neoray.Protocols.Models;

namespace Neoray.Protocols.Parsing;

/// <summary>
/// Parses common proxy share links into <see cref="ProxyProfile"/> instances.
/// </summary>
public static class ShareLinkParser
{
    private static readonly string[] KnownSchemes =
    [
        "vmess://",
        "vless://",
        "ss://",
        "trojan://",
        "hysteria2://",
        "hy2://",
        "hysteria://",
        "tuic://",
        "socks5://",
        "socks://",
        "wireguard://",
        "anytls://",
        "naive://",
        "naive+https://",
        "naive+quic://",
        "openvpn://",
        "ovpn://",
        "l2tp://",
        "ikev2://",
        "sstp://",
        "pptp://",
        "http://",
        "https://",
    ];

    /// <summary>
    /// Parses a single share link. Returns null when the input is not a recognized link.
    /// </summary>
    public static ProxyProfile? Parse(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return null;

        var link = input.Trim();
        if (link.Length == 0)
            return null;

        // Strip BOM / zero-width spaces sometimes pasted from web UIs.
        link = link.Trim('\uFEFF', '\u200B', '\u200C', '\u200D');

        // One link is one line. Several lines are a list (ParseMany); taking them as one link
        // puts every following link into the first one's #name.
        if (link.IndexOfAny(['\n', '\r']) >= 0)
            return null;

        try
        {
            if (StartsWithScheme(link, "vmess://"))
                return ParseVmess(link);
            if (StartsWithScheme(link, "vless://"))
                return ParseUserInfoUri(link, ProtocolType.VLESS, "vless://");
            if (StartsWithScheme(link, "ss://"))
                return ParseShadowsocks(link);
            if (StartsWithScheme(link, "trojan://"))
                return ParseUserInfoUri(link, ProtocolType.Trojan, "trojan://");
            if (StartsWithScheme(link, "hysteria2://") || StartsWithScheme(link, "hy2://"))
                return ParseHysteria2(link);
            if (StartsWithScheme(link, "hysteria://"))
                return ParseHysteria(link);
            if (StartsWithScheme(link, "tuic://"))
                return ParseTuic(link);
            if (StartsWithScheme(link, "socks5://") || StartsWithScheme(link, "socks://"))
                return ParseSocks(link);
            if (StartsWithScheme(link, "wireguard://"))
                return ParseWireGuard(link);
            if (StartsWithScheme(link, "anytls://"))
                return ParseUserInfoUri(link, ProtocolType.Anytls, "anytls://");
            if (StartsWithScheme(link, "naive://") || StartsWithScheme(link, "naive+https://") || StartsWithScheme(link, "naive+quic://"))
                return ParseNaive(link);
            foreach (var scheme in VpnConfigParser.Schemes)
            {
                if (StartsWithScheme(link, scheme))
                    return VpnConfigParser.ParseLink(link);
            }
            if (StartsWithScheme(link, "http://") || StartsWithScheme(link, "https://"))
                return ParseHttpProxy(link);
        }
        catch
        {
            return null;
        }

        return null;
    }

    /// <summary>
    /// Parses one or many share links from plain text or a Base64-encoded list of links
    /// (typical subscription body).
    /// </summary>
    public static List<ProxyProfile> ParseMany(string? input)
    {
        var results = new List<ProxyProfile>();
        if (string.IsNullOrWhiteSpace(input))
            return results;

        var text = input.Trim().Trim('\uFEFF');

        // Single link fast-path, only for one line: a plain-text list starting with a valid link
        // would otherwise parse as ONE link whose #name swallows every following line.
        if (text.IndexOfAny(['\n', '\r']) < 0)
        {
            var single = Parse(text);
            if (single is not null)
            {
                results.Add(single);
                return results;
            }
        }

        // Try Base64-wrapped subscription body first when it does not look like plain links.
        if (!LooksLikeShareLinkList(text) && UriQueryHelper.TryDecodeBase64String(text, out var decoded))
        {
            AppendFromLines(decoded, results);
            if (results.Count > 0)
                return results;
        }

        AppendFromLines(text, results);
        return results;
    }

    private static void AppendFromLines(string text, List<ProxyProfile> results)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rawLine in SplitLines(text))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith("//"))
                continue;

            // Some subscriptions put multiple links separated by spaces on one line.
            foreach (var token in TokenizePossibleLinks(line))
            {
                var profile = Parse(token);
                if (profile is null)
                    continue;

                var key = profile.RawShareLink ?? token;
                if (!seen.Add(key))
                    continue;

                results.Add(profile);
            }
        }
    }

    private static IEnumerable<string> SplitLines(string text)
    {
        using var reader = new StringReader(text);
        string? line;
        while ((line = reader.ReadLine()) is not null)
            yield return line;
    }

    private static IEnumerable<string> TokenizePossibleLinks(string line)
    {
        if (ContainsScheme(line) && line.Contains(' ', StringComparison.Ordinal))
        {
            foreach (var part in line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (ContainsScheme(part))
                    yield return part;
            }

            yield break;
        }

        yield return line;
    }

    private static bool LooksLikeShareLinkList(string text)
    {
        foreach (var line in SplitLines(text))
        {
            var t = line.Trim();
            if (t.Length == 0 || t.StartsWith('#'))
                continue;
            return ContainsScheme(t);
        }

        return false;
    }

    private static bool ContainsScheme(string text)
    {
        foreach (var scheme in KnownSchemes)
        {
            if (text.Contains(scheme, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static bool StartsWithScheme(string link, string scheme) =>
        link.StartsWith(scheme, StringComparison.OrdinalIgnoreCase);

    // ── VMess ──────────────────────────────────────────────────────────────

    private static ProxyProfile? ParseVmess(string link)
    {
        var payload = link["vmess://".Length..].Trim();
        var hash = payload.IndexOf('#');
        string? fragmentName = null;
        if (hash >= 0)
        {
            fragmentName = UriQueryHelper.DecodeFragment(payload[hash..]);
            payload = payload[..hash];
        }

        if (!UriQueryHelper.TryDecodeBase64String(payload, out var json))
            return null;

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var address = GetJsonString(root, "add", "address", "host") ?? string.Empty;
        var portText = GetJsonString(root, "port") ?? "0";
        if (!int.TryParse(portText, out var port) || port is <= 0 or > 65535)
            return null;

        var name = fragmentName;
        if (string.IsNullOrWhiteSpace(name))
            name = GetJsonString(root, "ps", "remark", "name") ?? address;

        var network = GetJsonString(root, "net", "network", "type");
        var security = GetJsonString(root, "tls", "security");
        if (string.IsNullOrEmpty(security) || security.Equals("0", StringComparison.OrdinalIgnoreCase))
            security = "none";

        var path = GetJsonString(root, "path");
        var host = GetJsonString(root, "host");
        var serviceName = network is not null && network.Equals("grpc", StringComparison.OrdinalIgnoreCase)
            ? path
            : null;

        return new ProxyProfile
        {
            Name = name.Trim(),
            Type = ProtocolType.VMess,
            Address = address,
            Port = port,
            Uuid = GetJsonString(root, "id", "uuid"),
            Encryption = GetJsonString(root, "scy", "security", "encrypt") ?? "auto",
            Network = network ?? "tcp",
            Security = security,
            Sni = GetJsonString(root, "sni", "peer"),
            Fp = GetJsonString(root, "fp", "fingerprint"),
            Alpn = GetJsonString(root, "alpn"),
            Path = path,
            Host = host,
            ServiceName = serviceName,
            ExtraJson = BuildVmessExtra(root),
            RawShareLink = link,
        };
    }

    private static string? BuildVmessExtra(JsonElement root)
    {
        var bag = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        TryAddJson(bag, root, "aid");
        TryAddJson(bag, root, "type");
        TryAddJson(bag, root, "v");
        TryAddJson(bag, root, "insecure");
        TryAddJson(bag, root, "allowInsecure");
        return bag.Count == 0 ? null : DictToJson(bag);
    }

    // ── Shadowsocks ────────────────────────────────────────────────────────

    private static ProxyProfile? ParseShadowsocks(string link)
    {
        var rest = link["ss://".Length..];
        var name = string.Empty;
        var hash = rest.IndexOf('#');
        if (hash >= 0)
        {
            name = UriQueryHelper.DecodeFragment(rest[hash..]);
            rest = rest[..hash];
        }

        string userInfo;
        string hostPort;
        Dictionary<string, string> query;

        var at = FindUserInfoAt(rest);
        if (at >= 0)
        {
            // SIP002: ss://BASE64(method:password)@host:port?plugin=...
            // or ss://method:password@host:port
            userInfo = rest[..at];
            var after = rest[(at + 1)..];
            var q = after.IndexOf('?');
            if (q >= 0)
            {
                hostPort = after[..q];
                query = UriQueryHelper.ParseQuery(after[q..]);
            }
            else
            {
                hostPort = after;
                query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }

            if (UriQueryHelper.TryDecodeBase64String(userInfo, out var decodedUser))
                userInfo = decodedUser;
            else
                userInfo = UriQueryHelper.UrlDecode(userInfo);
        }
        else
        {
            // Legacy: ss://BASE64(method:password@host:port)
            var q = rest.IndexOf('?');
            var b64 = q >= 0 ? rest[..q] : rest;
            query = q >= 0
                ? UriQueryHelper.ParseQuery(rest[q..])
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            if (!UriQueryHelper.TryDecodeBase64String(b64, out var decoded))
                return null;

            var legacyAt = FindUserInfoAt(decoded);
            if (legacyAt < 0)
                return null;

            userInfo = decoded[..legacyAt];
            hostPort = decoded[(legacyAt + 1)..];
        }

        // SIP002 puts a "/" before the query ("host:port/?plugin=..."); it is not part of the port.
        if (!UriQueryHelper.TrySplitHostPort(hostPort.TrimEnd('/'), out var host, out var port))
            return null;

        SplitMethodPassword(userInfo, out var method, out var password);

        if (string.IsNullOrWhiteSpace(name))
            name = host;

        var profile = new ProxyProfile
        {
            Name = name,
            Type = ProtocolType.Shadowsocks,
            Address = host,
            Port = port,
            Password = password,
            Encryption = method,
            ExtraJson = UriQueryHelper.ToExtraJson(query, "plugin"),
            RawShareLink = link,
        };

        var plugin = UriQueryHelper.Get(query, "plugin");
        if (!string.IsNullOrEmpty(plugin))
            profile.ExtraJson = MergeExtra(profile.ExtraJson, "plugin", plugin);

        return profile;
    }

    private static void SplitMethodPassword(string userInfo, out string method, out string password)
    {
        method = string.Empty;
        password = string.Empty;

        // method:password — password may contain ':'
        var colon = userInfo.IndexOf(':');
        if (colon < 0)
        {
            password = userInfo;
            return;
        }

        method = userInfo[..colon];
        password = userInfo[(colon + 1)..];
    }

    // ── Generic userinfo URI (vless / trojan / anytls) ─────────────────────

    private static ProxyProfile? ParseUserInfoUri(string link, ProtocolType type, string scheme)
    {
        if (!TryParseAuthorityUri(link, scheme, out var userInfo, out var host, out var port, out var query, out var fragment))
            return null;

        var name = string.IsNullOrWhiteSpace(fragment) ? host : fragment;
        var uuidOrPassword = UriQueryHelper.UrlDecode(userInfo);

        string? uuid = null;
        string? password = null;
        string? username = null;

        if (type == ProtocolType.VLESS)
        {
            uuid = uuidOrPassword;
        }
        else if (type == ProtocolType.Trojan || type == ProtocolType.Anytls)
        {
            password = uuidOrPassword;
        }
        else
        {
            password = uuidOrPassword;
        }

        var network = UriQueryHelper.GetAny(query, "type", "network", "transport") ?? "tcp";
        var security = UriQueryHelper.GetAny(query, "security", "tls") ?? "none";
        var path = UriQueryHelper.GetAny(query, "path", "serviceName");
        var hostHeader = UriQueryHelper.GetAny(query, "host", "authority");
        var serviceName = UriQueryHelper.Get(query, "serviceName")
            ?? (network.Equals("grpc", StringComparison.OrdinalIgnoreCase) ? path : null);

        var consumed = new[]
        {
            "type", "network", "transport", "security", "tls", "encryption", "flow",
            "sni", "peer", "fp", "fingerprint", "alpn", "pbk", "publicKey", "public-key",
            "sid", "shortId", "short-id", "spx", "spiderX", "path", "host", "authority",
            "serviceName",
            // headerType (tcp http camouflage, kcp header) and mode (grpc multi, xhttp mode) stay in
            // ExtraJson: the config builders read them from there.
        };

        return new ProxyProfile
        {
            Name = name,
            Type = type,
            Address = host,
            Port = port,
            Uuid = uuid,
            Password = password,
            Username = username,
            Encryption = UriQueryHelper.Get(query, "encryption"),
            Flow = UriQueryHelper.Get(query, "flow"),
            Network = network,
            Security = security,
            Sni = UriQueryHelper.GetAny(query, "sni", "peer"),
            Fp = UriQueryHelper.GetAny(query, "fp", "fingerprint"),
            Alpn = UriQueryHelper.Get(query, "alpn"),
            PublicKey = UriQueryHelper.GetAny(query, "pbk", "publicKey", "public-key"),
            ShortId = UriQueryHelper.GetAny(query, "sid", "shortId", "short-id"),
            SpiderX = UriQueryHelper.GetAny(query, "spx", "spiderX"),
            Path = path,
            Host = hostHeader,
            ServiceName = serviceName,
            ExtraJson = UriQueryHelper.ToExtraJson(query, consumed),
            RawShareLink = link,
        };
    }

    // ── Hysteria2 ──────────────────────────────────────────────────────────

    private static ProxyProfile? ParseHysteria2(string link)
    {
        var scheme = StartsWithScheme(link, "hy2://") ? "hy2://" : "hysteria2://";
        if (!TryParseAuthorityUri(link, scheme, out var userInfo, out var host, out var port, out var query, out var fragment))
            return null;

        var name = string.IsNullOrWhiteSpace(fragment) ? host : fragment;
        var password = UriQueryHelper.UrlDecode(userInfo);

        // Some links use auth in query instead of userinfo.
        if (string.IsNullOrEmpty(password))
            password = UriQueryHelper.GetAny(query, "auth", "password") ?? string.Empty;

        var consumed = new[]
        {
            "sni", "peer", "insecure", "allowInsecure", "obfs", "obfs-password", "obfsPassword",
            "pinSHA256", "alpn", "auth", "password",
        };

        return new ProxyProfile
        {
            Name = name,
            Type = ProtocolType.Hysteria2,
            Address = host,
            Port = port,
            Password = password,
            Sni = UriQueryHelper.GetAny(query, "sni", "peer"),
            Alpn = UriQueryHelper.Get(query, "alpn"),
            Security = "tls",
            ExtraJson = UriQueryHelper.ToExtraJson(query, consumed),
            RawShareLink = link,
        }.Also(p =>
        {
            var insecure = UriQueryHelper.GetAny(query, "insecure", "allowInsecure");
            var obfs = UriQueryHelper.Get(query, "obfs");
            var obfsPassword = UriQueryHelper.GetAny(query, "obfs-password", "obfsPassword");
            p.ExtraJson = MergeExtras(p.ExtraJson,
                ("insecure", insecure),
                ("obfs", obfs),
                ("obfs-password", obfsPassword));
        });
    }

    // ── Hysteria 1 ─────────────────────────────────────────────────────────

    private static ProxyProfile? ParseHysteria(string link)
    {
        // hysteria://host:port?auth=...&peer=...#name  (userinfo optional)
        var rest = link["hysteria://".Length..];
        var fragment = string.Empty;
        var hash = rest.IndexOf('#');
        if (hash >= 0)
        {
            fragment = UriQueryHelper.DecodeFragment(rest[hash..]);
            rest = rest[..hash];
        }

        string hostPort;
        string userInfo = string.Empty;
        var at = FindUserInfoAt(rest);
        Dictionary<string, string> query;

        if (at >= 0)
        {
            userInfo = rest[..at];
            var after = rest[(at + 1)..];
            var q = after.IndexOf('?');
            if (q >= 0)
            {
                hostPort = after[..q];
                query = UriQueryHelper.ParseQuery(after[q..]);
            }
            else
            {
                hostPort = after;
                query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }
        }
        else
        {
            var q = rest.IndexOf('?');
            if (q >= 0)
            {
                hostPort = rest[..q];
                query = UriQueryHelper.ParseQuery(rest[q..]);
            }
            else
            {
                hostPort = rest;
                query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }
        }

        if (!UriQueryHelper.TrySplitHostPort(hostPort, out var host, out var port))
            return null;

        var auth = !string.IsNullOrEmpty(userInfo)
            ? UriQueryHelper.UrlDecode(userInfo)
            : UriQueryHelper.GetAny(query, "auth", "auth_str", "password") ?? string.Empty;

        var name = string.IsNullOrWhiteSpace(fragment) ? host : fragment;

        return new ProxyProfile
        {
            Name = name,
            Type = ProtocolType.Hysteria,
            Address = host,
            Port = port,
            Password = auth,
            Sni = UriQueryHelper.GetAny(query, "peer", "sni"),
            Alpn = UriQueryHelper.Get(query, "alpn"),
            Security = "tls",
            ExtraJson = UriQueryHelper.ToExtraJson(query,
                "auth", "auth_str", "password", "peer", "sni", "alpn"),
            RawShareLink = link,
        }.Also(p =>
        {
            p.ExtraJson = MergeExtras(p.ExtraJson,
                ("upmbps", UriQueryHelper.GetAny(query, "upmbps", "up")),
                ("downmbps", UriQueryHelper.GetAny(query, "downmbps", "down")),
                ("insecure", UriQueryHelper.GetAny(query, "insecure", "allowInsecure")),
                ("obfs", UriQueryHelper.Get(query, "obfs")),
                ("obfsParam", UriQueryHelper.GetAny(query, "obfsParam", "obfs-password")));
        });
    }

    // ── TUIC ───────────────────────────────────────────────────────────────

    private static ProxyProfile? ParseTuic(string link)
    {
        if (!TryParseAuthorityUri(link, "tuic://", out var userInfo, out var host, out var port, out var query, out var fragment))
            return null;

        var name = string.IsNullOrWhiteSpace(fragment) ? host : fragment;
        var decoded = UriQueryHelper.UrlDecode(userInfo);

        string? uuid = null;
        string? password = null;

        var colon = decoded.IndexOf(':');
        if (colon >= 0)
        {
            uuid = decoded[..colon];
            password = decoded[(colon + 1)..];
        }
        else
        {
            uuid = decoded;
            password = UriQueryHelper.GetAny(query, "password", "pass");
        }

        return new ProxyProfile
        {
            Name = name,
            Type = ProtocolType.TUIC,
            Address = host,
            Port = port,
            Uuid = uuid,
            Password = password,
            Sni = UriQueryHelper.GetAny(query, "sni", "peer"),
            Alpn = UriQueryHelper.Get(query, "alpn"),
            Security = "tls",
            ExtraJson = UriQueryHelper.ToExtraJson(query,
                "sni", "peer", "alpn", "password", "pass",
                "congestion_control", "congestion-control", "udp_relay_mode", "udp-relay-mode",
                "allow_insecure", "allowInsecure", "insecure"),
            RawShareLink = link,
        }.Also(p =>
        {
            p.ExtraJson = MergeExtras(p.ExtraJson,
                ("congestion_control", UriQueryHelper.GetAny(query, "congestion_control", "congestion-control")),
                ("udp_relay_mode", UriQueryHelper.GetAny(query, "udp_relay_mode", "udp-relay-mode")),
                ("allow_insecure", UriQueryHelper.GetAny(query, "allow_insecure", "allowInsecure", "insecure")));
        });
    }

    // ── SOCKS ──────────────────────────────────────────────────────────────

    private static ProxyProfile? ParseSocks(string link)
    {
        var scheme = StartsWithScheme(link, "socks5://") ? "socks5://" : "socks://";
        var rest = link[scheme.Length..];

        var fragment = string.Empty;
        var hash = rest.IndexOf('#');
        if (hash >= 0)
        {
            fragment = UriQueryHelper.DecodeFragment(rest[hash..]);
            rest = rest[..hash];
        }

        // socks://BASE64(user:pass@host:port) or socks5://user:pass@host:port
        string userInfo = string.Empty;
        string hostPort;
        Dictionary<string, string> query = new(StringComparer.OrdinalIgnoreCase);

        if (!rest.Contains('@') && !rest.Contains(':') && UriQueryHelper.TryDecodeBase64String(rest, out var decoded))
        {
            rest = decoded;
        }

        var at = FindUserInfoAt(rest);
        if (at >= 0)
        {
            userInfo = rest[..at];
            if (UriQueryHelper.TryDecodeBase64String(userInfo, out var decodedUser))
                userInfo = decodedUser;
            else
                userInfo = UriQueryHelper.UrlDecode(userInfo);

            var after = rest[(at + 1)..];
            var q = after.IndexOf('?');
            if (q >= 0)
            {
                hostPort = after[..q];
                query = UriQueryHelper.ParseQuery(after[q..]);
            }
            else
            {
                hostPort = after;
            }
        }
        else
        {
            var q = rest.IndexOf('?');
            if (q >= 0)
            {
                hostPort = rest[..q];
                query = UriQueryHelper.ParseQuery(rest[q..]);
            }
            else
            {
                hostPort = rest;
            }
        }

        if (!UriQueryHelper.TrySplitHostPort(hostPort, out var host, out var port))
            return null;

        string? username = null;
        string? password = null;
        if (!string.IsNullOrEmpty(userInfo))
        {
            var colon = userInfo.IndexOf(':');
            if (colon >= 0)
            {
                username = userInfo[..colon];
                password = userInfo[(colon + 1)..];
            }
            else
            {
                username = userInfo;
            }
        }

        var name = string.IsNullOrWhiteSpace(fragment) ? host : fragment;

        return new ProxyProfile
        {
            Name = name,
            Type = ProtocolType.Socks,
            Address = host,
            Port = port,
            Username = username,
            Password = password,
            ExtraJson = UriQueryHelper.ToExtraJson(query),
            RawShareLink = link,
        };
    }

    // ── WireGuard (basic) ──────────────────────────────────────────────────

    private static ProxyProfile? ParseWireGuard(string link)
    {
        // wireguard://privateKey@host:port?publickey=...&address=...&mtu=...#name
        if (!TryParseAuthorityUri(link, "wireguard://", out var userInfo, out var host, out var port, out var query, out var fragment))
        {
            // Alternate: wireguard://host:port?... without private key in userinfo
            var rest = link["wireguard://".Length..];
            var hash = rest.IndexOf('#');
            var frag = string.Empty;
            if (hash >= 0)
            {
                frag = UriQueryHelper.DecodeFragment(rest[hash..]);
                rest = rest[..hash];
            }

            var q = rest.IndexOf('?');
            string hostPort;
            if (q >= 0)
            {
                hostPort = rest[..q];
                query = UriQueryHelper.ParseQuery(rest[q..]);
            }
            else
            {
                hostPort = rest;
                query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }

            if (!UriQueryHelper.TrySplitHostPort(hostPort, out host, out port))
                return null;

            userInfo = UriQueryHelper.GetAny(query, "privatekey", "privateKey", "private-key") ?? string.Empty;
            fragment = frag;
        }

        var name = string.IsNullOrWhiteSpace(fragment) ? host : fragment;
        var privateKey = UriQueryHelper.UrlDecode(userInfo);

        return new ProxyProfile
        {
            Name = name,
            Type = ProtocolType.WireGuard,
            Address = host,
            Port = port,
            Password = privateKey, // private key stored in Password
            PublicKey = UriQueryHelper.GetAny(query, "publickey", "publicKey", "public-key", "peer"),
            ExtraJson = UriQueryHelper.ToExtraJson(query,
                "publickey", "publicKey", "public-key", "peer",
                "privatekey", "privateKey", "private-key",
                "address", "mtu", "reserved", "keepalive", "presharedkey", "preshared-key"),
            RawShareLink = link,
        }.Also(p =>
        {
            p.ExtraJson = MergeExtras(p.ExtraJson,
                ("address", UriQueryHelper.GetAny(query, "address", "ip")),
                ("mtu", UriQueryHelper.Get(query, "mtu")),
                ("reserved", UriQueryHelper.Get(query, "reserved")),
                ("keepalive", UriQueryHelper.GetAny(query, "keepalive", "persistentkeepalive")),
                ("presharedkey", UriQueryHelper.GetAny(query, "presharedkey", "preshared-key", "psk")));
        });
    }

    // ── Naive ──────────────────────────────────────────────────────────────

    private static ProxyProfile? ParseNaive(string link)
    {
        // naive://https://user:pass@host:port
        // naive+https://user:pass@host:port
        // naive+quic://user:pass@host:port
        string transport = "https";
        string rest;

        if (StartsWithScheme(link, "naive+quic://"))
        {
            transport = "quic";
            rest = link["naive+quic://".Length..];
        }
        else if (StartsWithScheme(link, "naive+https://"))
        {
            transport = "https";
            rest = link["naive+https://".Length..];
        }
        else
        {
            rest = link["naive://".Length..];
            if (rest.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                transport = "https";
                rest = rest["https://".Length..];
            }
            else if (rest.StartsWith("quic://", StringComparison.OrdinalIgnoreCase))
            {
                transport = "quic";
                rest = rest["quic://".Length..];
            }
        }

        var fragment = string.Empty;
        var hash = rest.IndexOf('#');
        if (hash >= 0)
        {
            fragment = UriQueryHelper.DecodeFragment(rest[hash..]);
            rest = rest[..hash];
        }

        Dictionary<string, string> query = new(StringComparer.OrdinalIgnoreCase);
        var q = rest.IndexOf('?');
        if (q >= 0)
        {
            query = UriQueryHelper.ParseQuery(rest[q..]);
            rest = rest[..q];
        }

        string userInfo = string.Empty;
        var at = FindUserInfoAt(rest);
        string hostPort;
        if (at >= 0)
        {
            userInfo = UriQueryHelper.UrlDecode(rest[..at]);
            hostPort = rest[(at + 1)..];
        }
        else
        {
            hostPort = rest;
        }

        // Default port 443 when omitted.
        string host;
        int port;
        if (!UriQueryHelper.TrySplitHostPort(hostPort, out host, out port))
        {
            if (string.IsNullOrWhiteSpace(hostPort))
                return null;
            host = hostPort.Trim();
            port = 443;
        }

        string? username = null;
        string? password = null;
        if (!string.IsNullOrEmpty(userInfo))
        {
            var colon = userInfo.IndexOf(':');
            if (colon >= 0)
            {
                username = userInfo[..colon];
                password = userInfo[(colon + 1)..];
            }
            else
            {
                username = userInfo;
            }
        }

        var name = string.IsNullOrWhiteSpace(fragment) ? host : fragment;

        return new ProxyProfile
        {
            Name = name,
            Type = ProtocolType.Naive,
            Address = host,
            Port = port,
            Username = username,
            Password = password,
            Network = transport,
            Security = "tls",
            ExtraJson = UriQueryHelper.ToExtraJson(query),
            RawShareLink = link,
        };
    }

    // ── HTTP proxy share (optional) ────────────────────────────────────────

    private static ProxyProfile? ParseHttpProxy(string link)
    {
        // Only treat as HTTP proxy when userinfo is present (avoid mistaking normal URLs).
        if (!Uri.TryCreate(link, UriKind.Absolute, out var uri))
            return null;

        if (string.IsNullOrEmpty(uri.UserInfo))
            return null;

        if (uri.Port <= 0)
            return null;

        string? username = null;
        string? password = null;
        var userInfo = Uri.UnescapeDataString(uri.UserInfo);
        var colon = userInfo.IndexOf(':');
        if (colon >= 0)
        {
            username = userInfo[..colon];
            password = userInfo[(colon + 1)..];
        }
        else
        {
            username = userInfo;
        }

        var name = UriQueryHelper.DecodeFragment(uri.Fragment);
        if (string.IsNullOrWhiteSpace(name))
            name = uri.Host;

        return new ProxyProfile
        {
            Name = name,
            Type = ProtocolType.Http,
            Address = uri.Host,
            Port = uri.Port,
            Username = username,
            Password = password,
            RawShareLink = link,
        };
    }

    // ── Shared URI helpers ─────────────────────────────────────────────────

    private static bool TryParseAuthorityUri(
        string link,
        string scheme,
        out string userInfo,
        out string host,
        out int port,
        out Dictionary<string, string> query,
        out string fragment)
    {
        userInfo = string.Empty;
        host = string.Empty;
        port = 0;
        query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        fragment = string.Empty;

        if (!StartsWithScheme(link, scheme))
            return false;

        var rest = link[scheme.Length..];
        var hash = rest.IndexOf('#');
        if (hash >= 0)
        {
            fragment = UriQueryHelper.DecodeFragment(rest[hash..]);
            rest = rest[..hash];
        }

        var at = FindUserInfoAt(rest);
        string afterAuth;
        if (at >= 0)
        {
            userInfo = rest[..at];
            afterAuth = rest[(at + 1)..];
        }
        else
        {
            afterAuth = rest;
        }

        var q = afterAuth.IndexOf('?');
        string hostPort;
        if (q >= 0)
        {
            hostPort = afterAuth[..q];
            query = UriQueryHelper.ParseQuery(afterAuth[q..]);
        }
        else
        {
            hostPort = afterAuth;
        }

        return UriQueryHelper.TrySplitHostPort(hostPort, out host, out port);
    }

    /// <summary>
    /// Finds the '@' that separates userinfo from host, ignoring '@' inside percent-encoding edge cases.
    /// Uses the last '@' which is standard for URIs.
    /// </summary>
    private static int FindUserInfoAt(string value) => value.LastIndexOf('@');

    private static string? GetJsonString(JsonElement root, params string[] names)
    {
        foreach (var name in names)
        {
            if (!root.TryGetProperty(name, out var prop))
                continue;

            switch (prop.ValueKind)
            {
                case JsonValueKind.String:
                    return prop.GetString();
                case JsonValueKind.Number:
                    return prop.ToString();
                case JsonValueKind.True:
                    return "true";
                case JsonValueKind.False:
                    return "false";
            }
        }

        return null;
    }

    private static void TryAddJson(Dictionary<string, string> bag, JsonElement root, string name)
    {
        var value = GetJsonString(root, name);
        if (!string.IsNullOrEmpty(value))
            bag[name] = value;
    }

    private static string DictToJson(Dictionary<string, string> bag)
    {
        var sb = new StringBuilder();
        sb.Append('{');
        var first = true;
        foreach (var (k, v) in bag)
        {
            if (!first) sb.Append(',');
            first = false;
            sb.Append('"').Append(Escape(k)).Append("\":\"").Append(Escape(v)).Append('"');
        }

        sb.Append('}');
        return sb.ToString();
    }

    private static string? MergeExtra(string? existing, string key, string value)
    {
        return MergeExtras(existing, (key, value));
    }

    private static string? MergeExtras(string? existing, params (string? Key, string? Value)[] pairs)
    {
        var bag = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(existing))
        {
            try
            {
                using var doc = JsonDocument.Parse(existing);
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    var v = prop.Value.ValueKind == JsonValueKind.String
                        ? prop.Value.GetString()
                        : prop.Value.ToString();
                    if (!string.IsNullOrEmpty(v))
                        bag[prop.Name] = v!;
                }
            }
            catch (JsonException)
            {
                // ignore corrupt existing
            }
        }

        foreach (var (key, value) in pairs)
        {
            if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(value))
                continue;
            bag[key] = value;
        }

        return bag.Count == 0 ? null : DictToJson(bag);
    }

    private static string Escape(string value) =>
        value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal);

    private static T Also<T>(this T value, Action<T> action)
    {
        action(value);
        return value;
    }
}
