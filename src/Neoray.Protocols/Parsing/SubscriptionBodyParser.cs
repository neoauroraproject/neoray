using System.Text;
using Neoray.Protocols.Models;

namespace Neoray.Protocols.Parsing;

/// <summary>
/// Parses subscription HTTP response bodies into <see cref="ProxyProfile"/> lists.
/// Supports plain text link lists, Base64-encoded lists, and Xray / sing-box JSON.
/// </summary>
public static class SubscriptionBodyParser
{
    /// <summary>
    /// Parses subscription content from a raw byte payload.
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

        if (JsonConfigParser.LooksLikeJson(text) && JsonConfigParser.Parse(text) is { Count: > 0 } fromJson)
            return fromJson;

        // Plain / Base64 share-link lists.
        var fromLinks = ShareLinkParser.ParseMany(text);
        if (fromLinks.Count > 0)
            return fromLinks;

        // Some panels Base64 the whole JSON config too.
        return UriQueryHelper.TryDecodeBase64String(text, out var decoded) ? JsonConfigParser.Parse(decoded) : [];
    }
}
