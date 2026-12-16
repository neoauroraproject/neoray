using System.Diagnostics;
using System.Net;
using Neoray.Engine.Models;

namespace Neoray.Engine.Services;

/// <summary>
/// Checks whether AI services open from the current exit, and if not, why. Ported from NeoExit
/// (internal/check/check.go). A service answers in one of four ways, and each needs a different cure:
///   Ok        works from here
///   Geo       "not available in your country/region": move to another country
///   Challenge captcha / bot wall against this IP: another IP (server) is enough
///   Error     the request itself failed (timeout, TLS, 5xx)
/// </summary>
public sealed class AiAccessService
{
    public sealed record Rule(int Status = 0, string? Body = null, string? Location = null);

    public sealed record Probe(string Url, bool Follow = false, Rule[]? Geo = null, Rule[]? Challenge = null);

    public sealed record Service(string Id, string Name, Probe[] Probes);

    // A hard Cloudflare block on this IP. Cloudflare's "Just a moment" page is not one: browsers pass it.
    private static readonly Rule[] CfChallenge = [new(Body: "you have been blocked"), new(Body: "error code: 1020"), new(Body: "access denied | ")];
    private static readonly Rule[] GoogleChallenge = [new(Location: "google.com/sorry"), new(Status: 429)];

    public static readonly IReadOnlyList<Service> Services =
    [
        new("chatgpt", "ChatGPT",
        [
            new("https://api.openai.com/v1/models", Geo: [new(Body: "unsupported_country")], Challenge: CfChallenge),
            new("https://chatgpt.com/cdn-cgi/trace", Challenge: CfChallenge),
        ]),
        new("claude", "Claude",
        [
            new("https://claude.ai/login", Geo: [new(Location: "app-unavailable-in-region")], Challenge: CfChallenge),
            new("https://api.anthropic.com/v1/models", Geo: [new(403, "request not allowed"), new(403, "unsupported_country")]),
        ]),
        new("gemini", "Gemini",
        [
            new("https://aistudio.google.com/", Follow: true,
                Geo: [new(Location: "available-regions"), new(Body: "is not available in your country"), new(Body: "not supported in your country")],
                Challenge: GoogleChallenge),
            new("https://gemini.google.com/app", Follow: true,
                Geo: [new(Body: "not supported in your country"), new(Body: "isn't supported in your country"), new(Location: "available-regions")],
                Challenge: GoogleChallenge),
        ]),
        new("copilot", "Copilot",
        [
            new("https://copilot.microsoft.com/", Follow: true,
                Geo: [new(Body: "not available in your region"), new(Body: "isn't available in your region")], Challenge: CfChallenge),
        ]),
        new("perplexity", "Perplexity",
        [
            new("https://www.perplexity.ai/", Follow: true, Geo: [new(Body: "not available in your region")], Challenge: CfChallenge),
        ]),
        new("grok", "Grok",
        [
            new("https://grok.com/", Follow: true,
                Geo: [new(Body: "not available in your region"), new(Body: "not available in your country")], Challenge: CfChallenge),
        ]),
    ];

    private const string BrowserUa =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36";

    /// <summary>Checks every service in parallel. <paramref name="throughCore"/>: via the local VPN inbound.</summary>
    public async Task<IReadOnlyList<AiAccessResult>> CheckAllAsync(
        AppSettings settings, bool throughCore, CancellationToken cancellationToken = default)
    {
        var tasks = Services.Select(s => CheckAsync(s, settings, throughCore, cancellationToken));
        return await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    /// <summary>The worst answer wins: a geo block on any probe means the service won't work from here.</summary>
    public async Task<AiAccessResult> CheckAsync(
        Service service, AppSettings settings, bool throughCore, CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var state = AiAccessState.Ok;
        string? detail = null;
        var errors = 0;

        foreach (var probe in service.Probes)
        {
            var (s, d) = await RunAsync(probe, settings, throughCore, cancellationToken).ConfigureAwait(false);
            switch (s)
            {
                case AiAccessState.Geo:
                    state = AiAccessState.Geo;
                    detail = d;
                    break;
                case AiAccessState.Challenge when state != AiAccessState.Geo:
                    state = AiAccessState.Challenge;
                    detail = d;
                    break;
                case AiAccessState.Error:
                    errors++;
                    detail ??= d;
                    break;
            }
        }

        if (errors == service.Probes.Length)
            state = AiAccessState.Error;
        else if (state == AiAccessState.Ok)
            detail = null; // a failing secondary probe doesn't matter when another one worked
        return new AiAccessResult(service.Id, service.Name, state, detail, (int)sw.ElapsedMilliseconds);
    }

    private static async Task<(AiAccessState, string?)> RunAsync(
        Probe probe, AppSettings settings, bool throughCore, CancellationToken cancellationToken)
    {
        using var handler = new HttpClientHandler
        {
            AllowAutoRedirect = probe.Follow,
            UseProxy = throughCore,
            Proxy = throughCore ? new WebProxy($"http://127.0.0.1:{settings.MixedPort}") : null,
            AutomaticDecompression = DecompressionMethods.All,
        };
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20) };
        using var request = new HttpRequestMessage(HttpMethod.Get, probe.Url);
        request.Headers.UserAgent.ParseAdd(BrowserUa);
        request.Headers.AcceptLanguage.ParseAdd("en-US,en;q=0.9");
        request.Headers.Accept.ParseAdd("text/html,application/json;q=0.9,*/*;q=0.8");

        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            var body = await ReadLimitedAsync(response, cancellationToken).ConfigureAwait(false);
            var location = (response.Headers.Location?.ToString() ?? "") + " " +
                           (response.RequestMessage?.RequestUri?.ToString() ?? "");
            var status = (int)response.StatusCode;
            var low = body.ToLowerInvariant();

            if (probe.Geo?.Any(r => Matches(r, status, low, location)) == true)
                return (AiAccessState.Geo, Describe(probe.Url, response));
            if (probe.Challenge?.Any(r => Matches(r, status, low, location)) == true)
                return (AiAccessState.Challenge, Describe(probe.Url, response));
            if (status >= 500)
                return (AiAccessState.Error, Describe(probe.Url, response));
            return (AiAccessState.Ok, null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException)
        {
            return (AiAccessState.Error, "timed out");
        }
        catch (Exception ex)
        {
            return (AiAccessState.Error, ConnectivityService.Unwrap(ex).Message);
        }
    }

    private static async Task<string> ReadLimitedAsync(HttpResponseMessage response, CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var buffer = new byte[512 * 1024];
        var total = 0;
        int n;
        while (total < buffer.Length && (n = await stream.ReadAsync(buffer.AsMemory(total), ct).ConfigureAwait(false)) > 0)
            total += n;
        return System.Text.Encoding.UTF8.GetString(buffer, 0, total);
    }

    internal static bool Matches(Rule r, int status, string lowBody, string location)
    {
        if (r.Status == 0 && r.Body is null && r.Location is null)
            return false;
        if (r.Status != 0 && status != r.Status)
            return false;
        if (r.Body is not null && !lowBody.Contains(r.Body.ToLowerInvariant()))
            return false;
        if (r.Location is not null && !location.Contains(r.Location, StringComparison.Ordinal))
            return false;
        return true;
    }

    private static string Describe(string url, HttpResponseMessage response)
    {
        var host = new Uri(url).Host;
        return $"{host} → {(int)response.StatusCode} {response.ReasonPhrase}";
    }
}

public enum AiAccessState { Ok, Geo, Challenge, Error }

public sealed record AiAccessResult(string Id, string Name, AiAccessState State, string? Detail, int Ms);
