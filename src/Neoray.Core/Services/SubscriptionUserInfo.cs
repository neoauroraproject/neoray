using System.Globalization;

using System.Text;

namespace Neoray.Engine.Services;

/// <summary>
/// Quota a subscription panel reports in its <c>subscription-userinfo</c> response header
/// (Marzban, 3x-ui, Hiddify, Sanaei and friends all send it):
/// <c>upload=123; download=456; total=789; expire=1735689600</c>.
/// <c>total=0</c> means unlimited data, <c>expire=0</c> (or missing) means no expiry.
/// </summary>
public sealed record SubscriptionUserInfo(long Upload, long Download, long Total, DateTimeOffset? Expire)
{
    public long Used => Upload + Download;

    public bool HasDataLimit => Total > 0;

    /// <summary>Never negative: a panel that lets you go over still shows zero left.</summary>
    public long Remaining => HasDataLimit ? Math.Max(0, Total - Used) : 0;

    public static SubscriptionUserInfo? TryParse(string? header)
    {
        if (string.IsNullOrWhiteSpace(header))
            return null;

        long up = 0, down = 0, total = 0;
        DateTimeOffset? expire = null;
        var any = false;

        foreach (var part in header.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0)
                continue;
            var key = part[..eq].Trim().ToLowerInvariant();
            var raw = part[(eq + 1)..].Trim().Trim('"');
            // Some panels send floats ("1.2e10") or decimals: read as double, keep whole bytes.
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || value < 0)
                continue;
            var n = (long)Math.Min(value, long.MaxValue);
            switch (key)
            {
                case "upload": up = n; any = true; break;
                case "download": down = n; any = true; break;
                case "total": total = n; any = true; break;
                case "expire":
                    any = true;
                    if (n > 0)
                    {
                        // Seconds, but a few panels send milliseconds.
                        if (n > 100_000_000_000)
                            n /= 1000;
                        try { expire = DateTimeOffset.FromUnixTimeSeconds(n); }
                        catch (ArgumentOutOfRangeException) { expire = null; }
                    }
                    break;
            }
        }

        return any ? new SubscriptionUserInfo(up, down, total, expire) : null;
    }
}

/// <summary>Everything a panel tells us about the subscription besides its servers.</summary>
public sealed record SubscriptionHeaders(
    SubscriptionUserInfo? UserInfo,
    string? Title,
    string? WebPageUrl,
    string? SupportUrl,
    int? UpdateIntervalHours)
{
    public static SubscriptionHeaders From(HttpResponseMessage response)
    {
        string? Get(string name)
        {
            if (response.Headers.TryGetValues(name, out var v))
                return v.FirstOrDefault();
            if (response.Content.Headers.TryGetValues(name, out var c))
                return c.FirstOrDefault();
            return null;
        }

        int? interval = int.TryParse(Get("profile-update-interval"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var h) && h > 0
            ? h
            : null;

        return new SubscriptionHeaders(
            SubscriptionUserInfo.TryParse(Get("subscription-userinfo")),
            DecodeTitle(Get("profile-title")),
            SafeUrl(Get("profile-web-page-url")),
            SafeUrl(Get("support-url")),
            interval);
    }

    /// <summary><c>profile-title</c> is plain text or <c>base64:...</c> (UTF-8 names like Persian ones).</summary>
    public static string? DecodeTitle(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        raw = raw.Trim();
        if (raw.StartsWith("base64:", StringComparison.OrdinalIgnoreCase))
        {
            try { return Encoding.UTF8.GetString(Convert.FromBase64String(raw[7..].Trim())).Trim(); }
            catch (FormatException) { return null; }
        }

        return raw;
    }

    /// <summary>Only http(s) links are kept: the UI opens them in a browser.</summary>
    public static string? SafeUrl(string? raw) =>
        Uri.TryCreate(raw?.Trim(), UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp)
            ? u.ToString()
            : null;
}

/// <summary>One saved reading of a subscription's quota.</summary>
public sealed record UsageSnapshot(DateTimeOffset TakenUtc, long Upload, long Download, long Total, DateTimeOffset? Expire)
{
    public long Used => Upload + Download;
}

/// <summary>Bytes this device sent through one server on one local day.</summary>
public sealed record DailyTraffic(string GroupId, string ProfileKey, string ProfileName, DateOnly Day, long Up, long Down)
{
    public long Total => Up + Down;
}

/// <summary>Provider details saved for a subscription.</summary>
public sealed record SubscriptionMeta(string GroupId, string? Title, string? WebPageUrl, string? SupportUrl, int? UpdateIntervalHours);
