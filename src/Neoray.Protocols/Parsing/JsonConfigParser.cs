using System.Text.Json;
using System.Text.Json.Nodes;
using Neoray.Protocols.Models;

namespace Neoray.Protocols.Parsing;

/// <summary>
/// Reads servers out of JSON: a whole Xray / V2Ray or sing-box config, a list of them (what panels
/// send v2rayN and v2rayNG as "Xray" or "Sing-box"), a single outbound, or a Shadowsocks (SIP008) list.
/// Only the servers are taken; routing, DNS and inbounds stay Neoray's own. Every server also gets a
/// normal share link, so it can be edited, shared and refreshed like any other.
/// </summary>
public static class JsonConfigParser
{
    private static readonly JsonDocumentOptions Relaxed = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static bool LooksLikeJson(string? text)
    {
        var t = (text ?? "").AsSpan().TrimStart().TrimStart('\uFEFF');
        return t.Length > 1 && t[0] is '{' or '[';
    }

    /// <param name="fallbackName">Name for a server the config leaves unnamed (its file's name).</param>
    public static List<ProxyProfile> Parse(string? text, string? fallbackName = null)
    {
        var found = new List<ProxyProfile>();
        if (!LooksLikeJson(text))
            return found;

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(text!.Trim().Trim('\uFEFF'), documentOptions: Relaxed);
        }
        catch (JsonException)
        {
            return found;
        }

        try
        {
            Collect(root, fallbackName, found);
        }
        catch (ArgumentException)
        {
            // An object with the same key twice: keep what was read before it.
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        return found.Select(Finish).Where(p => seen.Add(p.RawShareLink ?? p.Id)).ToList();
    }

    private static void Collect(JsonNode? node, string? fallbackName, List<ProxyProfile> found)
    {
        switch (node)
        {
            case JsonArray list:
                foreach (var item in list)
                    Collect(item, fallbackName, found);
                break;
            case JsonObject o when o["outbounds"] is JsonArray || o["outbound"] is JsonObject || o["endpoints"] is JsonArray:
                AddConfig(o, fallbackName, found);
                break;
            case JsonObject o when o["servers"] is JsonArray servers && Text(o, "protocol") is null:
                foreach (var s in servers.OfType<JsonObject>())
                    Add(FromSip008(s), found, fallbackName);
                break;
            case JsonObject o:
                Add(FromOutbound(o) ?? FromSip008(o), found, fallbackName);
                break;
        }
    }

