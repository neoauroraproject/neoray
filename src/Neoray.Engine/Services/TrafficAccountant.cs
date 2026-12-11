using Neoray.Engine.Models;

namespace Neoray.Engine.Services;

/// <summary>
/// Credits every byte the tunnel moves to the server that carried it, per local day, and saves
/// the totals in batches. Servers are keyed by protocol, address and port rather than by row id,
/// because a subscription update recreates its rows with new ids.
/// </summary>
public sealed class TrafficAccountant : IAsyncDisposable
{
    private static readonly TimeSpan FlushEvery = TimeSpan.FromSeconds(20);

    private readonly DatabaseService _db;
    private readonly TrafficMonitor _traffic;
    private readonly ConnectionService _connection;
    private readonly object _sync = new();
    private readonly Dictionary<(string Group, string Key, DateOnly Day), Pending> _pending = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loop;

    private string? _profileId;
    private Target? _target;

    public TrafficAccountant(DatabaseService db, TrafficMonitor traffic, ConnectionService connection)
    {
        _db = db;
        _traffic = traffic;
        _connection = connection;
        _traffic.Sample += OnSample;
        _connection.StateChanged += OnStateChanged;
        _loop = Task.Run(LoopAsync);
    }

    /// <summary>Raised after unsaved bytes were written (on a background thread).</summary>
    public event EventHandler? Flushed;

    /// <summary>The stable key used for a server in <c>traffic_daily</c>.</summary>
    public static string KeyOf(ProfileEntity p) => KeyOf(p.Protocol.ToString(), p.Address, p.Port);

    public static string KeyOf(string protocol, string address, int port) =>
        $"{protocol.ToLowerInvariant()}|{address.Trim().ToLowerInvariant()}|{port}";

    /// <summary>Bytes counted but not yet saved, per group: lets the UI show live totals.</summary>
    public IReadOnlyList<DailyTraffic> PendingSnapshot()
    {
        lock (_sync)
        {
            return _pending.Select(kv => new DailyTraffic(kv.Key.Group, kv.Key.Key, kv.Value.Name, kv.Key.Day, kv.Value.Up, kv.Value.Down))
                .ToList();
        }
    }

    private void OnSample(long up, long down, long totalUp, long totalDown)
    {
        if (up <= 0 && down <= 0)
            return;

        var id = _connection.ActiveProfileId;
        if (id is null)
            return;

        Target? target;
        lock (_sync)
        {
            if (id != _profileId)
            {
                _profileId = id;
                _target = null;
                _ = ResolveAsync(id);
            }

            target = _target;
        }

        // Until the active server's group is known, count against a placeholder resolved later.
        var key = (target?.GroupId ?? "", target?.Key ?? id, DateOnly.FromDateTime(DateTime.Now));
        lock (_sync)
        {
            if (!_pending.TryGetValue(key, out var p))
                _pending[key] = p = new Pending { Name = target?.Name ?? "", ProfileId = id };
            p.Up += up;
            p.Down += down;
        }
    }

    private async Task ResolveAsync(string profileId)
    {
        try
        {
            var p = await _db.GetProfileAsync(profileId).ConfigureAwait(false);
            if (p is null)
                return;
            lock (_sync)
            {
                if (_profileId == profileId)
                    _target = new Target(p.GroupId, KeyOf(p), p.Name);
            }
        }
        catch
        {
            // Retried at the next flush.
        }
    }

    private void OnStateChanged(object? sender, ConnectionState state)
    {
        if (state is ConnectionState.Disconnected or ConnectionState.Error)
            _ = FlushAsync();
    }

    private async Task LoopAsync()
    {
        try
        {
            using var timer = new PeriodicTimer(FlushEvery);
            while (await timer.WaitForNextTickAsync(_cts.Token).ConfigureAwait(false))
                await FlushAsync().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // shutting down
        }
    }

    /// <summary>Writes every counted byte to the database.</summary>
    public async Task FlushAsync()
    {
        List<(string Group, string Key, DateOnly Day, Pending P)> batch;
        lock (_sync)
        {
            if (_pending.Count == 0)
                return;
            batch = _pending.Select(kv => (kv.Key.Group, kv.Key.Key, kv.Key.Day, kv.Value)).ToList();
            _pending.Clear();
        }

        var rows = new List<DailyTraffic>(batch.Count);
        foreach (var (group, key, day, p) in batch)
        {
            if (group.Length > 0)
            {
                rows.Add(new DailyTraffic(group, key, p.Name, day, p.Up, p.Down));
                continue;
            }

            // Placeholder rows: find the server they belong to now.
            var entity = p.ProfileId is null ? null : await SafeGetAsync(p.ProfileId).ConfigureAwait(false);
            if (entity is not null)
                rows.Add(new DailyTraffic(entity.GroupId, KeyOf(entity), entity.Name, day, p.Up, p.Down));
        }

        try
        {
            await _db.AddDailyTrafficAsync(rows).ConfigureAwait(false);
            Flushed?.Invoke(this, EventArgs.Empty);
        }
        catch
        {
            // Put the bytes back so the next flush tries again.
            lock (_sync)
            {
                foreach (var r in rows)
                {
                    var k = (r.GroupId, r.ProfileKey, r.Day);
                    if (!_pending.TryGetValue(k, out var p))
                        _pending[k] = p = new Pending { Name = r.ProfileName };
                    p.Up += r.Up;
                    p.Down += r.Down;
                }
            }
        }
    }

    private async Task<ProfileEntity?> SafeGetAsync(string id)
    {
        try { return await _db.GetProfileAsync(id).ConfigureAwait(false); }
        catch { return null; }
    }

    public async ValueTask DisposeAsync()
    {
        _traffic.Sample -= OnSample;
        _connection.StateChanged -= OnStateChanged;
        _cts.Cancel();
        try { await _loop.ConfigureAwait(false); } catch { /* ignore */ }
        await FlushAsync().ConfigureAwait(false);
        _cts.Dispose();
    }

    private sealed record Target(string GroupId, string Key, string Name);

    private sealed class Pending
    {
        public string Name { get; set; } = "";
        public string? ProfileId { get; set; }
        public long Up { get; set; }
        public long Down { get; set; }
    }
}
