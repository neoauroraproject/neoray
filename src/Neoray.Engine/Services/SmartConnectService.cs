using Neoray.Engine.Models;

namespace Neoray.Engine.Services;

public sealed record RankedServer(ProfileEntity Profile, int LatencyMs);

/// <summary>
/// "Smart" connecting: ping every candidate in parallel, then try them fastest first until one
/// actually carries traffic (ConnectAsync only succeeds after a real egress probe). Used on
/// connect and again by the watchdog when the active server stops answering.
/// Rank while disconnected: with a tunnel up, pings would measure the tunnel, not the servers.
/// </summary>
public sealed class SmartConnectService
{
    private readonly SpeedTestService _speed;
    private readonly ConnectionService _connection;

    public SmartConnectService(SpeedTestService speed, ConnectionService connection)
    {
        _speed = speed;
        _connection = connection;
    }

    /// <summary>Reachable candidates, fastest first. Unreachable ones are left out.</summary>
    public async Task<IReadOnlyList<RankedServer>> RankAsync(
        IEnumerable<ProfileEntity> candidates,
        CancellationToken cancellationToken = default)
    {
        using var gate = new SemaphoreSlim(12);
        var tasks = candidates.Select(async entity =>
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var profile = ProfileMapper.ToProxyProfile(entity);
                var ms = await _speed.MeasureTcpLatencyAsync(profile, TimeSpan.FromSeconds(3), cancellationToken)
                    .ConfigureAwait(false);
                return ms is { } v ? new RankedServer(entity, v) : null;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                return null; // unparsable profile: not a candidate
            }
            finally
            {
                gate.Release();
            }
        }).ToList();

        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        return results.OfType<RankedServer>().OrderBy(r => r.LatencyMs).ToList();
    }

    /// <summary>
    /// Connects to the fastest server that works, trying at most <paramref name="maxAttempts"/>.
    /// Throws with every attempt's error when none of them connects.
    /// </summary>
    public async Task<RankedServer> ConnectBestAsync(
        IReadOnlyCollection<ProfileEntity> candidates,
        ISet<string>? exclude = null,
        IProgress<string>? progress = null,
        int maxAttempts = 4,
        CancellationToken cancellationToken = default)
    {
        var pool = candidates.Where(c => exclude is null || !exclude.Contains(c.Id)).ToList();
        if (pool.Count == 0)
            throw new InvalidOperationException("No servers to choose from. Add servers or pick another location.");

        progress?.Report($"Testing {pool.Count} servers…");
        var ranked = await RankAsync(pool, cancellationToken).ConfigureAwait(false);
        if (ranked.Count == 0)
            throw new InvalidOperationException("None of the servers answered. Check your internet connection.");

        var errors = new List<string>();
        foreach (var candidate in ranked.Take(maxAttempts))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = string.IsNullOrWhiteSpace(candidate.Profile.Name) ? candidate.Profile.Address : candidate.Profile.Name;
            progress?.Report($"Connecting to {name} ({candidate.LatencyMs} ms)…");
            try
            {
                await _connection.ConnectAsync(candidate.Profile.Id, cancellationToken).ConfigureAwait(false);
                return candidate;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                errors.Add($"{name}: {ConnectivityService.Unwrap(ex).Message}");
            }
        }

        throw new InvalidOperationException("Couldn't connect to any of the fastest servers.\n" + string.Join("\n", errors));
    }
}
