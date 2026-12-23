using System.Text.Json;
using System.Text.Json.Nodes;
using Neoray.Engine.Models;
using Neoray.Protocols.Models;

namespace Neoray.Engine.Services;

/// <summary>
/// Builds a minimal Xray-core JSON config for VLESS / VMess / Trojan / Shadowsocks.
/// </summary>
public sealed class XrayConfigBuilder
{
    public const string ProxyTag = "proxy";
    public const string DirectTag = "direct";
    public const string BlockTag = "block";

    /// <summary>Folder Xray loads geoip.dat / geosite.dat from; used to skip missing geosite lists.</summary>
    public string? GeoDir { get; init; }

    public string Build(
        ProxyProfile profile,
        AppSettings settings,
        IEnumerable<RouteRule>? routeRules = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(settings);

        if (profile.Type is ProtocolType.Hysteria2 or ProtocolType.Hysteria or ProtocolType.TUIC or ProtocolType.Anytls)
            throw new NotSupportedException($"Protocol {profile.Type} requires sing-box, not Xray.");

        var root = new JsonObject
        {
            ["log"] = new JsonObject
            {
                ["loglevel"] = "warning",
            },
            ["inbounds"] = new JsonArray
            {
                new JsonObject
                {
                    ["tag"] = "socks-in",
                    ["port"] = settings.MixedPort,
                    ["listen"] = "127.0.0.1",
                    ["protocol"] = "mixed",
                    ["settings"] = new JsonObject
                    {
                        ["udp"] = true,
                    },
                    ["sniffing"] = new JsonObject
                    {
                        ["enabled"] = true,
                        ["destOverride"] = new JsonArray("http", "tls", "quic"),
                    },
                },
                new JsonObject
                {
                    ["tag"] = "http-in",
                    ["port"] = settings.HttpPort,
                    ["listen"] = "127.0.0.1",
                    ["protocol"] = "http",
                    ["sniffing"] = new JsonObject
                    {
                        ["enabled"] = true,
                        ["destOverride"] = new JsonArray("http", "tls"),
                    },
                },
            },
            ["outbounds"] = new JsonArray
            {
                BuildProxyOutbound(profile),
                new JsonObject
                {
                    ["tag"] = DirectTag,
                    ["protocol"] = "freedom",
                    ["settings"] = new JsonObject(),
                },
                new JsonObject
                {
                    ["tag"] = BlockTag,
                    ["protocol"] = "blackhole",
                    ["settings"] = new JsonObject(),
                },
            },
            ["routing"] = BuildRouting(settings.RoutingMode, routeRules, settings.DirectCountries, GeoDir),
            ["dns"] = new JsonObject
            {
                ["servers"] = new JsonArray(
                    settings.RemoteDns,
                    settings.DirectDns),
            },
        };

        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>One server as a complete config to share ("remarks" is the name other apps show).</summary>
    public static JsonObject BuildStandalone(ProxyProfile profile, int port) => new()
    {
        ["remarks"] = profile.Name,
        ["log"] = new JsonObject { ["loglevel"] = "warning" },
        ["inbounds"] = new JsonArray
        {
            new JsonObject
            {
                ["tag"] = "socks", ["listen"] = "127.0.0.1", ["port"] = port, ["protocol"] = "socks",
                ["settings"] = new JsonObject { ["udp"] = true },
                ["sniffing"] = new JsonObject { ["enabled"] = true, ["destOverride"] = new JsonArray("http", "tls", "quic") },
            },
            new JsonObject { ["tag"] = "http", ["listen"] = "127.0.0.1", ["port"] = port + 1, ["protocol"] = "http" },
        },
        ["outbounds"] = new JsonArray
        {
            BuildProxyOutbound(profile),
            new JsonObject { ["tag"] = DirectTag, ["protocol"] = "freedom" },
            new JsonObject { ["tag"] = BlockTag, ["protocol"] = "blackhole" },
        },
    };

    /// <summary>
    /// Minimal Xray for a TUN chain: one SOCKS inbound on loopback, everything to the server.
    /// Routing, DNS and country rules stay with sing-box in front of it.
    /// </summary>
    public string BuildChainHelper(ProxyProfile profile, int socksPort)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var root = new JsonObject
        {
            ["log"] = new JsonObject { ["loglevel"] = "warning" },
            ["inbounds"] = new JsonArray
            {
                new JsonObject
                {
                    ["tag"] = "chain-in",
                    ["port"] = socksPort,
                    ["listen"] = "127.0.0.1",
                    ["protocol"] = "socks",
                    ["settings"] = new JsonObject { ["udp"] = true, ["ip"] = "127.0.0.1" },
                },
            },
            ["outbounds"] = new JsonArray { BuildProxyOutbound(profile) },
        };
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    private static JsonObject BuildProxyOutbound(ProxyProfile profile)
    {
        var outbound = profile.Type switch
        {
            ProtocolType.VLESS => BuildVless(profile),
            ProtocolType.VMess => BuildVmess(profile),
            ProtocolType.Trojan => BuildTrojan(profile),
            ProtocolType.Shadowsocks => BuildShadowsocks(profile),
            ProtocolType.Socks => BuildSocks(profile),
            _ => throw new NotSupportedException($"Protocol {profile.Type} is not supported by Xray builder."),
        };

        outbound["tag"] = ProxyTag;
        return outbound;
    }

    // Server and user sit directly in "settings". Xray 26.12 removed the older "vnext" / "servers"
    // lists and refuses to start on them; the flat form also works on the versions before it.
    private static JsonObject Outbound(string protocol, ProxyProfile profile, JsonObject? stream, params (string Key, string? Value)[] user)
    {
        var settings = new JsonObject
        {
            ["address"] = profile.Address,
            ["port"] = profile.Port,
        };
        foreach (var (key, value) in user)
        {
            if (value is not null)
                settings[key] = value;
        }
        var outbound = new JsonObject { ["protocol"] = protocol, ["settings"] = settings };
        if (stream is not null)
            outbound["streamSettings"] = stream;
        return outbound;
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;

    private static JsonObject BuildVless(ProxyProfile profile) =>
        Outbound("vless", profile, BuildStreamSettings(profile),
            ("id", profile.Uuid ?? string.Empty),
            ("encryption", string.IsNullOrWhiteSpace(profile.Encryption) ? "none" : profile.Encryption.Trim()),
            ("flow", NullIfEmpty(profile.Flow)));

    private static JsonObject BuildVmess(ProxyProfile profile) =>
        Outbound("vmess", profile, BuildStreamSettings(profile),
            ("id", profile.Uuid ?? string.Empty),
            ("security", NullIfEmpty(profile.Encryption) ?? "auto"));

    private static JsonObject BuildTrojan(ProxyProfile profile) =>
        Outbound("trojan", profile, BuildStreamSettings(profile, defaultTls: true),
            ("password", profile.Password ?? profile.Uuid ?? string.Empty));

    private static JsonObject BuildShadowsocks(ProxyProfile profile) =>
        Outbound("shadowsocks", profile, null,
            ("method", NullIfEmpty(profile.Encryption) ?? "aes-128-gcm"),
            ("password", profile.Password ?? string.Empty));

    private static JsonObject BuildSocks(ProxyProfile profile) =>
        string.IsNullOrEmpty(profile.Username)
            ? Outbound("socks", profile, null)
            : Outbound("socks", profile, null, ("user", profile.Username), ("pass", profile.Password ?? string.Empty));

    private static JsonObject BuildStreamSettings(ProxyProfile profile, bool defaultTls = false)
    {
        var network = (profile.Network ?? "tcp").ToLowerInvariant();
        if (network is "websocket")
            network = "ws";

        var stream = new JsonObject
        {
            ["network"] = network,
        };

        switch (network)
        {
            case "ws":
                stream["wsSettings"] = new JsonObject
                {
                    ["path"] = profile.Path ?? "/",
                    ["headers"] = string.IsNullOrEmpty(profile.Host)
                        ? null
                        : new JsonObject { ["Host"] = profile.Host },
                };
                break;
            case "grpc":
                stream["grpcSettings"] = new JsonObject
                {
                    ["serviceName"] = profile.ServiceName ?? profile.Path ?? string.Empty,
                    ["multiMode"] = string.Equals(ProfileExtras.Get(profile, "mode"), "multi", StringComparison.OrdinalIgnoreCase),
                };
                break;
            case "httpupgrade":
                var upgrade = new JsonObject { ["path"] = profile.Path ?? "/" };
                if (!string.IsNullOrEmpty(profile.Host))
                    upgrade["host"] = profile.Host;
                stream["httpupgradeSettings"] = upgrade;
                break;
            case "kcp" or "mkcp":
                // Xray 26 removed mKCP's header types and seed (moved to "finalmask"); plain mKCP
                // still works, and a server that relies on a header needs a newer share link.
                stream["network"] = "kcp";
                stream["kcpSettings"] = new JsonObject();
                break;
            case "tcp" or "raw" when ProfileExtras.HeaderType(profile) == "http":
                // TCP with HTTP/1.1 header camouflage (headerType=http).
                stream["network"] = "tcp";
                var hosts = string.IsNullOrEmpty(profile.Host)
                    ? new JsonArray()
                    : new JsonArray(profile.Host.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Select(h => (JsonNode)JsonValue.Create(h)!).ToArray());
                stream["tcpSettings"] = new JsonObject
                {
                    ["header"] = new JsonObject
                    {
                        ["type"] = "http",
                        ["request"] = new JsonObject
                        {
                            ["path"] = new JsonArray(profile.Path ?? "/"),
                            ["headers"] = new JsonObject { ["Host"] = hosts },
                        },
                    },
                };
                break;
            case "xhttp" or "splithttp":
                stream["network"] = "xhttp";
                var xhttp = new JsonObject { ["path"] = profile.Path ?? "/", ["mode"] = ProfileExtras.Get(profile, "mode") ?? "auto" };
                if (!string.IsNullOrEmpty(profile.Host))
                    xhttp["host"] = profile.Host;
                // The panel's extra XHTTP settings (padding, header names…): the server expects the same ones.
                if (ProfileExtras.Get(profile, "extra") is { Length: > 1 } extra)
                {
                    try
                    {
                        if (JsonNode.Parse(extra) is JsonObject parsed)
                            xhttp["extra"] = parsed;
                    }
                    catch (JsonException)
                    {
                        // A damaged "extra" shouldn't stop the server from being tried without it.
                    }
                }
                stream["xhttpSettings"] = xhttp;
                break;
            case "h2" or "http":
                stream["network"] = "h2";
                stream["httpSettings"] = new JsonObject
                {
                    ["path"] = profile.Path ?? "/",
                    ["host"] = string.IsNullOrEmpty(profile.Host)
                        ? new JsonArray()
                        : new JsonArray(profile.Host),
                };
                break;
        }

        var security = (profile.Security ?? string.Empty).ToLowerInvariant();
        var enableTls = defaultTls
                        || security is "tls" or "reality"
                        || !string.IsNullOrEmpty(profile.Sni)
                        || !string.IsNullOrEmpty(profile.PublicKey);

        if (enableTls && security is not ("none" or "0"))
        {
            if (security == "reality" || !string.IsNullOrEmpty(profile.PublicKey))
            {
                stream["security"] = "reality";
                stream["realitySettings"] = new JsonObject
                {
                    ["serverName"] = profile.Sni ?? profile.Host ?? profile.Address,
                    ["fingerprint"] = profile.Fp ?? "chrome",
                    ["publicKey"] = profile.PublicKey ?? string.Empty,
                    ["shortId"] = profile.ShortId ?? string.Empty,
                    ["spiderX"] = profile.SpiderX ?? string.Empty,
                };
            }
            else
            {
                stream["security"] = "tls";
                var tls = new JsonObject
                {
                    ["serverName"] = profile.Sni ?? profile.Host ?? profile.Address,
                };
                // Xray removed "allowInsecure" and refuses to start on it. What replaced it comes in the
                // link: the certificate's fingerprint (pcs) or the name it must carry (vcn).
                if (NullIfEmpty(ProfileExtras.Get(profile, "pcs")) is { } pin)
                    tls["pinnedPeerCertSha256"] = pin;
                if (NullIfEmpty(ProfileExtras.Get(profile, "vcn")) is { } certName)
                    tls["verifyPeerCertByName"] = certName;
                if (!string.IsNullOrEmpty(profile.Fp))
                    tls["fingerprint"] = profile.Fp;
                if (!string.IsNullOrEmpty(profile.Alpn))
                {
                    var alpn = new JsonArray();
                    foreach (var part in profile.Alpn.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        alpn.Add(part);
                    tls["alpn"] = alpn;
                }

                stream["tlsSettings"] = tls;
            }
        }

        return stream;
    }

    private static JsonObject BuildRouting(RoutingMode mode, IEnumerable<RouteRule>? routeRules, IEnumerable<string>? directCountries = null, string? geoDir = null)
    {
        var rules = new JsonArray
        {
            new JsonObject
            {
                ["type"] = "field",
                ["ip"] = new JsonArray("geoip:private"),
                ["outboundTag"] = DirectTag,
            },
        };

        if (mode == RoutingMode.Smart && routeRules is not null)
        {
            foreach (var rule in routeRules.Where(r => r.Enabled).OrderBy(r => r.SortOrder))
            {
                var mapped = MapRule(rule);
                if (mapped is not null)
                    rules.Add(mapped);
            }
        }

        if (mode == RoutingMode.Smart)
            AddCountryRules(rules, directCountries, geoDir);

        var domainStrategy = "AsIs";
        var final = mode switch
        {
            RoutingMode.Direct => DirectTag,
            RoutingMode.Global => ProxyTag,
            _ => ProxyTag,
        };

        // Xray uses ordered rules; append a catch-all via domain port when needed is unnecessary —
        // unmatched uses the first outbound. Keep proxy as first outbound; for Direct mode reorder
        // is handled by a final rule.
        if (mode == RoutingMode.Direct)
        {
            rules.Add(new JsonObject
            {
                ["type"] = "field",
                ["network"] = "tcp,udp",
                ["outboundTag"] = DirectTag,
            });
        }
        else if (mode == RoutingMode.Global)
        {
            rules.Add(new JsonObject
            {
                ["type"] = "field",
                ["network"] = "tcp,udp",
                ["outboundTag"] = ProxyTag,
            });
        }

        return new JsonObject
        {
            ["domainStrategy"] = domainStrategy,
            ["rules"] = rules,
        };
    }

    private static JsonObject? MapRule(RouteRule rule)
    {
        var outbound = rule.Action switch
        {
            RuleAction.Direct => DirectTag,
            RuleAction.Block => BlockTag,
            _ => ProxyTag,
        };

        var obj = new JsonObject
        {
            ["type"] = "field",
            ["outboundTag"] = outbound,
        };

        switch (rule.MatchType)
        {
            case Models.MatchType.Domain:
                obj["domain"] = new JsonArray($"full:{rule.Pattern}");
                break;
            case Models.MatchType.Suffix:
                obj["domain"] = new JsonArray($"domain:{rule.Pattern}");
                break;
            case Models.MatchType.Keyword:
                obj["domain"] = new JsonArray($"keyword:{rule.Pattern}");
                break;
            case Models.MatchType.IpCidr:
                obj["ip"] = new JsonArray(rule.Pattern);
                break;
            case Models.MatchType.ProcessName:
                // Xray-core does not natively match process names in standard builds.
                return null;
            default:
                return null;
        }

        return obj;
    }

    private static void AddCountryRules(JsonArray rules, IEnumerable<string>? codes, string? geoDir)
    {
        var regions = (codes ?? []).Select(GeoRuleService.Find).OfType<GeoRegion>().Distinct().ToList();
        if (regions.Count == 0)
            return;

        var domains = new JsonArray();
        foreach (var region in regions)
        {
            domains.Add($"domain:{region.Code}");
            // Xray refuses to start on an unknown geosite list, so only reference ones the file has.
            if (region.XrayGeoSite is not null && GeoSiteHas(geoDir, region.XrayGeoSite))
                domains.Add($"geosite:{region.XrayGeoSite}");
        }
        rules.Add(new JsonObject { ["type"] = "field", ["domain"] = domains, ["outboundTag"] = DirectTag });

        if (geoDir is not null && File.Exists(Path.Combine(geoDir, "geoip.dat")))
        {
            rules.Add(new JsonObject
            {
                ["type"] = "field",
                ["ip"] = new JsonArray(regions.Select(r => (JsonNode)JsonValue.Create($"geoip:{r.Code}")!).ToArray()),
                ["outboundTag"] = DirectTag,
            });
        }
    }

    private static readonly Dictionary<string, (DateTime Stamp, byte[] Data)> GeoSiteCache = new();

    /// <summary>Looks for the list name (stored upper-case) inside geosite.dat.</summary>
    internal static bool GeoSiteHas(string? geoDir, string list)
    {
        if (geoDir is null) return false;
        var path = Path.Combine(geoDir, "geosite.dat");
        try
        {
            if (!File.Exists(path)) return false;
            var stamp = File.GetLastWriteTimeUtc(path);
            byte[] data;
            lock (GeoSiteCache)
            {
                if (!GeoSiteCache.TryGetValue(path, out var hit) || hit.Stamp != stamp)
                {
                    hit = (stamp, File.ReadAllBytes(path));
                    GeoSiteCache[path] = hit;
                }
                data = hit.Data;
            }
            var needle = System.Text.Encoding.ASCII.GetBytes(list.ToUpperInvariant());
            // Entry layout: field 1 (0x0A), varint length, then the code itself.
            for (var i = data.AsSpan().IndexOf(needle); i >= 0;)
            {
                if (i >= 2 && data[i - 2] == 0x0A && data[i - 1] == needle.Length)
                    return true;
                var next = data.AsSpan(i + 1).IndexOf(needle);
                i = next < 0 ? -1 : i + 1 + next;
            }
            return false;
        }
        catch (IOException)
        {
            return false;
        }
    }
}
