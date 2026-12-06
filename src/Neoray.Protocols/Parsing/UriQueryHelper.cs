using System.Text;

namespace Neoray.Protocols.Parsing;

/// <summary>
/// Helpers for decoding share-link URI query strings and fragments.
/// </summary>
public static class UriQueryHelper
{
    /// <summary>
    /// Parses a query string (with or without leading '?') into a case-insensitive dictionary.
    /// Values are URL-decoded. Duplicate keys keep the last value.
    /// </summary>
    public static Dictionary<string, string> ParseQuery(string? query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(query))
            return result;

        var trimmed = query.Trim();
        if (trimmed.StartsWith('?'))
            trimmed = trimmed[1..];

        if (trimmed.Length == 0)
            return result;

        foreach (var pair in trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            string key;
            string value;
            if (eq < 0)
            {
                key = UrlDecode(pair);
                value = string.Empty;
            }
            else
            {
                key = UrlDecode(pair[..eq]);
                value = UrlDecode(pair[(eq + 1)..]);
            }

            if (string.IsNullOrEmpty(key))
                continue;

            result[key] = value;
        }

        return result;
    }

    /// <summary>
    /// Gets a query value by key, or <paramref name="defaultValue"/> when missing/empty.
    /// </summary>
    public static string? Get(IReadOnlyDictionary<string, string> query, string key, string? defaultValue = null)
    {
        if (query.TryGetValue(key, out var value) && !string.IsNullOrEmpty(value))
            return value;

        return defaultValue;
    }

    /// <summary>
    /// Tries several alternate query key names; returns the first non-empty match.
    /// </summary>
    public static string? GetAny(IReadOnlyDictionary<string, string> query, params string[] keys)
    {
        foreach (var key in keys)
        {
            var value = Get(query, key);
            if (!string.IsNullOrEmpty(value))
                return value;
        }

        return null;
    }

    /// <summary>
    /// Decodes a URI fragment (#name) as the display name.
    /// </summary>
    public static string DecodeFragment(string? fragment)
    {
        if (string.IsNullOrEmpty(fragment))
            return string.Empty;

        var value = fragment.StartsWith('#') ? fragment[1..] : fragment;
        return UrlDecode(value);
    }

    /// <summary>
    /// URL-decodes a single component; returns the original string on failure.
    /// </summary>
    public static string UrlDecode(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        try
        {
            return Uri.UnescapeDataString(value.Replace('+', ' '));
        }
        catch (UriFormatException)
        {
            return value;
        }
    }

    /// <summary>
    /// Decodes standard or URL-safe Base64 (padding optional).
    /// </summary>
    public static bool TryDecodeBase64(string input, out byte[] bytes)
    {
        bytes = [];
        if (string.IsNullOrWhiteSpace(input))
            return false;

        var s = input.Trim()
            .Replace('-', '+')
            .Replace('_', '/')
            .Replace("\r", string.Empty)
            .Replace("\n", string.Empty)
            .Replace(" ", string.Empty);

        switch (s.Length % 4)
        {
            case 2: s += "=="; break;
            case 3: s += "="; break;
        }

        try
        {
            bytes = Convert.FromBase64String(s);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>
    /// Decodes Base64 to UTF-8 text.
    /// </summary>
    public static bool TryDecodeBase64String(string input, out string text)
    {
        text = string.Empty;
        if (!TryDecodeBase64(input, out var bytes))
            return false;

        try
        {
            text = Encoding.UTF8.GetString(bytes);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Splits host:port, supporting IPv6 in brackets: [2001:db8::1]:443
    /// </summary>
    public static bool TrySplitHostPort(string hostPort, out string host, out int port)
    {
        host = string.Empty;
        port = 0;

        if (string.IsNullOrWhiteSpace(hostPort))
            return false;

        hostPort = hostPort.Trim();

        if (hostPort.StartsWith('['))
        {
            var end = hostPort.IndexOf(']');
            if (end < 0)
                return false;

            host = hostPort[1..end];
            if (end + 1 >= hostPort.Length || hostPort[end + 1] != ':')
                return false;

            return int.TryParse(hostPort[(end + 2)..], out port) && port is > 0 and <= 65535;
        }

        var colon = hostPort.LastIndexOf(':');
        if (colon <= 0 || colon == hostPort.Length - 1)
            return false;

        host = hostPort[..colon];
        return int.TryParse(hostPort[(colon + 1)..], out port) && port is > 0 and <= 65535;
    }

    /// <summary>
    /// Serializes remaining query keys into a compact JSON object string for ExtraJson.
    /// </summary>
    public static string? ToExtraJson(IReadOnlyDictionary<string, string> query, params string[] consumedKeys)
    {
        var consumed = new HashSet<string>(consumedKeys, StringComparer.OrdinalIgnoreCase);
        var leftover = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (key, value) in query)
        {
            if (consumed.Contains(key))
                continue;
            if (string.IsNullOrEmpty(value))
                continue;
            leftover[key] = value;
        }

        if (leftover.Count == 0)
            return null;

        var sb = new StringBuilder();
        sb.Append('{');
        var first = true;
        foreach (var (key, value) in leftover)
        {
            if (!first)
                sb.Append(',');
            first = false;
            sb.Append('"').Append(EscapeJson(key)).Append("\":\"").Append(EscapeJson(value)).Append('"');
        }

        sb.Append('}');
        return sb.ToString();
    }

    private static string EscapeJson(string value) =>
        value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\t", "\\t", StringComparison.Ordinal);
}
