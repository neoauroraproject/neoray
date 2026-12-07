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
        ChainHop? chain = null)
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
            ["inbounds"] = BuildInbounds(settings, includeTun),
            ["outbounds"] = BuildOutbounds(profile, settings, chain),
            ["route"] = BuildRoute(settings, routeRules, includeTun, RuleSetDir, chain),
        };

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
            ["independent_cache"] = true,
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

    private static JsonArray BuildInbounds(AppSettings settings, bool includeTun)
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

            inbounds.Add(tun);
        }

        return inbounds;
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

    private static JsonArray BuildOutbounds(ProxyProfile profile, AppSettings settings, ChainHop? chain = null)
    {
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
            ProtocolType.Hysteria => BuildHysteria2(profile),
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
        return new JsonObject
        {
            ["type"] = "shadowsocks",
            ["server"] = profile.Address,
            ["server_port"] = profile.Port,
            ["method"] = string.IsNullOrEmpty(profile.Encryption) ? "aes-128-gcm" : profile.Encryption,
            ["password"] = profile.Password ?? string.Empty,
        };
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
        ApplyTls(o, profile, defaultTls: true);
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
            ["congestion_control"] = "bbr",
            ["udp_relay_mode"] = "native",
        };
        ApplyTls(o, profile, defaultTls: true);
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
        ApplyTls(o, profile, defaultTls: true);
        return o;
    }

    private static JsonObject BuildWireGuard(ProxyProfile profile)
    {
        // Minimal WG outbound; peer details expected in ExtraJson when available.
        var o = new JsonObject
        {
            ["type"] = "wireguard",
            ["server"] = profile.Address,
            ["server_port"] = profile.Port,
            ["private_key"] = profile.Password ?? string.Empty,
            ["peer_public_key"] = profile.PublicKey ?? string.Empty,
        };
        if (!string.IsNullOrEmpty(profile.ShortId) && int.TryParse(profile.ShortId, out var mtu))
            o["mtu"] = mtu;
        return o;
    }

    private static JsonObject? BuildTransport(ProxyProfile profile)
    {
        var network = (profile.Network ?? "tcp").ToLowerInvariant();
        return network switch
        {
            "ws" or "websocket" => new JsonObject
            {
                ["type"] = "ws",
                ["path"] = profile.Path ?? "/",
                ["headers"] = string.IsNullOrEmpty(profile.Host)
                    ? null
                    : new JsonObject { ["Host"] = profile.Host },
            },
            "grpc" => new JsonObject
            {
                ["type"] = "grpc",
                ["service_name"] = profile.ServiceName ?? profile.Path ?? string.Empty,
            },
            "http" or "h2" or "httpupgrade" => new JsonObject
            {
                ["type"] = network is "httpupgrade" ? "httpupgrade" : "http",
                ["path"] = profile.Path ?? "/",
                ["host"] = string.IsNullOrEmpty(profile.Host)
                    ? null
                    : new JsonArray(profile.Host),
            },
            "quic" => new JsonObject { ["type"] = "quic" },
            _ => null,
        };
    }

    private static void ApplyTls(JsonObject outbound, ProxyProfile profile, bool defaultTls = false)
    {
        var security = (profile.Security ?? string.Empty).ToLowerInvariant();
        var enable = defaultTls
                     || security is "tls" or "reality"
                     || !string.IsNullOrEmpty(profile.Sni)
                     || !string.IsNullOrEmpty(profile.PublicKey);

        if (!enable || security is "none" or "0")
            return;

        var tls = new JsonObject
        {
            ["enabled"] = true,
            ["server_name"] = profile.Sni ?? profile.Host ?? profile.Address,
            ["insecure"] = false,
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
        string? ruleSetDir = null, ChainHop? chain = null)
    {
        var mode = settings.RoutingMode;
        var rules = new JsonArray();

        if (settings.SniffingEnabled)
            rules.Add(new JsonObject { ["action"] = "sniff" });

        if (chain is not null)
        {
            // The chained Xray dials the server itself; its packets must not loop back into the tunnel.
            rules.Add(new JsonObject
            {
                ["process_name"] = new JsonArray(chain.ProcessName),
                ["outbound"] = DirectTag,
            });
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

        if (mode == RoutingMode.Smart && routeRules is not null)
        {
            foreach (var rule in routeRules.Where(r => r.Enabled).OrderBy(r => r.SortOrder))
            {
                var mapped = MapRule(rule);
                if (mapped is not null)
                    rules.Add(mapped);
            }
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
public sealed record ChainHop(int SocksPort, string ProcessName, IReadOnlyList<string> ServerIps);
