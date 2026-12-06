using System.Globalization;
using System.Text.RegularExpressions;

namespace Neoray.Engine.Services;

/// <summary>
/// Guesses a server's country from its display name, the way providers usually label nodes:
/// flag emoji ("🇩🇪 Frankfurt"), an ISO code prefix ("DE-F", "us_01"), or a country name
/// ("Germany 2"). Returns a lowercase ISO 3166 alpha-2 code, or null.
/// </summary>
public static partial class CountryHint
{
    private static readonly Lazy<Dictionary<string, string>> NamesToCode = new(BuildNames);
    private static readonly Lazy<HashSet<string>> Codes = new(() => Regions().Select(r => r.TwoLetterISORegionName.ToLowerInvariant()).ToHashSet());

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["uk"] = "gb", ["usa"] = "us", ["america"] = "us", ["england"] = "gb", ["britain"] = "gb",
        ["holland"] = "nl", ["korea"] = "kr", ["russia"] = "ru", ["turkiye"] = "tr", ["turkey"] = "tr", ["czech"] = "cz", ["vietnam"] = "vn", ["uae"] = "ae",
        ["emirates"] = "ae", ["dubai"] = "ae", ["frankfurt"] = "de", ["amsterdam"] = "nl",
        ["london"] = "gb", ["paris"] = "fr", ["istanbul"] = "tr", ["tokyo"] = "jp", ["singapore"] = "sg",
        ["hongkong"] = "hk", ["helsinki"] = "fi", ["stockholm"] = "se", ["warsaw"] = "pl",
    };

    // Two-letter tokens that are protocol / transport words far more often than countries.
    private static readonly HashSet<string> NotCountries = new(StringComparer.OrdinalIgnoreCase)
    {
        "ws", "tc", "ss", "vm", "ip", "id", "no", "to", "do", "me", "in", "is", "it", "at", "be", "by", "my", "so", "tv",
    };

    public static string? FromName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;

        var fromEmoji = FromFlagEmoji(name);
        if (fromEmoji is not null)
            return fromEmoji;

        var tokens = TokenRegex().Matches(name).Select(m => m.Value).ToList();
        foreach (var t in tokens)
        {
            if (Aliases.TryGetValue(t, out var a))
                return a;
            if (NamesToCode.Value.TryGetValue(t.ToLowerInvariant(), out var c))
                return c;
        }

        // A leading ISO code ("DE-F", "us 3") is the strongest short signal; later two-letter
        // tokens are only trusted when they are not common protocol words.
        for (var i = 0; i < tokens.Count; i++)
        {
            var t = tokens[i].ToLowerInvariant();
            if (t.Length != 2 || !Codes.Value.Contains(t))
                continue;
            if (i == 0 || !NotCountries.Contains(t))
                return t;
        }

        return null;
    }

    private static string? FromFlagEmoji(string s)
    {
        for (var i = 0; i + 3 < s.Length; i++)
        {
            if (!char.IsSurrogatePair(s, i) || !char.IsSurrogatePair(s, i + 2))
                continue;
            var a = char.ConvertToUtf32(s, i);
            var b = char.ConvertToUtf32(s, i + 2);
            const int ri = 0x1F1E6;
            if (a is >= ri and <= ri + 25 && b is >= ri and <= ri + 25)
                return $"{(char)('a' + a - ri)}{(char)('a' + b - ri)}";
        }

        return null;
    }

    private static IEnumerable<RegionInfo> Regions()
    {
        foreach (var culture in CultureInfo.GetCultures(CultureTypes.SpecificCultures))
        {
            RegionInfo? region = null;
            try { region = new RegionInfo(culture.Name); } catch { /* neutral / invalid */ }
            if (region is not null && region.TwoLetterISORegionName.Length == 2 && char.IsLetter(region.TwoLetterISORegionName[0]))
                yield return region;
        }
    }

    /// <summary>Single-word English country names ("germany" → "de"); tokens never contain spaces.</summary>
    private static Dictionary<string, string> BuildNames()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var region in Regions())
        {
            var english = region.EnglishName.Split(' ', '(')[0].Trim().ToLowerInvariant();
            if (english.Length > 3)
                map.TryAdd(english, region.TwoLetterISORegionName.ToLowerInvariant());
        }

        return map;
    }

    [GeneratedRegex(@"[A-Za-z]+")]
    private static partial Regex TokenRegex();
}
