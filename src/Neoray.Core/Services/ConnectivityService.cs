using System.Net;
using System.Text.Json;
using Neoray.Engine.Models;

namespace Neoray.Engine.Services;

/// <summary>
/// Egress verification: proves traffic actually leaves through the running core and
/// reports the public IP / country seen by remote servers.
/// </summary>
public sealed class ConnectivityService
{
    private static readonly string[] ProbeUrls =
    [
        "http://cp.cloudflare.com/generate_204",
        "http://www.gstatic.com/generate_204",
        "http://connectivitycheck.gstatic.com/generate_204",
    ];

    /// <summary>
    /// Builds an HttpClient that either goes through the local mixed inbound or bypasses
    /// every proxy (including any WinINet system proxy we may have installed).
    /// </summary>
    public static HttpClient CreateClient(AppSettings settings, bool throughCore, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var handler = new HttpClientHandler
        {
            AllowAutoRedirect = true,
            UseProxy = throughCore,
            Proxy = throughCore ? new WebProxy($"http://127.0.0.1:{settings.MixedPort}") { BypassProxyOnLocal = false } : null,
        };

        var client = new HttpClient(handler, disposeHandler: true)
        {
            Timeout = timeout ?? TimeSpan.FromSeconds(12),
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Neoray/1.0");
        return client;
    }

    /// <summary>
    /// Confirms the core forwards traffic. Uses plain-HTTP 204 endpoints so a TLS
    /// interception or handshake failure cannot be mistaken for "no connectivity".
    /// </summary>
    public async Task<EgressProbeResult> ProbeEgressAsync(
        AppSettings settings,
        CancellationToken cancellationToken = default)
    {
        string? lastError = null;

        foreach (var url in ProbeUrls)
        {
            try
            {
                using var client = CreateClient(settings, throughCore: true, TimeSpan.FromSeconds(8));
                var started = DateTime.UtcNow;
                using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                    .ConfigureAwait(false);

                if ((int)response.StatusCode is >= 200 and < 400)
                    return EgressProbeResult.Ok((int)(DateTime.UtcNow - started).TotalMilliseconds);

                lastError = $"{url} returned {(int)response.StatusCode}";
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                lastError = Unwrap(ex).Message;
            }
        }

        return EgressProbeResult.Fail(lastError ?? "No response from any connectivity endpoint.");
    }

    /// <summary>
    /// Resolves the public IP (and country when available). When <paramref name="throughCore"/>
    /// is true the lookup is forced through the local mixed inbound so the result reflects the
    /// tunnel rather than the physical NIC.
    /// </summary>
    public async Task<IpInfo> GetPublicIpAsync(
        AppSettings settings,
        bool throughCore,
        CancellationToken cancellationToken = default)
    {
        string? lastError = null;

        // ip-api first: single request gives both address and country.
        try
        {
            using var client = CreateClient(settings, throughCore, TimeSpan.FromSeconds(10));
            var payload = await client.GetStringAsync(
                "http://ip-api.com/json/?fields=status,country,countryCode,query",
                cancellationToken).ConfigureAwait(false);

            using var doc = JsonDocument.Parse(payload);
            var root = doc.RootElement;
            if (root.TryGetProperty("query", out var q) && q.GetString() is { Length: > 0 } ip)
            {
                var country = root.TryGetProperty("country", out var c) ? c.GetString() : null;
                var code = root.TryGetProperty("countryCode", out var cc) ? cc.GetString() : null;
                return new IpInfo(ip, country, code, null);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            lastError = Unwrap(ex).Message;
        }

        foreach (var url in new[] { "https://api.ipify.org", "https://ifconfig.me/ip", "https://icanhazip.com" })
        {
            try
            {
                using var client = CreateClient(settings, throughCore, TimeSpan.FromSeconds(8));
                var text = (await client.GetStringAsync(url, cancellationToken).ConfigureAwait(false)).Trim();
                if (System.Net.IPAddress.TryParse(text, out _))
                    return new IpInfo(text, null, null, null);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                lastError = Unwrap(ex).Message;
            }
        }

        return new IpInfo(null, null, null, lastError ?? "Unable to resolve public IP.");
    }

    public static Exception Unwrap(Exception ex)
    {
        while (ex.InnerException is not null)
            ex = ex.InnerException;
        return ex;
    }
}

public readonly record struct EgressProbeResult(bool Success, int LatencyMs, string? Error)
{
    public static EgressProbeResult Ok(int latencyMs) => new(true, latencyMs, null);
    public static EgressProbeResult Fail(string error) => new(false, 0, error);
}

public readonly record struct IpInfo(string? Address, string? Country, string? CountryCode, string? Error)
{
    public bool Success => !string.IsNullOrEmpty(Address);

    public string Display => Success
        ? string.IsNullOrEmpty(CountryCode) ? Address! : $"{Address}  ·  {CountryCode}"
        : "Unavailable";
}
