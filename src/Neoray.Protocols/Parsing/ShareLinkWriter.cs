using System.Text;
using System.Text.Json.Nodes;
using Neoray.Protocols.Models;

namespace Neoray.Protocols.Parsing;

/// <summary>
/// Turns an (edited) <see cref="ProxyProfile"/> back into a share link.
/// The original link is used as the base, so parameters Neoray does not model
/// (headerType, mode, obfs, plugin …) survive an edit untouched.
/// </summary>
public static class ShareLinkWriter
{
    /// <summary>Link to share: the stored one, or a freshly written one when there is none.</summary>
    public static string? ShareLink(ProxyProfile profile) =>
        !string.IsNullOrWhiteSpace(profile.RawShareLink) ? profile.RawShareLink : Write(profile);

    /// <summary>Writes a link reflecting every field of <paramref name="p"/>; null if the protocol can't be written.</summary>
    public static string? Write(ProxyProfile p)
    {
        ArgumentNullException.ThrowIfNull(p);
        return p.Type switch
        {
            ProtocolType.VMess => WriteVmess(p),
            ProtocolType.Shadowsocks => WriteShadowsocks(p),
            ProtocolType.VLESS => WriteUri(p, "vless", Esc(p.Uuid), StreamParams),
            ProtocolType.Trojan => WriteUri(p, "trojan", Esc(p.Password), StreamParams),
            ProtocolType.Anytls => WriteUri(p, "anytls", Esc(p.Password), TlsParams),
            ProtocolType.Hysteria2 => WriteUri(p, "hy2", Esc(p.Password), TlsParams),
            ProtocolType.TUIC => WriteUri(p, "tuic", $"{Esc(p.Uuid)}:{Esc(p.Password)}", TlsParams),
            ProtocolType.OpenVPN => VpnConfigParser.WriteOpenVpnLink(p),
            ProtocolType.L2TP or ProtocolType.IKEv2 or ProtocolType.SSTP or ProtocolType.PPTP => VpnConfigParser.WriteWindowsVpnLink(p),
            _ when string.IsNullOrWhiteSpace(p.RawShareLink) => WriteFresh(p),
            _ => PatchEndpoint(p),
        };
    }

    // ── URI-style links ────────────────────────────────────────────────────

    private static void StreamParams(ProxyProfile p, LinkQuery q)
    {
        var network = string.IsNullOrWhiteSpace(p.Network) ? "tcp" : p.Network!;
        var grpc = network.Equals("grpc", StringComparison.OrdinalIgnoreCase);
        q.Set("type", network, "network", "transport");
        q.Set("security", string.IsNullOrWhiteSpace(p.Security) ? "none" : p.Security, "tls");
        if (p.Type == ProtocolType.VLESS)
            q.Set("encryption", string.IsNullOrWhiteSpace(p.Encryption) ? "none" : p.Encryption);
        q.Set("flow", p.Flow);
        SetInsecure(p, q, "allowInsecure");
        q.Set("sni", p.Sni, "peer");
        q.Set("fp", p.Fp, "fingerprint");
        q.Set("alpn", p.Alpn);
        q.Set("pbk", p.PublicKey, "publicKey", "public-key");
        q.Set("sid", p.ShortId, "shortId", "short-id");
        q.Set("spx", p.SpiderX, "spiderX");
        q.Set("host", p.Host, "authority");
        if (grpc)
        {
            q.Set("serviceName", p.ServiceName ?? p.Path);
            q.Set("path", null);
        }
        else
        {
            q.Set("path", p.Path);
            q.Set("serviceName", null);
        }
    }

    private static void TlsParams(ProxyProfile p, LinkQuery q)
    {
        SetInsecure(p, q, p.Type == ProtocolType.TUIC ? "allow_insecure" : "insecure");
        q.Set("sni", p.Sni, "peer");
        q.Set("alpn", p.Alpn);
    }

    private static void SetInsecure(ProxyProfile p, LinkQuery q, string key) =>
        q.Set(key, ExtraJson.IsInsecure(p) ? "1" : null, ExtraJson.InsecureKeys);

