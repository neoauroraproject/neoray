using System.Text.Json;
using Neoray.Protocols.Models;

namespace Neoray.Engine.Services;

/// <summary>
/// Share-link parameters the parser keeps in <see cref="ProxyProfile.ExtraJson"/> (insecure, obfs,
/// headerType, grpc mode, WireGuard peer data…). Read case-insensitively; a bad blob reads as empty.
/// </summary>
internal static class ProfileExtras
{
    public static string? Get(ProxyProfile profile, params string[] keys)
    {
        if (string.IsNullOrWhiteSpace(profile.ExtraJson))
            return null;
        try
        {
            using var doc = JsonDocument.Parse(profile.ExtraJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return null;
            foreach (var key in keys)
            {
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    if (!prop.Name.Equals(key, StringComparison.OrdinalIgnoreCase))
                        continue;
                    var value = prop.Value.ValueKind switch
                    {
                        JsonValueKind.String => prop.Value.GetString(),
                        JsonValueKind.Null or JsonValueKind.Undefined => null,
                        _ => prop.Value.GetRawText(),
                    };
                    if (!string.IsNullOrWhiteSpace(value))
                        return value.Trim();
                }
            }
        }
        catch (JsonException)
        {
            // Hand-edited or legacy value: treat as no extras.
        }
        return null;
    }

    public static bool Flag(ProxyProfile profile, params string[] keys) =>
        Get(profile, keys) is { } v && (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase));

    public static int? Int(ProxyProfile profile, params string[] keys) =>
        int.TryParse(Get(profile, keys), out var n) ? n : null;

    /// <summary>"Skip certificate check" in any of the spellings share links use.</summary>
    public static bool Insecure(ProxyProfile profile) =>
        Flag(profile, "allowInsecure", "insecure", "allow_insecure", "skip-cert-verify");

    /// <summary>TCP "http" header obfuscation (headerType=http, or VMess JSON "type":"http").</summary>
    public static string? HeaderType(ProxyProfile profile) =>
        Get(profile, "headerType", "type") is { } t && !t.Equals("none", StringComparison.OrdinalIgnoreCase) ? t.ToLowerInvariant() : null;
}
