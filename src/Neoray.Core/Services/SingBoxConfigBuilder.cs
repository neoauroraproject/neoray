using System.Text.Json;
using System.Text.Json.Nodes;
using Neoray.Engine.Models;
using Neoray.Protocols.Models;

namespace Neoray.Engine.Services;

/// <summary>
/// Builds a minimal sing-box JSON config from a profile, settings, and route rules.
/// </summary>
public sealed class SingBoxConfigBuilder
{
    public const string ProxyTag = "proxy";
    public const string DirectTag = "direct";
    public const string BlockTag = "block";
    public const string DnsOutTag = "dns-out";

    /// <summary>Folder holding the downloaded .srs rule sets; null leaves country rule sets out.</summary>
    public string? RuleSetDir { get; init; }

    public string Build(
        ProxyProfile profile,
        AppSettings settings,
        IEnumerable<RouteRule>? routeRules = null,
        bool includeTun = false,
        ChainHop? chain = null,
        CarrierHop? carrier = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(settings);

        var root = new JsonObject
        {
            ["log"] = new JsonObject
            {
                ["level"] = "info",
                ["timestamp"] = true,
            },
            ["dns"] = BuildDns(settings, includeTun),
            ["inbounds"] = BuildInbounds(settings, includeTun, carrier),
            ["outbounds"] = BuildOutbounds(profile, settings, chain, carrier),
            ["route"] = BuildRoute(settings, routeRules, includeTun, RuleSetDir, chain, carrier),
        };

        // WireGuard is an endpoint in sing-box 1.13, not an outbound.
        if (chain is null && carrier is null && profile.Type == ProtocolType.WireGuard
            && root["outbounds"] is JsonArray outs && outs.Count > 0 && outs[0] is JsonObject wg)
        {
            outs.RemoveAt(0);
            root["endpoints"] = new JsonArray(wg);
        }

        if (settings.ClashApiPort > 0)
        {
            root["experimental"] = new JsonObject
            {
                ["clash_api"] = new JsonObject
                {
                    ["external_controller"] = $"127.0.0.1:{settings.ClashApiPort}",
                    ["secret"] = TrafficMonitor.ApiSecret,
                },
            };
        }

        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static JsonObject BuildDns(AppSettings settings, bool includeTun = false)
    {
        // IPv6 is rejected in TUN mode without IPv6 tunneling, so never hand out AAAA answers there.
        var strategy = includeTun && !settings.TunIpv6 ? "ipv4_only" : NormalizeStrategy(settings.DnsStrategy);

        if (!string.IsNullOrWhiteSpace(settings.CustomDnsJson))
        {
            try
            {
                if (JsonNode.Parse(settings.CustomDnsJson) is JsonObject custom)
                    return custom;
            }
            catch
            {
                // Malformed custom DNS should not block connecting; fall back to defaults.
            }
        }

        var remote = ParseDnsServer(settings.RemoteDns, "remote") ?? new JsonObject
        {
            ["type"] = "https",
            ["tag"] = "remote",
            ["server"] = "1.1.1.1",
        };
        remote["detour"] = ProxyTag;
        // A resolver given by name (dns.mullvad.net, freedns.controld.com…) needs another DNS to find
        // its own address first: sing-box 1.12 fails to start without one.
        if (remote["server"]?.GetValue<string>() is { } host && !System.Net.IPAddress.TryParse(host, out _))
            remote["domain_resolver"] = "local";

        var local = ParseDnsServer(settings.DirectDns, "local") ?? new JsonObject
        {
            ["type"] = "local",
            ["tag"] = "local",
        };
        // No detour: sing-box 1.12+ dials DNS directly by default and rejects a detour to the plain
        // "direct" outbound ("detour to an empty direct outbound makes no sense"), which broke every
        // connection because the server's hostname could never be resolved.
        local.Remove("detour");

        var servers = new JsonArray { remote, local };
        var dns = new JsonObject
        {
            ["servers"] = servers,
            ["final"] = "remote",
            ["strategy"] = strategy,
        };

        if (settings.FakeDns)
        {
            servers.Add(new JsonObject
            {
                ["type"] = "fakeip",
                ["tag"] = "fakeip",
                ["inet4_range"] = "198.18.0.0/15",
                ["inet6_range"] = "fc00::/18",
            });
            dns["rules"] = new JsonArray
            {
                new JsonObject
                {
                    ["query_type"] = new JsonArray { "A", "AAAA" },
                    ["server"] = "fakeip",
                }
            };
        }

        return dns;
    }

    private static string NormalizeStrategy(string? strategy) =>
        (strategy ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "prefer_ipv6" => "prefer_ipv6",
            "ipv4_only" => "ipv4_only",
            "ipv6_only" => "ipv6_only",
            _ => "prefer_ipv4",
        };

    /// <summary>Converts a legacy DNS address (https://1.1.1.1/dns-query, tls://..., local) into the sing-box 1.12+ server object.</summary>
    private static JsonObject? ParseDnsServer(string? address, string tag)
    {
        if (string.IsNullOrWhiteSpace(address))
            return null;

        var a = address.Trim();
        if (a.Equals("local", StringComparison.OrdinalIgnoreCase))
            return new JsonObject { ["type"] = "local", ["tag"] = tag };

        try
        {
            if (Uri.TryCreate(a, UriKind.Absolute, out var uri))
            {
                var scheme = uri.Scheme.ToLowerInvariant();
                var type = scheme switch
                {
                    "https" => "https",
                    "h3" or "h3s" => "h3",
                    "tls" => "tls",
                    "quic" => "quic",
                    "tcp" => "tcp",
                    "udp" => "udp",
                    _ => "udp"
                };
                // sing-box 1.12+ takes the port separately; "host:port" in "server" is invalid.
                var obj = new JsonObject { ["type"] = type, ["tag"] = tag, ["server"] = uri.Host.Trim('[', ']') };
                if (!uri.IsDefaultPort && uri.Port > 0)
                    obj["server_port"] = uri.Port;
                if (!string.IsNullOrEmpty(uri.PathAndQuery) && uri.PathAndQuery != "/" && type is "https" or "h3")
                    obj["path"] = uri.PathAndQuery;
                return obj;
            }
        }
        catch { /* fall through */ }

        // Plain IP / hostname → udp server
        return new JsonObject { ["type"] = "udp", ["tag"] = tag, ["server"] = a };
    }

    private static JsonArray BuildInbounds(AppSettings settings, bool includeTun, CarrierHop? carrier = null)
    {
        var listen = settings.AllowLan ? "0.0.0.0" : "127.0.0.1";
        var mixed = new JsonObject
        {
            ["type"] = "mixed",
            ["tag"] = "mixed-in",
            ["listen"] = listen,
            ["listen_port"] = settings.MixedPort,
        };
        ApplyInboundAuth(mixed, settings);

        var http = new JsonObject
        {
            ["type"] = "http",
            ["tag"] = "http-in",
            ["listen"] = listen,
            ["listen_port"] = settings.HttpPort,
        };
        ApplyInboundAuth(http, settings);

        var socks = new JsonObject
        {
            ["type"] = "socks",
            ["tag"] = "socks-in",
            ["listen"] = listen,
            ["listen_port"] = settings.SocksPort,
        };
        ApplyInboundAuth(socks, settings);

        var inbounds = new JsonArray { mixed, http, socks };

        if (includeTun)
        {
            // The IPv6 address is always assigned, even when IPv6 tunneling is off: without it the
            // tunnel never owns ::/0 and IPv6 traffic leaves through the physical NIC with the
            // user's real address. When TunIpv6 is off, that traffic is rejected in BuildRoute.
            var address = new JsonArray
            {
                string.IsNullOrWhiteSpace(settings.TunAddress) ? "172.19.0.1/30" : settings.TunAddress,
                "fdfe:dcba:9876::1/126",
            };

            var tun = new JsonObject
            {
                ["type"] = "tun",
                ["tag"] = "tun-in",
                ["interface_name"] = string.IsNullOrWhiteSpace(settings.TunInterfaceName)
                    ? "neoray-tun"
                    : settings.TunInterfaceName,
                ["address"] = address,
                ["mtu"] = settings.TunMtu,
                // auto_route installs the OS default route: this is what makes TUN behave as a
                // system-wide VPN rather than a local proxy.
                ["auto_route"] = true,
                ["strict_route"] = settings.TunStrictRoute,
                ["stack"] = settings.TunStack,
            };

            if (!settings.TunDisablePrivateBypass)
            {
                tun["route_exclude_address"] = new JsonArray
                {
                    "10.0.0.0/8",
                    "172.16.0.0/12",
                    "192.168.0.0/16",
                    "169.254.0.0/16",
                    "224.0.0.0/4",
                };
            }

            // OpenVPN / Windows VPN packets to their own server must never enter the tunnel.
            if (carrier is { ServerIps.Count: > 0 })
            {
                var exclude = tun["route_exclude_address"] as JsonArray ?? new JsonArray();
                foreach (var ip in carrier.ServerIps)
                    exclude.Add(ip.Contains(':') ? ip + "/128" : ip + "/32");
                tun["route_exclude_address"] = exclude;
            }

            AddPackageRule(tun, settings);
            inbounds.Add(tun);
        }

        return inbounds;
    }

    /// <summary>
    /// Android decides per app who enters the tunnel, so the choice goes on the tunnel, not in a route rule.
    /// Neoray itself always stays inside: it checks the connection through the tunnel.
    /// </summary>
    private static void AddPackageRule(JsonObject tun, AppSettings settings)
    {
        const string self = "dev.neoproject.neoray";
        var packages = (settings.RoutedPackages ?? []).Select(p => p.Trim())
            .Where(p => p.Length > 0 && p != self).Distinct().ToList();
        if (settings.AppRouting == AppRoutingMode.Off || packages.Count == 0)
            return;

        var only = settings.AppRouting == AppRoutingMode.Only;
        if (only)
            packages.Add(self);
        tun[only ? "include_package" : "exclude_package"] =
            new JsonArray(packages.Select(p => (JsonNode)JsonValue.Create(p)!).ToArray());
    }

    private static void ApplyInboundAuth(JsonObject inbound, AppSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.InboundUser))
            return;