    /// <summary>A server that never had a link (it came from a JSON config): the extras become its parameters.</summary>
    private static LinkQuery QueryFor(ProxyProfile p, string? stored)
    {
        var query = new LinkQuery(stored);
        if (string.IsNullOrWhiteSpace(p.RawShareLink))
        {
            foreach (var (key, value) in ExtraJson.Pairs(p))
                query.Set(key, value);
        }
        return query;
    }

    private static string? WriteFresh(ProxyProfile p)
    {
        var query = QueryFor(p, null);
        switch (p.Type)
        {
            case ProtocolType.Socks or ProtocolType.Http:
                var user = string.IsNullOrEmpty(p.Username) ? null : $"{Esc(p.Username)}:{Esc(p.Password)}";
                return Compose(p.Type == ProtocolType.Socks ? "socks5" : "http", user, p.Address, p.Port, null, query.ToString(), p.Name);
            case ProtocolType.WireGuard:
                query.Set("publickey", p.PublicKey);
                return Compose("wireguard", Esc(p.Password), p.Address, p.Port, null, query.ToString(), p.Name);
            case ProtocolType.Hysteria:
                TlsParams(p, query);
                query.Set("auth", p.Password);
                return Compose("hysteria", null, p.Address, p.Port, null, query.ToString(), p.Name);
            default:
                return null;
        }
    }

    private static string WriteUri(ProxyProfile p, string scheme, string userInfo, Action<ProxyProfile, LinkQuery> fill)
    {
        var parts = LinkParts.Parse(p.RawShareLink);
        var query = QueryFor(p, parts.Query);
        fill(p, query);
        return Compose(scheme, userInfo, p.Address, p.Port, parts.Path, query.ToString(), p.Name);
    }

    /// <summary>Protocols without a full writer: keep the stored link, update name and endpoint.</summary>
    private static string? PatchEndpoint(ProxyProfile p)
    {
        if (string.IsNullOrWhiteSpace(p.RawShareLink))
            return null;
        var parts = LinkParts.Parse(p.RawShareLink);
        if (parts.Scheme is null)
            return p.RawShareLink;
        return Compose(parts.Scheme, parts.UserInfo, p.Address, p.Port, parts.Path, parts.Query, p.Name);
    }

    private static string Compose(string scheme, string? userInfo, string host, int port, string? path, string? query, string? name)
    {
        var sb = new StringBuilder(scheme).Append("://");
        if (!string.IsNullOrEmpty(userInfo))
            sb.Append(userInfo).Append('@');
        sb.Append(host.Contains(':') && !host.StartsWith('[') ? $"[{host}]" : host).Append(':').Append(port);
        if (!string.IsNullOrEmpty(path))
            sb.Append(path);
        if (!string.IsNullOrEmpty(query))
            sb.Append('?').Append(query);
        if (!string.IsNullOrWhiteSpace(name))
            sb.Append('#').Append(Uri.EscapeDataString(name));
        return sb.ToString();
    }

    private static string Esc(string? value) => Uri.EscapeDataString(value ?? string.Empty);

    // ── VMess (base64 JSON) ────────────────────────────────────────────────

    private static string WriteVmess(ProxyProfile p)
    {
        JsonObject obj;
        try
        {
            var raw = p.RawShareLink;
            obj = raw is not null && raw.StartsWith("vmess://", StringComparison.OrdinalIgnoreCase)
                  && UriQueryHelper.TryDecodeBase64String(raw["vmess://".Length..].Split('#')[0], out var json)
                ? JsonNode.Parse(json) as JsonObject ?? new JsonObject()
                : new JsonObject();
        }
        catch (System.Text.Json.JsonException)
        {
            obj = new JsonObject();
        }

        var network = string.IsNullOrWhiteSpace(p.Network) ? "tcp" : p.Network!;
        var grpc = network.Equals("grpc", StringComparison.OrdinalIgnoreCase);
        obj["v"] = "2";
        obj["ps"] = p.Name;
        obj["add"] = p.Address;
        obj["port"] = p.Port.ToString();
        obj["id"] = p.Uuid ?? string.Empty;
        obj["scy"] = string.IsNullOrWhiteSpace(p.Encryption) ? "auto" : p.Encryption;
        obj["net"] = network;
        obj["type"] ??= ExtraJson.Get(p, "headerType", "type") ?? "none";
        foreach (var key in ExtraJson.InsecureKeys)
            obj.Remove(key);
        if (ExtraJson.IsInsecure(p))
            obj["allowInsecure"] = "1";
        obj["host"] = p.Host ?? string.Empty;
        obj["path"] = (grpc ? p.ServiceName ?? p.Path : p.Path) ?? string.Empty;
        obj["tls"] = string.IsNullOrWhiteSpace(p.Security) || p.Security == "none" ? string.Empty : p.Security;
        obj["sni"] = p.Sni ?? string.Empty;
        obj["alpn"] = p.Alpn ?? string.Empty;
        obj["fp"] = p.Fp ?? string.Empty;
        obj.Remove("address");
        obj.Remove("network");
        obj.Remove("security");

        return "vmess://" + Convert.ToBase64String(Encoding.UTF8.GetBytes(obj.ToJsonString()));
    }

