using System.Text;
using System.Text.Json;
using Neoray.Protocols.Models;

namespace Neoray.Protocols.Parsing;

/// <summary>
/// Parses subscription HTTP response bodies into <see cref="ProxyProfile"/> lists.
/// Supports plain text link lists, Base64-encoded lists, and minimal sing-box JSON.
/// </summary>
public static class SubscriptionBodyParser
{
    /// <summary>
    /// Parses subscription content from a raw byte payload.
    /// When <paramref name="contentType"/> hints at JSON, JSON parsing is preferred.
    /// </summary>
    public static List<ProxyProfile> Parse(byte[]? content, string? contentType = null)
    {
        if (content is null || content.Length == 0)
            return [];

        // Strip UTF-8 BOM if present.
        var offset = content.Length >= 3
                     && content[0] == 0xEF
                     && content[1] == 0xBB
                     && content[2] == 0xBF
            ? 3
            : 0;

        string text;
        try
        {
            text = Encoding.UTF8.GetString(content, offset, content.Length - offset);
        }
        catch
        {
            return [];
        }

        return Parse(text, contentType);
    }

    /// <summary>
    /// Parses subscription content from a string.
    /// </summary>
    public static List<ProxyProfile> Parse(string? content, string? contentType = null)
    {
        if (string.IsNullOrWhiteSpace(content))
            return [];

        var text = content.Trim().Trim('\uFEFF');

        // A whole WireGuard .conf or OpenVPN .ovpn file is one server, not a list of links.
        if (VpnConfigParser.ParseConfigFile(text) is { } file)
            return [file];

        var prefersJson = IsJsonContentType(contentType) || LooksLikeJson(text);

        if (prefersJson)
        {
            var fromJson = TryParseSingBoxOutbounds(text);
            if (fromJson.Count > 0)
                return fromJson;
        }

        // Plain / Base64 share-link lists.
        var fromLinks = ShareLinkParser.ParseMany(text);
        if (fromLinks.Count > 0)
            return fromLinks;

        // Last resort: JSON even without content-type hint.
        if (!prefersJson)
        {
            var fromJson = TryParseSingBoxOutbounds(text);
            if (fromJson.Count > 0)
                return fromJson;
        }

        return [];
    }

    private static bool IsJsonContentType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
            return false;