        inbound["users"] = new JsonArray
        {
            new JsonObject
            {
                ["username"] = settings.InboundUser,
                ["password"] = settings.InboundPass ?? string.Empty,
            }
        };
    }

    private static JsonArray BuildOutbounds(ProxyProfile profile, AppSettings settings, ChainHop? chain = null,
        CarrierHop? carrier = null)
    {
        if (carrier is not null)
        {
            // The server is an OpenVPN / Windows VPN tunnel that is already up: "proxy" is that adapter.
            var via = new JsonObject
            {
                ["type"] = "direct",
                ["tag"] = ProxyTag,
                ["bind_interface"] = carrier.InterfaceName,
            };
            // Names are looked up through the tunnel too (the remote DNS rides "proxy"), IPv4 only:
            // these tunnels rarely carry IPv6.
            if (string.IsNullOrWhiteSpace(settings.CustomDnsJson))
                via["domain_resolver"] = new JsonObject { ["server"] = "remote", ["strategy"] = "ipv4_only" };
            return
            [
                via,
                new JsonObject { ["type"] = "direct", ["tag"] = DirectTag },
                new JsonObject { ["type"] = "block", ["tag"] = BlockTag },
            ];
        }

        // Chained: the real server is spoken to by a local Xray; sing-box only hands it the traffic.
        var proxy = chain is null
            ? BuildProxyOutbound(profile)
            : new JsonObject
            {
                ["type"] = "socks",
                ["server"] = "127.0.0.1",
                ["server_port"] = chain.SocksPort,
                ["version"] = "5",
            };
        proxy["tag"] = ProxyTag;

        if (chain is null && settings.MuxEnabled && SupportsMux(profile.Type))
        {
            proxy["multiplex"] = new JsonObject
            {
                ["enabled"] = true,
                ["protocol"] = "h2mux",
                ["max_streams"] = 8,
                ["padding"] = true,
            };
        }

        return
        [
            proxy,
            new JsonObject { ["type"] = "direct", ["tag"] = DirectTag },
            new JsonObject { ["type"] = "block", ["tag"] = BlockTag },
        ];
    }

    private static bool SupportsMux(ProtocolType type) =>
        type is ProtocolType.VLESS or ProtocolType.VMess or ProtocolType.Trojan or ProtocolType.Shadowsocks;

    internal static JsonObject BuildProxyOutbound(ProxyProfile profile)
    {
        return profile.Type switch
        {
            ProtocolType.VLESS => BuildVless(profile),
            ProtocolType.VMess => BuildVmess(profile),
            ProtocolType.Shadowsocks => BuildShadowsocks(profile),
            ProtocolType.Trojan => BuildTrojan(profile),
            ProtocolType.Hysteria2 => BuildHysteria2(profile),
            ProtocolType.Hysteria => BuildHysteria(profile),
            ProtocolType.TUIC => BuildTuic(profile),
            ProtocolType.Socks => BuildSocks(profile),
            ProtocolType.Http => BuildHttp(profile),
            ProtocolType.Anytls => BuildAnytls(profile),
            ProtocolType.WireGuard => BuildWireGuard(profile),
            _ => throw new NotSupportedException($"Protocol {profile.Type} is not supported by sing-box builder."),
        };
    }

    private static JsonObject BuildVless(ProxyProfile profile)
    {
        var o = new JsonObject
        {
            ["type"] = "vless",
            ["server"] = profile.Address,
            ["server_port"] = profile.Port,
            ["uuid"] = profile.Uuid ?? string.Empty,
        };
        if (!string.IsNullOrEmpty(profile.Flow))
            o["flow"] = profile.Flow;
        if (!string.IsNullOrEmpty(profile.Network) &&
            !profile.Network.Equals("tcp", StringComparison.OrdinalIgnoreCase))
        {
            o["transport"] = BuildTransport(profile);
        }

        ApplyTls(o, profile);
        return o;
    }

    private static JsonObject BuildVmess(ProxyProfile profile)
    {
        var o = new JsonObject
        {
            ["type"] = "vmess",
            ["server"] = profile.Address,
            ["server_port"] = profile.Port,
            ["uuid"] = profile.Uuid ?? string.Empty,
            ["security"] = string.IsNullOrEmpty(profile.Encryption) ? "auto" : profile.Encryption,
            ["alter_id"] = 0,
        };
        if (!string.IsNullOrEmpty(profile.Network) &&
            !profile.Network.Equals("tcp", StringComparison.OrdinalIgnoreCase))
        {
            o["transport"] = BuildTransport(profile);
        }

        ApplyTls(o, profile);
        return o;
    }

    private static JsonObject BuildShadowsocks(ProxyProfile profile)
    {
        var o = new JsonObject
        {
            ["type"] = "shadowsocks",
            ["server"] = profile.Address,
            ["server_port"] = profile.Port,
            ["method"] = string.IsNullOrEmpty(profile.Encryption) ? "aes-128-gcm" : profile.Encryption,
            ["password"] = profile.Password ?? string.Empty,
        };

        // SIP003 "plugin=obfs-local;obfs=http;obfs-host=x" → plugin + plugin_opts (sing-box has
        // obfs-local and v2ray-plugin built in).
        if (ProfileExtras.Get(profile, "plugin") is { } plugin)
        {
            var semi = plugin.IndexOf(';');
            var name = semi >= 0 ? plugin[..semi] : plugin;
            name = name.Equals("simple-obfs", StringComparison.OrdinalIgnoreCase) ? "obfs-local" : name;
            o["plugin"] = name;
            if (semi >= 0 && semi < plugin.Length - 1)
                o["plugin_opts"] = plugin[(semi + 1)..];
        }
        return o;
    }

    private static JsonObject BuildTrojan(ProxyProfile profile)
    {
        var o = new JsonObject
        {
            ["type"] = "trojan",
            ["server"] = profile.Address,
            ["server_port"] = profile.Port,
            ["password"] = profile.Password ?? profile.Uuid ?? string.Empty,
        };
        if (!string.IsNullOrEmpty(profile.Network) &&
            !profile.Network.Equals("tcp", StringComparison.OrdinalIgnoreCase))
        {
            o["transport"] = BuildTransport(profile);
        }

        ApplyTls(o, profile, defaultTls: true);
        return o;
    }

    private static JsonObject BuildHysteria2(ProxyProfile profile)
    {
        var o = new JsonObject
        {
            ["type"] = "hysteria2",
            ["server"] = profile.Address,
            ["server_port"] = profile.Port,
            ["password"] = profile.Password ?? profile.Uuid ?? string.Empty,
        };
        if (ProfileExtras.Get(profile, "obfs") is { } obfs && !obfs.Equals("none", StringComparison.OrdinalIgnoreCase))
        {
            o["obfs"] = new JsonObject
            {
                ["type"] = obfs,
                ["password"] = ProfileExtras.Get(profile, "obfs-password", "obfsPassword") ?? string.Empty,
            };
        }
        if (ProfileExtras.Int(profile, "upmbps", "up") is int up) o["up_mbps"] = up;
        if (ProfileExtras.Int(profile, "downmbps", "down") is int down) o["down_mbps"] = down;
        ApplyTls(o, profile, defaultTls: true, required: true);
        return o;
    }

    /// <summary>Hysteria v1: its own protocol (auth string, mandatory bandwidth, xplus obfs), not Hysteria2.</summary>
    private static JsonObject BuildHysteria(ProxyProfile profile)
    {
        var o = new JsonObject
        {
            ["type"] = "hysteria",
            ["server"] = profile.Address,
            ["server_port"] = profile.Port,
            ["up_mbps"] = ProfileExtras.Int(profile, "upmbps", "up") ?? 20,
            ["down_mbps"] = ProfileExtras.Int(profile, "downmbps", "down") ?? 100,
        };
        if (!string.IsNullOrEmpty(profile.Password))
            o["auth_str"] = profile.Password;
        if (ProfileExtras.Get(profile, "obfsParam", "obfs-password") is { } obfs)
            o["obfs"] = obfs;
        ApplyTls(o, profile, defaultTls: true, required: true);
        return o;
    }

    private static JsonObject BuildTuic(ProxyProfile profile)
    {
        var o = new JsonObject
        {
            ["type"] = "tuic",
            ["server"] = profile.Address,
            ["server_port"] = profile.Port,
            ["uuid"] = profile.Uuid ?? string.Empty,
            ["password"] = profile.Password ?? string.Empty,
            ["congestion_control"] = ProfileExtras.Get(profile, "congestion_control") ?? "bbr",
            ["udp_relay_mode"] = ProfileExtras.Get(profile, "udp_relay_mode") ?? "native",
        };
        ApplyTls(o, profile, defaultTls: true, required: true);
        return o;
    }

    private static JsonObject BuildSocks(ProxyProfile profile)
    {
        var o = new JsonObject
        {
            ["type"] = "socks",
            ["server"] = profile.Address,
            ["server_port"] = profile.Port,
            ["version"] = "5",
        };
        if (!string.IsNullOrEmpty(profile.Username))
            o["username"] = profile.Username;
        if (!string.IsNullOrEmpty(profile.Password))
            o["password"] = profile.Password;
        return o;
    }

    private static JsonObject BuildHttp(ProxyProfile profile)
    {
        var o = new JsonObject
        {
            ["type"] = "http",
            ["server"] = profile.Address,
            ["server_port"] = profile.Port,
        };
        if (!string.IsNullOrEmpty(profile.Username))
            o["username"] = profile.Username;
        if (!string.IsNullOrEmpty(profile.Password))
            o["password"] = profile.Password;
        return o;
    }

    private static JsonObject BuildAnytls(ProxyProfile profile)
    {
        var o = new JsonObject
        {
            ["type"] = "anytls",
            ["server"] = profile.Address,
            ["server_port"] = profile.Port,
            ["password"] = profile.Password ?? profile.Uuid ?? string.Empty,
        };
        ApplyTls(o, profile, defaultTls: true, required: true);
        return o;
    }

    private static JsonObject BuildWireGuard(ProxyProfile profile)
    {
        // sing-box 1.13 removed the WireGuard *outbound*; it is an endpoint now (see Build, which
        // moves this object to "endpoints"). Routes still address it by its "proxy" tag.
        var addresses = (ProfileExtras.Get(profile, "address", "ip") ?? "172.16.0.2/32")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(a => a.Contains('/') ? a : a + (a.Contains(':') ? "/128" : "/32"))
            .Select(a => (JsonNode)JsonValue.Create(a)!).ToArray();

        var peer = new JsonObject
        {
            ["address"] = profile.Address,
            ["port"] = profile.Port,
            ["public_key"] = profile.PublicKey ?? string.Empty,
            ["allowed_ips"] = new JsonArray("0.0.0.0/0", "::/0"),
        };
        if (ProfileExtras.Get(profile, "presharedkey") is { } psk)
            peer["pre_shared_key"] = psk;
        if (ProfileExtras.Int(profile, "keepalive") is int ka && ka > 0)
            peer["persistent_keepalive_interval"] = ka;
        if (ProfileExtras.Get(profile, "reserved") is { } reserved)
        {
            var parts = reserved.Trim('[', ']').Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length == 3 && parts.All(x => byte.TryParse(x, out _)))
                peer["reserved"] = new JsonArray(parts.Select(x => (JsonNode)JsonValue.Create(int.Parse(x))!).ToArray());
        }

        var o = new JsonObject
        {
            ["type"] = "wireguard",
            ["address"] = new JsonArray(addresses),
            ["private_key"] = profile.Password ?? string.Empty,
            ["peers"] = new JsonArray(peer),
        };
        var mtu = ProfileExtras.Int(profile, "mtu")
                  ?? (int.TryParse(profile.ShortId, out var legacyMtu) ? legacyMtu : null);
        if (mtu is > 0)
            o["mtu"] = mtu;
        return o;
    }

    /// <summary>
    /// WebSocket, with Xray-style early data: "/path?ed=2048" means the first 2048 bytes ride in the
    /// Sec-WebSocket-Protocol header. sing-box wants that as fields, not in the path.
    /// </summary>
    private static JsonObject BuildWsTransport(ProxyProfile profile)
    {
        var (path, earlyData) = SplitEarlyData(profile.Path);

        var ws = new JsonObject
        {
            ["type"] = "ws",
            ["path"] = path,
            ["headers"] = string.IsNullOrEmpty(profile.Host) ? null : new JsonObject { ["Host"] = profile.Host },
        };
        if (earlyData is int n)
        {
            ws["max_early_data"] = n;
            ws["early_data_header_name"] = "Sec-WebSocket-Protocol";
        }
        return ws;
    }

    /// <summary>Takes "ed=N" out of a path's query: early data is a transport setting, not part of the path.</summary>
    private static (string Path, int? EarlyData) SplitEarlyData(string? rawPath)
    {
        var path = string.IsNullOrEmpty(rawPath) ? "/" : rawPath;
        int? earlyData = null;
        var q = path.IndexOf('?');
        if (q >= 0)
        {
            var kept = new List<string>();
            foreach (var pair in path[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var eq = pair.IndexOf('=');
                if (eq > 0 && pair[..eq].Equals("ed", StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(pair[(eq + 1)..], out var ed) && ed > 0)
                    earlyData = ed;
                else
                    kept.Add(pair);
            }
            path = path[..q] + (kept.Count > 0 ? "?" + string.Join('&', kept) : "");
        }
        return (string.IsNullOrEmpty(path) ? "/" : path, earlyData);
    }

    private static JsonObject? BuildTransport(ProxyProfile profile)
    {
        var network = (profile.Network ?? "tcp").ToLowerInvariant();
        return network switch
        {
            "ws" or "websocket" => BuildWsTransport(profile),
            "grpc" => new JsonObject
            {
                ["type"] = "grpc",
                ["service_name"] = profile.ServiceName ?? profile.Path ?? string.Empty,
            },
            // HTTPUpgrade takes one Host string; the HTTP/2 transport takes a list.
            "httpupgrade" => new JsonObject
            {
                ["type"] = "httpupgrade",
                ["path"] = SplitEarlyData(profile.Path).Path,
                ["host"] = string.IsNullOrEmpty(profile.Host) ? null : profile.Host,
            },
            "http" or "h2" => new JsonObject
            {
                ["type"] = "http",
                ["path"] = profile.Path ?? "/",
                ["host"] = string.IsNullOrEmpty(profile.Host)
                    ? null
                    : new JsonArray(profile.Host.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Select(h => (JsonNode)JsonValue.Create(h)!).ToArray()),
            },
            "quic" => new JsonObject { ["type"] = "quic" },
            _ => null,
        };
    }

    /// <param name="required">QUIC/AnyTLS protocols: TLS is part of the protocol, so a stray
    /// "security=none" in the link must not switch it off.</param>
    private static void ApplyTls(JsonObject outbound, ProxyProfile profile, bool defaultTls = false, bool required = false)
    {
        var security = (profile.Security ?? string.Empty).ToLowerInvariant();
        var enable = defaultTls
                     || security is "tls" or "reality"
                     || !string.IsNullOrEmpty(profile.Sni)
                     || !string.IsNullOrEmpty(profile.PublicKey);

        if (!required && (!enable || security is "none" or "0"))
            return;

        var tls = new JsonObject
        {
            ["enabled"] = true,
            ["server_name"] = profile.Sni ?? profile.Host ?? profile.Address,
            ["insecure"] = ProfileExtras.Insecure(profile),
        };

        var network = (profile.Network ?? "tcp").ToLowerInvariant();
        if (network is "ws" or "websocket" or "httpupgrade")
        {
            // WebSocket / HTTPUpgrade need an HTTP/1.1 Upgrade. Offering h2/h3 lets a CDN pick h2 and the
            // upgrade dies with EOF (Xray silently forces http/1.1 here, so share links often carry h2).
            if (!string.IsNullOrEmpty(profile.Alpn))
                tls["alpn"] = new JsonArray("http/1.1");
        }
        else if (!string.IsNullOrEmpty(profile.Alpn))
        {
            var alpn = new JsonArray();
            foreach (var part in profile.Alpn.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                alpn.Add(part);
            tls["alpn"] = alpn;
        }

        var isReality = security == "reality" || !string.IsNullOrEmpty(profile.PublicKey);

        // Reality requires uTLS; most share links omit fp, so fall back to chrome.
        if (!string.IsNullOrEmpty(profile.Fp))
            tls["utls"] = new JsonObject { ["enabled"] = true, ["fingerprint"] = profile.Fp };
        else if (isReality)
            tls["utls"] = new JsonObject { ["enabled"] = true, ["fingerprint"] = "chrome" };

        if (isReality)
        {
            var reality = new JsonObject
            {
                ["enabled"] = true,
                ["public_key"] = profile.PublicKey ?? string.Empty,
                ["short_id"] = profile.ShortId ?? string.Empty,
            };
            tls["reality"] = reality;
        }

        outbound["tls"] = tls;
    }

    private static JsonObject BuildRoute(AppSettings settings, IEnumerable<RouteRule>? routeRules, bool includeTun = false,
        string? ruleSetDir = null, ChainHop? chain = null, CarrierHop? carrier = null)
    {
        var mode = settings.RoutingMode;
        var rules = new JsonArray();

        if (settings.SniffingEnabled)
            rules.Add(new JsonObject { ["action"] = "sniff" });

        if (includeTun)
        {
            // Ping and speed tests run throwaway cores that must reach their own server directly,
            // not loop back through this tunnel.
            rules.Add(new JsonObject
            {
                ["process_name"] = new JsonArray("sing-box.exe", "xray.exe"),
                ["outbound"] = DirectTag,
            });
        }

        if (chain is not null)
        {
            // The chained Xray dials the server itself; its packets must not loop back into the tunnel.
            if (!string.IsNullOrEmpty(chain.ProcessName))
            {
                rules.Add(new JsonObject
                {
                    ["process_name"] = new JsonArray(chain.ProcessName),
                    ["outbound"] = DirectTag,
                });
            }
            if (chain.ServerIps.Count > 0)
            {
                rules.Add(new JsonObject
                {
                    ["ip_cidr"] = new JsonArray(chain.ServerIps
                        .Select(ip => (JsonNode)JsonValue.Create(ip.Contains(':') ? ip + "/128" : ip + "/32")!).ToArray()),
                    ["outbound"] = DirectTag,
                });
            }
        }

        if (carrier is not null)
        {
            // The tunnel's own traffic to its server leaves through the real network.
            if (!string.IsNullOrEmpty(carrier.ProcessName))
                rules.Add(new JsonObject { ["process_name"] = new JsonArray(carrier.ProcessName), ["outbound"] = DirectTag });
            if (carrier.ServerIps.Count > 0)
            {
                rules.Add(new JsonObject
                {
                    ["ip_cidr"] = new JsonArray(carrier.ServerIps
                        .Select(ip => (JsonNode)JsonValue.Create(ip.Contains(':') ? ip + "/128" : ip + "/32")!).ToArray()),
                    ["outbound"] = DirectTag,
                });
            }
        }

        if (settings.FragmentEnabled)
        {
            // Non-terminating action: sets fragmentation for matching traffic without
            // short-circuiting the rules below it.
            rules.Add(new JsonObject
            {
                ["action"] = "route-options",
                ["tls_fragment"] = true,
            });
        }

        // DNS must be hijacked so TUN clients cannot leak queries to the physical resolver.
        rules.Add(new JsonObject { ["protocol"] = "dns", ["action"] = "hijack-dns" });


        // IPv6 captured by the tunnel but not tunneled: reject so apps fall back to IPv4
        // instead of hanging (or, worse, retrying on another interface).
        if (includeTun && !settings.TunIpv6)
            rules.Add(new JsonObject { ["ip_version"] = 6, ["action"] = "reject" });

        rules.Add(new JsonObject { ["ip_is_private"] = true, ["outbound"] = DirectTag });

        var appRule = mode == RoutingMode.Direct ? null : BuildAppRule(settings);
        if (mode == RoutingMode.Smart && routeRules is not null)
        {
            // With programs chosen, blocking still counts for all of them; the other rules don't pull a
            // program out of the lane it was put in.
            var ordered = routeRules.Where(r => r.Enabled).OrderBy(r => r.SortOrder).ToList();
            if (appRule is not null)
            {
                foreach (var rule in ordered.Where(r => r.Action == RuleAction.Block))
                    AddMapped(rule);
                rules.Add(appRule);
                ordered.RemoveAll(r => r.Action == RuleAction.Block);
            }
            foreach (var rule in ordered)
                AddMapped(rule);
        }
        else if (appRule is not null)
            rules.Add(appRule);

        void AddMapped(RouteRule rule)
        {
            if (MapRule(rule) is { } mapped)
                rules.Add(mapped);
        }

        var ruleSets = new JsonArray();
        if (mode == RoutingMode.Smart)
            AddCountryRules(settings, rules, ruleSets, ruleSetDir);

        var final = mode switch
        {
            RoutingMode.Direct => DirectTag,
            RoutingMode.Global => ProxyTag,
            _ => ProxyTag,
        };

        var route = new JsonObject
        {
            // Required so direct/proxy dials leave via the physical NIC instead of looping into TUN.
            ["auto_detect_interface"] = true,
            ["default_domain_resolver"] = "local",
            ["rules"] = rules,
            ["final"] = final,
        };
        if (ruleSets.Count > 0)
            route["rule_set"] = ruleSets;
        return route;
    }

    /// <summary>
    /// The chosen programs skip the VPN, or everything but them does. Matched on the end of the path
    /// because sing-box compares plain process names case by case and Windows doesn't.
    /// </summary>
    private static JsonObject? BuildAppRule(AppSettings settings)
    {
        var names = (settings.RoutedApps ?? [])
            .Select(a => a.Trim()[(a.Trim().LastIndexOfAny(['\\', '/']) + 1)..]).Where(a => a.Length > 0).ToList();
        if (settings.AppRouting == AppRoutingMode.Off || names.Count == 0)
            return null;

        var only = settings.AppRouting == AppRoutingMode.Only;
        if (only)
        {
            // Neoray checks the exit address and pings through the tunnel; its own traffic stays in it.
            names.Add("neoray.exe");
            if (Path.GetFileName(Environment.ProcessPath) is { Length: > 0 } self)
                names.Add(self);
        }
        var rule = new JsonObject
        {
            ["process_path_regex"] = new JsonArray(names.Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(n => (JsonNode)JsonValue.Create($@"(?i)(^|[\\/]){System.Text.RegularExpressions.Regex.Escape(n)}$")!).ToArray()),
        };
        if (only)
            rule["invert"] = true;
        rule["outbound"] = DirectTag;
        return rule;
    }

    /// <summary>One server as a complete config to share: local ports in front, nothing else of this PC.</summary>
    public static JsonObject BuildStandalone(ProxyProfile profile, int port)
    {
        // sing-box has no field for a name; the tag is what other apps show.
        var tag = string.IsNullOrWhiteSpace(profile.Name) || profile.Name is DirectTag ? ProxyTag : profile.Name;
        var proxy = BuildProxyOutbound(profile);
        proxy["tag"] = tag;
        var root = new JsonObject
        {
            ["log"] = new JsonObject { ["level"] = "warn" },
            ["dns"] = new JsonObject { ["servers"] = new JsonArray(new JsonObject { ["type"] = "local", ["tag"] = "local" }) },
            ["inbounds"] = new JsonArray(new JsonObject
            {
                ["type"] = "mixed", ["tag"] = "mixed-in", ["listen"] = "127.0.0.1", ["listen_port"] = port,
            }),
            ["outbounds"] = new JsonArray(new JsonObject { ["type"] = "direct", ["tag"] = DirectTag }),
            ["route"] = new JsonObject
            {
                ["auto_detect_interface"] = true, ["default_domain_resolver"] = "local", ["final"] = tag,
            },
        };
        if (profile.Type == ProtocolType.WireGuard)
            root["endpoints"] = new JsonArray(proxy);
        else
            ((JsonArray)root["outbounds"]!).Insert(0, proxy);
        return root;
    }

    /// <summary>
    /// "Direct countries": the country's TLD always goes direct; its geosite/geoip rule sets are
    /// added only when the .srs file is on disk, so a failed download never breaks the connection.
    /// </summary>
    private static void AddCountryRules(AppSettings settings, JsonArray rules, JsonArray ruleSets, string? dir)
    {
        var regions = (settings.DirectCountries ?? [])
            .Select(GeoRuleService.Find).OfType<GeoRegion>().Distinct().ToList();
        if (regions.Count == 0)
            return;

        rules.Add(new JsonObject
        {
            ["domain_suffix"] = new JsonArray(regions.Select(r => (JsonNode)JsonValue.Create(r.Code)!).ToArray()),
            ["outbound"] = DirectTag,
        });

        if (string.IsNullOrEmpty(dir))
            return;

        var tags = new JsonArray();
        foreach (var region in regions)
        {
            foreach (var (tag, path) in new[]
                     {
                         ($"geosite-{region.Code}", GeoRuleService.SiteFile(dir, region.Code)),
                         ($"geoip-{region.Code}", GeoRuleService.IpFile(dir, region.Code)),
                     })
            {
                if (!File.Exists(path))
                    continue;
                ruleSets.Add(new JsonObject
                {
                    ["type"] = "local",
                    ["tag"] = tag,
                    ["format"] = "binary",
                    ["path"] = path,
                });
                tags.Add(tag);
            }
        }

        if (tags.Count > 0)
            rules.Add(new JsonObject { ["rule_set"] = tags, ["outbound"] = DirectTag });
    }

    private static JsonObject? MapRule(RouteRule rule)
    {
        var outbound = rule.Action switch
        {
            RuleAction.Direct => DirectTag,
            RuleAction.Block => BlockTag,
            _ => ProxyTag,
        };

        var obj = new JsonObject { ["outbound"] = outbound };
        switch (rule.MatchType)
        {
            case Models.MatchType.Domain:
                obj["domain"] = new JsonArray(rule.Pattern);
                break;
            case Models.MatchType.Suffix:
                obj["domain_suffix"] = new JsonArray(rule.Pattern);
                break;
            case Models.MatchType.Keyword:
                obj["domain_keyword"] = new JsonArray(rule.Pattern);
                break;
            case Models.MatchType.IpCidr:
                obj["ip_cidr"] = new JsonArray(rule.Pattern);
                break;
            case Models.MatchType.ProcessName:
                obj["process_name"] = new JsonArray(rule.Pattern);
                break;
            default:
                return null;
        }

        return obj;
    }
}

/// <summary>
/// TUN through a local Xray: sing-box owns the tunnel and forwards to Xray's SOCKS port, Xray speaks
/// the protocol sing-box lacks (VLESS post-quantum encryption, XHTTP).
/// </summary>
public sealed record ChainHop(int SocksPort, string? ProcessName, IReadOnlyList<string> ServerIps);

/// <summary>An OpenVPN / Windows VPN tunnel that is up: sing-box sends "proxy" traffic out through its adapter.</summary>
public sealed record CarrierHop(string InterfaceName, string? ProcessName, IReadOnlyList<string> ServerIps);
