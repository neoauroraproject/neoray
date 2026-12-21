namespace Neoray.Engine.Safeguard;

/// <summary>One answer from a single geolocation provider.</summary>
public sealed record GeoSample(
    string Provider,
    string? Ip,
    string? CountryCode,
    string? Country,
    string? City,
    string? Region,
    string? TimeZone,
    string? Isp,
    string? Error)
{
    public bool Success => !string.IsNullOrEmpty(Ip) && Error is null;
}

/// <summary>Consensus over several <see cref="GeoSample"/>s.</summary>
public sealed record GeoVerdict(
    string? Ip,
    string? CountryCode,
    string? Country,
    string? City,
    string? TimeZone,
    string? Isp,
    /// <summary>Share of successful providers that agree on the country, 0..1.</summary>
    double Confidence,
    int Responded,
    IReadOnlyList<GeoSample> Samples)
{
    public bool Success => !string.IsNullOrEmpty(Ip);

    public static GeoVerdict Empty(IReadOnlyList<GeoSample> samples) =>
        new(null, null, null, null, null, null, 0, 0, samples);

    public string Display =>
        !Success ? "Unknown"
        : string.IsNullOrEmpty(City) ? $"{Country ?? CountryCode}"
        : $"{City}, {Country ?? CountryCode}";
}

public enum CheckStatus
{
    Pass,
    Info,
    Warn,
    Fail,
}

public sealed record SafeguardCheck(string Id, string Title, CheckStatus Status, string Detail);

public sealed record SafeguardReport(
    DateTimeOffset At,
    int Score,
    GeoVerdict? Exit,
    GeoVerdict? Home,
    bool KillSwitchActive,
    string? AppliedTimeZone,
    IReadOnlyList<SafeguardCheck> Checks)
{
    public string Grade => Score switch
    {
        >= 90 => "Protected",
        >= 70 => "Mostly protected",
        >= 40 => "At risk",
        _ => "Exposed",
    };

    public static int ComputeScore(IEnumerable<SafeguardCheck> checks)
    {
        var score = 100;
        foreach (var c in checks)
        {
            score -= c.Status switch
            {
                CheckStatus.Fail => 25,
                CheckStatus.Warn => 8,
                _ => 0,
            };
        }

        return Math.Clamp(score, 0, 100);
    }
}