        var ct = contentType.Trim();
        return ct.Contains("json", StringComparison.OrdinalIgnoreCase)
               || ct.Contains("javascript", StringComparison.OrdinalIgnoreCase);
    }

    private static bool LooksLikeJson(string text)
    {
        var t = text.TrimStart();
        return t.StartsWith('{') || t.StartsWith('[');
    }

    /// <summary>
    /// Minimal sing-box style: { "outbounds": [ { "type": "...", ... }, ... ] }
    /// Also accepts a bare array of outbound objects.
    /// </summary>
    private static List<ProxyProfile> TryParseSingBoxOutbounds(string text)
    {
        var results = new List<ProxyProfile>();

        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;

            JsonElement outbounds;
            if (root.ValueKind == JsonValueKind.Array)
            {
                outbounds = root;
            }
            else if (root.ValueKind == JsonValueKind.Object
                     && root.TryGetProperty("outbounds", out var arr)
                     && arr.ValueKind == JsonValueKind.Array)
            {
                outbounds = arr;
            }
            else
            {
                return results;
            }

            foreach (var item in outbounds.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                    continue;

                var profile = MapOutbound(item);
                if (profile is not null)
                    results.Add(profile);
            }
        }
        catch (JsonException)
        {
            return [];
        }

        return results;
    }

    private static ProxyProfile? MapOutbound(JsonElement item)
    {
        var typeText = GetString(item, "type");
        if (string.IsNullOrWhiteSpace(typeText))
            return null;

        // Skip non-proxy outbounds.
        if (typeText is "direct" or "block" or "dns" or "selector" or "urltest" or "relay")
            return null;

        if (!TryMapProtocol(typeText, out var protocol))
            return null;

        var tag = GetString(item, "tag") ?? typeText;
        var server = GetString(item, "server", "address", "hostname");
        if (string.IsNullOrWhiteSpace(server))
            return null;

        var port = GetInt(item, "server_port", "port");
        if (port is null or <= 0 or > 65535)
            return null;

        var profile = new ProxyProfile
        {
            Name = tag,
            Type = protocol,
            Address = server,
            Port = port.Value,
            Uuid = GetString(item, "uuid", "id"),
            Password = GetString(item, "password", "auth", "private_key"),
            Username = GetString(item, "username", "user"),
            Encryption = GetString(item, "method", "encryption"),
            Flow = GetString(item, "flow"),
            Network = GetTransport(item),
            Security = GetSecurity(item),
            Sni = GetNestedString(item, "tls", "server_name")
                  ?? GetNestedString(item, "tls", "sni")
                  ?? GetString(item, "sni", "server_name"),
            Fp = GetNestedString(item, "tls", "utls", "fingerprint")
                 ?? GetString(item, "fingerprint", "fp"),
            Alpn = GetAlpn(item),
            PublicKey = GetNestedString(item, "tls", "reality", "public_key")
                        ?? GetString(item, "public_key", "pbk"),
            ShortId = GetNestedString(item, "tls", "reality", "short_id")
                      ?? GetString(item, "short_id", "sid"),
            Path = GetNestedString(item, "transport", "path")
                   ?? GetString(item, "path"),
            Host = GetNestedString(item, "transport", "headers", "Host")
                   ?? GetNestedString(item, "transport", "host")
                   ?? GetString(item, "host"),
            ServiceName = GetNestedString(item, "transport", "service_name")
                          ?? GetString(item, "service_name"),
            ExtraJson = item.GetRawText(),
            RawShareLink = null,
        };

        return profile;
    }

    private static bool TryMapProtocol(string type, out ProtocolType protocol)
    {
        protocol = ProtocolType.Custom;
        switch (type.Trim().ToLowerInvariant())
        {
            case "vmess":
                protocol = ProtocolType.VMess;
                return true;
            case "vless":
                protocol = ProtocolType.VLESS;
                return true;
            case "shadowsocks":
            case "ss":
                protocol = ProtocolType.Shadowsocks;
                return true;
            case "trojan":
                protocol = ProtocolType.Trojan;
                return true;
            case "hysteria":
                protocol = ProtocolType.Hysteria;
                return true;
            case "hysteria2":
            case "hy2":
                protocol = ProtocolType.Hysteria2;
                return true;
            case "tuic":
                protocol = ProtocolType.TUIC;
                return true;
            case "wireguard":
                protocol = ProtocolType.WireGuard;
                return true;
            case "socks":
            case "socks5":
                protocol = ProtocolType.Socks;
                return true;
            case "http":
                protocol = ProtocolType.Http;
                return true;
            case "anytls":
                protocol = ProtocolType.Anytls;
                return true;
            case "naive":
                protocol = ProtocolType.Naive;
                return true;
            default:
                return false;
        }
    }

    private static string? GetTransport(JsonElement item)
    {
        var network = GetString(item, "network");
        if (!string.IsNullOrEmpty(network))
            return network;

        var transportType = GetNestedString(item, "transport", "type");
        return transportType;
    }

    private static string? GetSecurity(JsonElement item)
    {
        if (item.TryGetProperty("tls", out var tls) && tls.ValueKind == JsonValueKind.Object)
        {
            if (tls.TryGetProperty("enabled", out var enabled)
                && enabled.ValueKind == JsonValueKind.False)
            {
                return "none";
            }

            if (tls.TryGetProperty("reality", out var reality)
                && reality.ValueKind == JsonValueKind.Object)
            {
                var realityEnabled = !reality.TryGetProperty("enabled", out var re)
                                     || re.ValueKind != JsonValueKind.False;
                if (realityEnabled)
                    return "reality";
            }

            return "tls";
        }

        return GetString(item, "security", "tls");
    }

    private static string? GetAlpn(JsonElement item)
    {
        var nested = GetNestedElement(item, "tls", "alpn");
        if (nested is { ValueKind: JsonValueKind.Array } arr)
        {
            var parts = new List<string>();
            foreach (var el in arr.EnumerateArray())
            {
                if (el.ValueKind == JsonValueKind.String)
                {
                    var s = el.GetString();
                    if (!string.IsNullOrEmpty(s))
                        parts.Add(s);
                }
            }

            if (parts.Count > 0)
                return string.Join(",", parts);
        }

        return GetString(item, "alpn");
    }

    private static string? GetString(JsonElement element, params string[] names)
    {
        foreach (var name in names)
        {
            if (!element.TryGetProperty(name, out var prop))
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

    private static int? GetInt(JsonElement element, params string[] names)
    {
        foreach (var name in names)
        {
            if (!element.TryGetProperty(name, out var prop))
                continue;

            if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var n))
                return n;

            if (prop.ValueKind == JsonValueKind.String
                && int.TryParse(prop.GetString(), out var parsed))
            {
                return parsed;
            }
        }

        return null;
    }

    private static string? GetNestedString(JsonElement element, params string[] path)
    {
        var current = GetNestedElement(element, path);
        if (current is null)
            return null;

        return current.Value.ValueKind switch
        {
            JsonValueKind.String => current.Value.GetString(),
            JsonValueKind.Number => current.Value.ToString(),
            _ => null,
        };
    }

    private static JsonElement? GetNestedElement(JsonElement element, params string[] path)
    {
        var current = element;
        foreach (var segment in path)
        {
            if (current.ValueKind != JsonValueKind.Object
                || !current.TryGetProperty(segment, out var next))
            {
                return null;
            }

            current = next;
        }

        return current;
    }
}