    // ── Shadowsocks (SIP002) ───────────────────────────────────────────────

    private static string WriteShadowsocks(ProxyProfile p)
    {
        var parts = LinkParts.Parse(p.RawShareLink);
        var user = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{p.Encryption}:{p.Password}"))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        // Legacy ss://BASE64(all) links have no '@'; their query (plugin) is still kept.
        return Compose("ss", user, p.Address, p.Port, parts.UserInfo is null ? null : parts.Path, QueryFor(p, parts.Query).ToString(), p.Name);
    }

    // ── helpers ────────────────────────────────────────────────────────────

    private readonly record struct LinkParts(string? Scheme, string? UserInfo, string? Path, string? Query)
    {
        public static LinkParts Parse(string? link)
        {
            if (string.IsNullOrWhiteSpace(link))
                return default;
            var s = link.Trim();
            var sep = s.IndexOf("://", StringComparison.Ordinal);
            if (sep <= 0)
                return default;
            var scheme = s[..sep];
            var rest = s[(sep + 3)..];
            var hash = rest.IndexOf('#');
            if (hash >= 0) rest = rest[..hash];
            string? query = null;
            var q = rest.IndexOf('?');
            if (q >= 0)
            {
                query = rest[(q + 1)..];
                rest = rest[..q];
            }

            string? userInfo = null;
            var at = rest.LastIndexOf('@');
            if (at >= 0)
            {
                userInfo = rest[..at];
                rest = rest[(at + 1)..];
            }

            string? path = null;
            var slash = rest.IndexOf('/');
            if (slash >= 0)
                path = rest[slash..];

            return new LinkParts(scheme, userInfo, path, query);
        }
    }

    /// <summary>Ordered query string that keeps unknown keys and their position.</summary>
    private sealed class LinkQuery
    {
        private readonly List<KeyValuePair<string, string>> _pairs = [];

        public LinkQuery(string? raw)
        {
            foreach (var part in (raw ?? string.Empty).Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var eq = part.IndexOf('=');
                var key = Uri.UnescapeDataString(eq >= 0 ? part[..eq] : part);
                var value = eq >= 0 ? Uri.UnescapeDataString(part[(eq + 1)..].Replace('+', ' ')) : string.Empty;
                _pairs.Add(new(key, value));
            }
        }

        public void Set(string key, string? value, params string[] aliases)
        {
            var index = _pairs.FindIndex(kv => kv.Key.Equals(key, StringComparison.OrdinalIgnoreCase)
                                               || aliases.Any(a => kv.Key.Equals(a, StringComparison.OrdinalIgnoreCase)));
            _pairs.RemoveAll(kv => kv.Key.Equals(key, StringComparison.OrdinalIgnoreCase)
                                   || aliases.Any(a => kv.Key.Equals(a, StringComparison.OrdinalIgnoreCase)));
            if (string.IsNullOrEmpty(value))
                return;
            var pair = new KeyValuePair<string, string>(key, value);
            if (index >= 0 && index <= _pairs.Count)
                _pairs.Insert(index, pair);
            else
                _pairs.Add(pair);
        }

        public override string ToString() =>
            string.Join('&', _pairs.Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));
    }
}
