using System.Text.Json;
using System.Text.RegularExpressions;

namespace Neoray.Engine.Branding;

/// <summary>
/// A VPN service whose customers add everything with one code (an HMPanel subscription token).
/// Its servers are imported as a protected subscription: addresses hidden, nothing shareable.
/// </summary>
public sealed record ServiceProvider
{
    /// <summary>Short id, also the link scheme: <c>hmray://TOKEN</c>.</summary>
    public required string Id { get; init; }

    public required string Name { get; init; }

    /// <summary>Typed-code prefix, e.g. "HM" for <c>HM-TOKEN</c>.</summary>
    public string? CodePrefix { get; init; }

    /// <summary>Panel addresses, tried in order (the next one when the first is blocked or down).</summary>
    public IReadOnlyList<string> SubscriptionBases { get; init; } = Array.Empty<string>();

    /// <summary>Where the token goes; HMPanel serves subscriptions at <c>/s/{token}</c>.</summary>
    public string SubscriptionPath { get; init; } = "/s/{token}";

    public string? SupportUrl { get; init; }

    public bool IsConfigured => SubscriptionBases.Count > 0;

    public IEnumerable<string> SubscriptionUrls(string token) =>
        SubscriptionBases.Select(b => b.TrimEnd('/') + SubscriptionPath.Replace("{token}", Uri.EscapeDataString(token)));
}

public readonly record struct ServiceCode(ServiceProvider Provider, string Token);

/// <summary>
/// The services this build knows. A white-label build ships its own <c>services.json</c> next to
/// Neoray.exe; nothing else changes.
/// </summary>
public sealed class ServiceCatalog
{
    private static readonly Regex TokenPattern = new("^[A-Za-z0-9_-]{4,128}$", RegexOptions.Compiled);

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public ServiceCatalog(IEnumerable<ServiceProvider> providers) =>
        Providers = providers.Where(p => !string.IsNullOrWhiteSpace(p.Id)).ToList();

    public IReadOnlyList<ServiceProvider> Providers { get; }

    /// <summary>The service a bare code belongs to, when the build knows exactly one.</summary>
    public ServiceProvider? Default => Providers.Count(p => p.IsConfigured) == 1 ? Providers.First(p => p.IsConfigured) : null;

    public static ServiceCatalog Load(string? directory = null)
    {
        var path = Path.Combine(directory ?? AppContext.BaseDirectory, "services.json");
        try
        {
            if (File.Exists(path))
            {
                var list = JsonSerializer.Deserialize<List<ServiceProvider>>(File.ReadAllText(path), Json);
                if (list is { Count: > 0 }) return new ServiceCatalog(list);
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // A broken file must not stop the app; fall back to the built-in list.
        }
        return new ServiceCatalog(BuiltIn);
    }

    /// <summary>HMRay ships in every build; its panel address is set in services.json.</summary>
    public static IReadOnlyList<ServiceProvider> BuiltIn { get; } = new[]
    {
        new ServiceProvider { Id = "hmray", Name = "HMRay", CodePrefix = "HM" },
    };

    /// <summary>
    /// Recognises <c>hmray://TOKEN</c>, <c>hmray://sub/TOKEN</c>, <c>neoray://service/hmray/TOKEN</c>,
    /// <c>HM-TOKEN</c> and a subscription URL on one of the service's own panels. With
    /// <paramref name="allowBare"/>, a lone token counts too (the "service code" field).
    /// </summary>
    public bool TryParse(string? text, out ServiceCode code, bool allowBare = false)
    {
        code = default;
        var s = text?.Trim() ?? "";
        if (s.Length == 0 || s.Contains('\n')) return false;

        foreach (var p in Providers)
        {
            foreach (var prefix in new[] { p.Id + "://sub/", p.Id + "://", $"neoray://service/{p.Id}/" })
            {
                if (s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && Valid(s[prefix.Length..].TrimEnd('/'), out var t))
                {
                    code = new ServiceCode(p, t);
                    return true;
                }
            }
            if (!string.IsNullOrEmpty(p.CodePrefix) && s.StartsWith(p.CodePrefix + "-", StringComparison.OrdinalIgnoreCase)
                && Valid(s[(p.CodePrefix.Length + 1)..], out var typed))
            {
                code = new ServiceCode(p, typed);
                return true;
            }
            if (Uri.TryCreate(s, UriKind.Absolute, out var uri) && OwnsUrl(p, uri, out var fromUrl))
            {
                code = new ServiceCode(p, fromUrl);
                return true;
            }
        }

        if (allowBare && Default is { } only && Valid(s, out var bare))
        {
            code = new ServiceCode(only, bare);
            return true;
        }
        return false;
    }

    private static bool OwnsUrl(ServiceProvider p, Uri uri, out string token)
    {
        token = "";
        foreach (var b in p.SubscriptionBases)
        {
            if (!Uri.TryCreate(b, UriKind.Absolute, out var baseUri)) continue;
            if (!string.Equals(baseUri.Host, uri.Host, StringComparison.OrdinalIgnoreCase)) continue;
            var template = p.SubscriptionPath.Split("{token}");
            var path = uri.AbsolutePath;
            if (template.Length == 2 && path.StartsWith(template[0], StringComparison.Ordinal)
                && path.EndsWith(template[1], StringComparison.Ordinal)
                && Valid(Uri.UnescapeDataString(path[template[0].Length..(path.Length - template[1].Length)]), out token))
                return true;
        }
        return false;
    }

    private static bool Valid(string candidate, out string token)
    {
        token = candidate.Trim();
        return TokenPattern.IsMatch(token);
    }
}