    private static void AddConfig(JsonObject config, string? fallbackName, List<ProxyProfile> found)
    {
        var outbounds = new List<JsonObject>();
        if (config["outbound"] is JsonObject main)
            outbounds.Add(main);
        foreach (var key in new[] { "outbounds", "endpoints" })
        {
            if (config[key] is JsonArray list)
                outbounds.AddRange(list.OfType<JsonObject>());
        }

        var servers = outbounds.Select(FromOutbound).OfType<ProxyProfile>().ToList();
        // Panels put the server's name on the config itself; its outbound is just called "proxy".
        var title = Text(config, "remarks", "remark", "ps", "name");
        for (var i = 0; i < servers.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(title))
                servers[i].Name = servers.Count == 1 ? title.Trim() : $"{title.Trim()} {i + 1}";
            Add(servers[i], found, fallbackName);
        }
    }

    private static void Add(ProxyProfile? p, List<ProxyProfile> found, string? fallbackName)
    {
        if (p is null || string.IsNullOrWhiteSpace(p.Address) || p.Port is <= 0 or > 65535)
            return;
        if (string.IsNullOrWhiteSpace(p.Name))
            p.Name = string.IsNullOrWhiteSpace(fallbackName) ? p.Address : fallbackName;
        found.Add(p);
    }

    private static ProxyProfile Finish(ProxyProfile p)
    {
        if (ShareLinkWriter.Write(p) is not { } link)
            return p;
        // Read the link back, so the stored server is exactly what its link says.
        var final = ShareLinkParser.Parse(link);
        if (final is null)
            return p;
        final.Name = p.Name;
        return final;
    }

    private static ProxyProfile? FromOutbound(JsonObject o) =>
        Text(o, "protocol") is { } xray ? FromXray(o, xray.ToLowerInvariant())
        : Text(o, "type") is { } type ? FromSingBox(o, type.ToLowerInvariant())
        : null;

    // ── Xray / V2Ray ───────────────────────────────────────────────────────

    private static ProxyProfile? FromXray(JsonObject o, string protocol)
    {
        ProtocolType? type = protocol switch
        {
            "vless" => ProtocolType.VLESS,
            "vmess" => ProtocolType.VMess,
            "trojan" => ProtocolType.Trojan,
            "shadowsocks" => ProtocolType.Shadowsocks,
            "socks" => ProtocolType.Socks,
            "http" => ProtocolType.Http,
            "wireguard" => ProtocolType.WireGuard,
            "hysteria" or "hysteria2" => ProtocolType.Hysteria2,
            _ => null, // freedom, blackhole, dns, loopback…
        };
        if (type is null || o["settings"] is not JsonObject settings)
            return null;

        // Older configs list the server under "vnext" / "servers" with its users; newer ones are flat.
        var server = First(settings, "vnext") ?? First(settings, "servers") ?? settings;
        var user = First(server, "users") ?? server;

        var p = new ProxyProfile
        {
            Type = type.Value,
            Name = OwnTag(o),
            Address = Text(server, "address") ?? "",
            Port = Number(server, "port"),
        };

        if (type == ProtocolType.WireGuard)
        {
            var peer = First(settings, "peers");
            if (peer is null || !SplitEndpoint(Text(peer, "endpoint"), out var host, out var port))
                return null;
            p.Address = host;
            p.Port = port;
            p.Password = Text(settings, "secretKey");
            p.PublicKey = Text(peer, "publicKey");
            ExtraJson.Set(p, "address", List(settings["address"]));
            ExtraJson.Set(p, "mtu", Text(settings, "mtu"));
            ExtraJson.Set(p, "reserved", List(settings["reserved"]));
            ExtraJson.Set(p, "keepalive", Text(peer, "keepAlive"));
            ExtraJson.Set(p, "presharedkey", Text(peer, "preSharedKey"));
            return p;
        }

        p.Uuid = type is ProtocolType.VLESS or ProtocolType.VMess ? Text(user, "id") : null;
        p.Password = Text(user, "password", "pass");
        p.Username = type is ProtocolType.Socks or ProtocolType.Http ? Text(user, "user") : null;
        p.Encryption = type switch
        {
            ProtocolType.VLESS => Text(user, "encryption") ?? "none",
            ProtocolType.VMess => Text(user, "security") ?? "auto",
            ProtocolType.Shadowsocks => Text(server, "method"),
            _ => null,
        };
        p.Flow = type == ProtocolType.VLESS ? Text(user, "flow") : null;

        var stream = o["streamSettings"] as JsonObject;
        if (type == ProtocolType.Hysteria2)
        {
            if (Number(settings, "version") == 1)
                return null; // Hysteria 1 inside Xray: never shipped by panels
            p.Password = Text(stream?["hysteriaSettings"], "auth") ?? p.Password;
        }
        if (type is ProtocolType.Shadowsocks or ProtocolType.Socks or ProtocolType.Http)
            return p;
        if (stream is not null)
            ReadStream(p, stream);
        if (type == ProtocolType.Hysteria2)
            p.Network = null;
        return p;
    }

    private static void ReadStream(ProxyProfile p, JsonObject stream)
    {
        var network = (Text(stream, "network", "method") ?? "tcp").ToLowerInvariant();
        p.Network = network switch
        {
            "raw" => "tcp",
            "websocket" => "ws",
            "splithttp" => "xhttp",
            "mkcp" => "kcp",
            "http" => "h2",
            "gun" => "grpc",
            _ => network,
        };

        switch (p.Network)
        {
            case "ws":
                p.Path = Text(stream["wsSettings"], "path");
                p.Host = Text(stream["wsSettings"], "host") ?? Header(stream["wsSettings"]?["headers"]);
                break;
            case "httpupgrade":
                p.Path = Text(stream["httpupgradeSettings"], "path");
                p.Host = Text(stream["httpupgradeSettings"], "host");
                break;
            case "grpc":
                p.ServiceName = Text(stream["grpcSettings"], "serviceName");
                if (Text(stream["grpcSettings"], "multiMode") == "true")
                    ExtraJson.Set(p, "mode", "multi");
                break;
            case "xhttp":
                if ((stream["xhttpSettings"] ?? stream["splithttpSettings"]) is JsonObject xhttp)
                    ReadXhttp(p, xhttp);
                break;
            case "h2":
                p.Path = Text(stream["httpSettings"], "path");
                p.Host = List(stream["httpSettings"]?["host"]);
                break;
            case "tcp":
                var header = (stream["tcpSettings"] ?? stream["rawSettings"])?["header"] as JsonObject;
                if (Text(header, "type") == "http")
                {
                    ExtraJson.Set(p, "headerType", "http");
                    p.Path = List(header!["request"]?["path"]);
                    p.Host = Header(header["request"]?["headers"]);
                }
                break;
        }

        p.Security = (Text(stream, "security") ?? "none").ToLowerInvariant();
        if (p.Security == "reality" && stream["realitySettings"] is JsonObject reality)
        {
            p.Sni = Text(reality, "serverName");
            p.Fp = Text(reality, "fingerprint");
            p.PublicKey = Text(reality, "publicKey", "password");
            p.ShortId = Text(reality, "shortId");
            p.SpiderX = Text(reality, "spiderX");
            ExtraJson.Set(p, "pqv", Text(reality, "mldsa65Verify"));
        }
        else if (p.Security == "tls" && stream["tlsSettings"] is JsonObject tls)
        {
            p.Sni = Text(tls, "serverName");
            p.Fp = Text(tls, "fingerprint");
            p.Alpn = List(tls["alpn"]);
            ExtraJson.Set(p, "pcs", List(tls["pinnedPeerCertSha256"]));
            ExtraJson.Set(p, "vcn", List(tls["verifyPeerCertByName"]));
            ExtraJson.Set(p, "ech", Text(tls, "echConfigList"));
            if (Text(tls, "allowInsecure") == "true")
                ExtraJson.SetInsecure(p, true);
        }
    }

    private static void ReadXhttp(ProxyProfile p, JsonObject xhttp)
    {
        p.Path = Text(xhttp, "path");
        p.Host = Text(xhttp, "host");
        ExtraJson.Set(p, "mode", Text(xhttp, "mode"));

        // Padding, header names and the rest travel in a link's "extra"; a config may also carry them
        // next to the path instead.
        var extra = xhttp["extra"] is JsonObject inner ? (JsonObject)inner.DeepClone() : [];
        foreach (var (key, value) in xhttp)
        {
            if (key is "path" or "host" or "mode" or "extra" || value is null || extra.ContainsKey(key))
                continue;
            extra[key] = value.DeepClone();
        }
        if (extra.Count > 0)
            ExtraJson.Set(p, "extra", extra.ToJsonString());
    }

    // ── sing-box ───────────────────────────────────────────────────────────

    private static ProxyProfile? FromSingBox(JsonObject o, string kind)
    {
        ProtocolType? type = kind switch
        {
            "vless" => ProtocolType.VLESS,
            "vmess" => ProtocolType.VMess,
            "trojan" => ProtocolType.Trojan,
            "shadowsocks" or "ss" => ProtocolType.Shadowsocks,
            "hysteria" => ProtocolType.Hysteria,
            "hysteria2" or "hy2" => ProtocolType.Hysteria2,
            "tuic" => ProtocolType.TUIC,
            "anytls" => ProtocolType.Anytls,
            "socks" or "socks5" => ProtocolType.Socks,
            "http" => ProtocolType.Http,
            "wireguard" => ProtocolType.WireGuard,
            _ => null, // direct, block, dns, selector, urltest…
        };
        if (type is null)
            return null;

        var p = new ProxyProfile
        {
            Type = type.Value,
            Name = OwnTag(o),
            Address = Text(o, "server", "address") ?? "",
            Port = Number(o, "server_port", "port"),
            Uuid = Text(o, "uuid"),
            Password = Text(o, "password", "auth_str", "auth"),
            Username = Text(o, "username"),
            Flow = Text(o, "flow"),
            Encryption = type switch
            {
                ProtocolType.VLESS => "none",
                ProtocolType.VMess => Text(o, "security") ?? "auto",
                ProtocolType.Shadowsocks => Text(o, "method"),
                _ => null,
            },
        };

        if (type == ProtocolType.WireGuard)
        {
            // Endpoint (1.11+): peers with their own address. The older outbound kept the server on top.
            var peer = First(o, "peers");
            if (peer is not null)
            {
                p.Address = Text(peer, "address", "server") ?? p.Address;
                p.Port = Number(peer, "port", "server_port") is > 0 and var pp ? pp : p.Port;
            }
            else
            {
                p.Address = Text(o, "server") ?? "";
            }
            p.Password = Text(o, "private_key");
            p.PublicKey = Text(peer, "public_key") ?? Text(o, "peer_public_key");
            ExtraJson.Set(p, "address", List(o["address"] is JsonArray ? o["address"] : o["local_address"]));
            ExtraJson.Set(p, "mtu", Text(o, "mtu"));
            ExtraJson.Set(p, "reserved", List(peer?["reserved"] ?? o["reserved"]));
            ExtraJson.Set(p, "keepalive", Text(peer, "persistent_keepalive_interval"));
            ExtraJson.Set(p, "presharedkey", Text(peer, "pre_shared_key") ?? Text(o, "pre_shared_key"));
            return p;
        }

        switch (type)
        {
            case ProtocolType.TUIC:
                ExtraJson.Set(p, "congestion_control", Text(o, "congestion_control"));
                ExtraJson.Set(p, "udp_relay_mode", Text(o, "udp_relay_mode"));
                break;
            case ProtocolType.Hysteria2:
                ExtraJson.Set(p, "obfs", Text(o["obfs"], "type"));
                ExtraJson.Set(p, "obfs-password", Text(o["obfs"], "password"));
                break;
            case ProtocolType.Hysteria:
                ExtraJson.Set(p, "upmbps", Text(o, "up_mbps"));
                ExtraJson.Set(p, "downmbps", Text(o, "down_mbps"));
                ExtraJson.Set(p, "obfsParam", Text(o, "obfs"));
                break;
            case ProtocolType.Shadowsocks when Text(o, "plugin") is { } plugin:
                ExtraJson.Set(p, "plugin", Text(o, "plugin_opts") is { } opts ? $"{plugin};{opts}" : plugin);
                break;
        }

        if (type is ProtocolType.VLESS or ProtocolType.VMess or ProtocolType.Trojan)
        {
            var transport = o["transport"] as JsonObject;
            p.Network = Text(transport, "type") switch { null => "tcp", "http" => "h2", var t => t };
            p.Path = Text(transport, "path");
            p.Host = p.Network == "ws" ? Header(transport?["headers"]) : List(transport?["host"]);
            p.ServiceName = Text(transport, "service_name");
            if (p.Network == "ws" && Text(transport, "max_early_data") is { } early && early != "0")
                p.Path = (p.Path ?? "/") + ((p.Path ?? "").Contains('?') ? "&" : "?") + "ed=" + early;
        }

        var quic = type is ProtocolType.Hysteria or ProtocolType.Hysteria2 or ProtocolType.TUIC or ProtocolType.Anytls;
        p.Security = quic ? "tls" : "none";
        if (o["tls"] is JsonObject tls && (quic || Text(tls, "enabled") == "true"))
        {
            p.Security = "tls";
            p.Sni = Text(tls, "server_name");
            p.Alpn = List(tls["alpn"]);
            p.Fp = Text(tls["utls"], "enabled") == "false" ? null : Text(tls["utls"], "fingerprint");
            if (tls["reality"] is JsonObject reality && Text(reality, "enabled") != "false")
            {
                p.Security = "reality";
                p.PublicKey = Text(reality, "public_key");
                p.ShortId = Text(reality, "short_id");
            }
            if (Text(tls, "insecure") == "true")
                ExtraJson.SetInsecure(p, true);
        }
        return p;
    }

    // ── Shadowsocks SIP008 / Outline ───────────────────────────────────────

    private static ProxyProfile? FromSip008(JsonObject o)
    {
        if (Text(o, "server") is not { } host || Text(o, "method") is not { } method || Text(o, "password") is not { } password)
            return null;
        var p = new ProxyProfile
        {
            Type = ProtocolType.Shadowsocks,
            Name = Text(o, "remarks", "name", "tag") ?? "",
            Address = host,
            Port = Number(o, "server_port", "port"),
            Encryption = method,
            Password = password,
        };
        if (Text(o, "plugin") is { Length: > 0 } plugin)
            ExtraJson.Set(p, "plugin", Text(o, "plugin_opts") is { Length: > 0 } opts ? $"{plugin};{opts}" : plugin);
        return p;
    }

    // ── reading ────────────────────────────────────────────────────────────

    /// <summary>The outbound's tag when it is a real name, not one of the stock ones.</summary>
    private static string OwnTag(JsonObject o)
    {
        var tag = Text(o, "tag") ?? "";
        return tag.ToLowerInvariant() is "proxy" or "out" or "outbound" or "main" or "default" ? "" : tag;
    }

    private static JsonObject? First(JsonNode? node, string key) =>
        node is JsonObject o && o[key] is JsonArray { Count: > 0 } list ? list[0] as JsonObject : null;

    private static string? Text(JsonNode? node, params string[] keys)
    {
        if (node is not JsonObject o)
            return null;
        foreach (var key in keys)
        {
            if (o[key] is JsonValue v && Plain(v) is { Length: > 0 } s)
                return s;
        }
        return null;
    }

    private static string Plain(JsonValue v) => v.TryGetValue<string>(out var s) ? s : v.ToJsonString();

    private static int Number(JsonNode? node, params string[] keys) =>
        int.TryParse(Text(node, keys), out var n) ? n : 0;

    /// <summary>A text or a list of texts → "a,b".</summary>
    private static string? List(JsonNode? node) => node switch
    {
        JsonValue v => Plain(v),
        JsonArray a => string.Join(',', a.OfType<JsonValue>().Select(Plain)) is { Length: > 0 } s ? s : null,
        _ => null,
    };

    private static string? Header(JsonNode? headers)
    {
        if (headers is not JsonObject o)
            return null;
        foreach (var (key, value) in o)
        {
            if (key.Equals("Host", StringComparison.OrdinalIgnoreCase))
                return List(value);
        }
        return null;
    }

    private static bool SplitEndpoint(string? endpoint, out string host, out int port)
    {
        host = "";
        port = 0;
        return endpoint is not null && UriQueryHelper.TrySplitHostPort(endpoint, out host, out port);
    }
}
