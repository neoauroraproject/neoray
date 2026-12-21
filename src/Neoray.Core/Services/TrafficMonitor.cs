using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace Neoray.Engine.Services;

/// <summary>
/// Live up/down rates from sing-box's local Clash API (<c>GET /traffic</c> streams one JSON line
/// per second). The API listens on loopback only and is protected by a per-process secret.
/// </summary>
public sealed class TrafficMonitor : IDisposable
{
    /// <summary>Random per process: nothing else on the machine can drive the core's API.</summary>
    public static string ApiSecret { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    private CancellationTokenSource? _cts;

    public long TotalUp { get; private set; }
    public long TotalDown { get; private set; }

    /// <summary>(bytes/s up, bytes/s down, total up, total down). Raised on a background thread.</summary>
    public event Action<long, long, long, long>? Sample;

    public void Start(int apiPort)
    {
        Stop();
        TotalUp = 0;
        TotalDown = 0;
        var cts = new CancellationTokenSource();
        _cts = cts;
        _ = Task.Run(() => LoopAsync(apiPort, cts.Token));
    }

    public void Stop()
    {
        var cts = Interlocked.Exchange(ref _cts, null);
        if (cts is null)
            return;
        cts.Cancel();
        cts.Dispose();
        Sample?.Invoke(0, 0, TotalUp, TotalDown);
    }

    private async Task LoopAsync(int port, CancellationToken ct)
    {
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false })
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ApiSecret);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var response = await client.GetAsync($"http://127.0.0.1:{port}/traffic",
                    HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                using var reader = new StreamReader(stream);

                while (!ct.IsCancellationRequested)
                {
                    var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                    if (line is null)
                        break;
                    if (TryParse(line, out var up, out var down))
                    {
                        TotalUp += up;
                        TotalDown += down;
                        Sample?.Invoke(up, down, TotalUp, TotalDown);
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch
            {
                // Core still starting or restarting: retry shortly.
            }

            try { await Task.Delay(1000, ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
    }

    public static bool TryParse(string line, out long up, out long down)
    {
        up = down = 0;
        try
        {
            using var doc = JsonDocument.Parse(line);
            var r = doc.RootElement;
            up = r.TryGetProperty("up", out var u) ? u.GetInt64() : 0;
            down = r.TryGetProperty("down", out var d) ? d.GetInt64() : 0;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public void Dispose() => Stop();
}
