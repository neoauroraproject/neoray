using System.Text.Json;
using System.Text.Json.Nodes;
using Neoray.Protocols.Models;

namespace Neoray.Protocols.Parsing;

/// <summary>Reads and changes single values of <see cref="ProxyProfile.ExtraJson"/> (a flat JSON object).</summary>
public static class ExtraJson
{
    /// <summary>"Don't check the certificate" in every spelling links use; the first one is what Neoray writes.</summary>
    public static readonly string[] InsecureKeys = ["allowInsecure", "insecure", "allow_insecure", "skip-cert-verify"];

    /// <summary>
    /// Set when the user flipped the certificate switch by hand ("1" on, "0" off): a subscription
    /// refresh then keeps that choice. Never written into a share link.
    /// </summary>
    public const string UserInsecureKey = "neorayUserInsecure";

    private static JsonObject Read(string? json)
    {
        try
        {
            return string.IsNullOrWhiteSpace(json) ? [] : JsonNode.Parse(json) as JsonObject ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static string? Get(ProxyProfile p, params string[] keys)
    {
        var o = Read(p.ExtraJson);
        foreach (var key in keys)
        {
            foreach (var (name, value) in o)
            {
                if (!name.Equals(key, StringComparison.OrdinalIgnoreCase) || value is null)
                    continue;
                var text = value is JsonValue v && v.TryGetValue<string>(out var s) ? s : value.ToJsonString();
                if (!string.IsNullOrWhiteSpace(text))
                    return text.Trim();
            }
        }
        return null;
    }

    public static void Set(ProxyProfile p, string key, string? value)
    {
        var o = Read(p.ExtraJson);
        foreach (var name in o.Select(kv => kv.Key).Where(k => k.Equals(key, StringComparison.OrdinalIgnoreCase)).ToList())
            o.Remove(name);
        if (!string.IsNullOrEmpty(value))
            o[key] = value;
        p.ExtraJson = o.Count == 0 ? null : o.ToJsonString();
    }

    public static bool IsInsecure(ProxyProfile p) =>
        Get(p, InsecureKeys) is { } v && (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase));

    public static void SetInsecure(ProxyProfile p, bool on)
    {
        foreach (var key in InsecureKeys)
            Set(p, key, null);
        if (on)
            Set(p, InsecureKeys[0], "1");
    }

    /// <summary>The extras as text pairs, for writing a link from scratch.</summary>
    internal static IEnumerable<KeyValuePair<string, string>> Pairs(ProxyProfile p)
    {
        foreach (var (name, value) in Read(p.ExtraJson))
        {
            if (value is null || name == UserInsecureKey)
                continue;
            var text = value is JsonValue v && v.TryGetValue<string>(out var s) ? s : value.ToJsonString();
            if (!string.IsNullOrEmpty(text))
                yield return new(name, text);
        }
    }
}
