namespace Neoray.Engine.Services;

/// <summary>
/// Parses neoray:// deep links (addsub / add / route) — Throne-inspired.
/// </summary>
public static class DeeplinkService
{
    public static bool TryParse(string? url, out DeeplinkAction action, out string payload)
    {
        action = DeeplinkAction.Unknown;
        payload = "";
        if (string.IsNullOrWhiteSpace(url))
            return false;

        url = url.Trim();
        const string prefix = "neoray://";
        if (!url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return false;

        var rest = url[prefix.Length..];
        var slash = rest.IndexOf('/');
        if (slash <= 0 || slash >= rest.Length - 1)
            return false;

        var cmd = rest[..slash];
        payload = rest[(slash + 1)..];
        action = cmd.ToLowerInvariant() switch
        {
            "addsub" => DeeplinkAction.AddSubscription,
            "add" => DeeplinkAction.AddProfile,
            "route" => DeeplinkAction.ImportRoute,
            "remoteroute" => DeeplinkAction.RemoteRoute,
            _ => DeeplinkAction.Unknown
        };
        return action != DeeplinkAction.Unknown;
    }

    public static string? DecodePayload(string payload)
    {
        static string? TryDecode(string value)
        {
            try
            {
                var bytes = Convert.FromBase64String(value);
                return System.Text.Encoding.UTF8.GetString(bytes);
            }
            catch
            {
                return null;
            }
        }

        return TryDecode(payload.Replace('-', '+').Replace('_', '/'))
               ?? TryDecode(payload);
    }
}

public enum DeeplinkAction
{
    Unknown,
    AddSubscription,
    AddProfile,
    ImportRoute,
    RemoteRoute
}
