using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Neoray.Engine.Services;

/// <summary>
/// Subscription quota history and per-server daily traffic.
/// </summary>
public sealed partial class DatabaseService
{
    private const string DayFormat = "yyyy-MM-dd";

    /// <summary>How long readings and daily traffic are kept.</summary>
    public static readonly TimeSpan UsageRetention = TimeSpan.FromDays(400);

    /// <summary>
    /// Saves a quota reading. A reading identical to the previous one less than an hour old
    /// is skipped, so frequent refreshes do not pile up rows that say nothing new.
    /// </summary>
    public async Task AddUsageSnapshotAsync(string groupId, SubscriptionUserInfo info, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(info);
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var now = DateTimeOffset.UtcNow;
            var expire = info.Expire?.ToUniversalTime().ToString("O");

            await using (var last = Conn().CreateCommand())
            {
                last.CommandText = """
                    SELECT taken_utc, upload, download, total, expire_utc FROM sub_usage_snapshots
                    WHERE group_id = $gid ORDER BY taken_utc DESC LIMIT 1;
                    """;
                last.Parameters.AddWithValue("$gid", groupId);
                await using var r = await last.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                if (await r.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    var taken = DateTimeOffset.Parse(r.GetString(0), CultureInfo.InvariantCulture);
                    var same = r.GetInt64(1) == info.Upload && r.GetInt64(2) == info.Download && r.GetInt64(3) == info.Total
                               && (r.IsDBNull(4) ? null : r.GetString(4)) == expire;
                    if (same && now - taken < TimeSpan.FromHours(1))
                        return;
                }
            }

            await using (var cmd = Conn().CreateCommand())
            {
                cmd.CommandText = """
                    INSERT INTO sub_usage_snapshots (group_id, taken_utc, upload, download, total, expire_utc)
                    SELECT $gid, $ts, $up, $down, $total, $exp WHERE EXISTS (SELECT 1 FROM groups WHERE id = $gid);
                    DELETE FROM sub_usage_snapshots WHERE group_id = $gid AND taken_utc < $cutoff;
                    """;
                cmd.Parameters.AddWithValue("$gid", groupId);
                cmd.Parameters.AddWithValue("$ts", now.ToString("O"));
                cmd.Parameters.AddWithValue("$up", info.Upload);
                cmd.Parameters.AddWithValue("$down", info.Download);
                cmd.Parameters.AddWithValue("$total", info.Total);
                cmd.Parameters.AddWithValue("$exp", (object?)expire ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$cutoff", (now - UsageRetention).ToString("O"));
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Every reading of one subscription, oldest first.</summary>
    public async Task<IReadOnlyList<UsageSnapshot>> ListUsageSnapshotsAsync(string groupId, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var cmd = Conn().CreateCommand();
            cmd.CommandText = """
                SELECT taken_utc, upload, download, total, expire_utc FROM sub_usage_snapshots
                WHERE group_id = $gid ORDER BY taken_utc;
                """;
            cmd.Parameters.AddWithValue("$gid", groupId);
            var list = new List<UsageSnapshot>();
            await using var r = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await r.ReadAsync(cancellationToken).ConfigureAwait(false))
                list.Add(ReadSnapshot(r));
            return list;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The newest reading of every subscription that has one, by group id.</summary>
    public async Task<IReadOnlyDictionary<string, UsageSnapshot>> GetLatestUsageAsync(CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var cmd = Conn().CreateCommand();
            cmd.CommandText = """
                SELECT s.group_id, s.taken_utc, s.upload, s.download, s.total, s.expire_utc
                FROM sub_usage_snapshots s
                JOIN (SELECT group_id, MAX(taken_utc) AS m FROM sub_usage_snapshots GROUP BY group_id) x
                  ON x.group_id = s.group_id AND x.m = s.taken_utc;
                """;
            var map = new Dictionary<string, UsageSnapshot>(StringComparer.Ordinal);
            await using var r = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await r.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var gid = r.GetString(0);
                map[gid] = new UsageSnapshot(
                    DateTimeOffset.Parse(r.GetString(1), CultureInfo.InvariantCulture),
                    r.GetInt64(2), r.GetInt64(3), r.GetInt64(4),
                    r.IsDBNull(5) ? null : DateTimeOffset.Parse(r.GetString(5), CultureInfo.InvariantCulture));
            }

            return map;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task UpsertSubscriptionMetaAsync(SubscriptionMeta meta, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(meta);
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var cmd = Conn().CreateCommand();
            cmd.CommandText = """
                INSERT INTO sub_meta (group_id, title, web_page_url, support_url, update_interval_hours)
                SELECT $gid, $t, $w, $s, $h WHERE EXISTS (SELECT 1 FROM groups WHERE id = $gid)
                ON CONFLICT(group_id) DO UPDATE SET
                    title = excluded.title,
                    web_page_url = excluded.web_page_url,
                    support_url = excluded.support_url,
                    update_interval_hours = excluded.update_interval_hours;
                """;
            cmd.Parameters.AddWithValue("$gid", meta.GroupId);
            cmd.Parameters.AddWithValue("$t", (object?)meta.Title ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$w", (object?)meta.WebPageUrl ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$s", (object?)meta.SupportUrl ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$h", (object?)meta.UpdateIntervalHours ?? DBNull.Value);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<SubscriptionMeta?> GetSubscriptionMetaAsync(string groupId, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var cmd = Conn().CreateCommand();
            cmd.CommandText = "SELECT title, web_page_url, support_url, update_interval_hours FROM sub_meta WHERE group_id = $gid;";
            cmd.Parameters.AddWithValue("$gid", groupId);
            await using var r = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await r.ReadAsync(cancellationToken).ConfigureAwait(false))
                return null;
            return new SubscriptionMeta(
                groupId,
                r.IsDBNull(0) ? null : r.GetString(0),
                r.IsDBNull(1) ? null : r.GetString(1),
                r.IsDBNull(2) ? null : r.GetString(2),
                r.IsDBNull(3) ? null : r.GetInt32(3));
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Adds bytes to each (group, server, day) row in one transaction.</summary>
    public async Task AddDailyTrafficAsync(IEnumerable<DailyTraffic> rows, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var list = rows.Where(r => r.Up > 0 || r.Down > 0).ToList();
        if (list.Count == 0)
            return;

        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var tx = (SqliteTransaction)await Conn().BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            foreach (var row in list)
            {
                await using var cmd = Conn().CreateCommand();
                cmd.Transaction = tx;
                // INSERT ... SELECT: a row whose group was deleted meanwhile inserts nothing.
                cmd.CommandText = """
                    INSERT INTO traffic_daily (group_id, profile_key, profile_name, day, up, down)
                    SELECT $gid, $key, $name, $day, $up, $down WHERE EXISTS (SELECT 1 FROM groups WHERE id = $gid)
                    ON CONFLICT(group_id, profile_key, day) DO UPDATE SET
                        profile_name = excluded.profile_name,
                        up = traffic_daily.up + excluded.up,
                        down = traffic_daily.down + excluded.down;
                    """;
                cmd.Parameters.AddWithValue("$gid", row.GroupId);
                cmd.Parameters.AddWithValue("$key", row.ProfileKey);
                cmd.Parameters.AddWithValue("$name", row.ProfileName);
                cmd.Parameters.AddWithValue("$day", row.Day.ToString(DayFormat, CultureInfo.InvariantCulture));
                cmd.Parameters.AddWithValue("$up", row.Up);
                cmd.Parameters.AddWithValue("$down", row.Down);
                await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using (var prune = Conn().CreateCommand())
            {
                prune.Transaction = tx;
                prune.CommandText = "DELETE FROM traffic_daily WHERE day < $cutoff;";
                prune.Parameters.AddWithValue("$cutoff",
                    DateOnly.FromDateTime(DateTime.Now - UsageRetention).ToString(DayFormat, CultureInfo.InvariantCulture));
                await prune.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Daily traffic rows, optionally for one group, from <paramref name="since"/> on.</summary>
    public async Task<IReadOnlyList<DailyTraffic>> ListDailyTrafficAsync(
        string? groupId,
        DateOnly since,
        CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var cmd = Conn().CreateCommand();
            cmd.CommandText = groupId is null
                ? "SELECT group_id, profile_key, profile_name, day, up, down FROM traffic_daily WHERE day >= $since ORDER BY day;"
                : "SELECT group_id, profile_key, profile_name, day, up, down FROM traffic_daily WHERE group_id = $gid AND day >= $since ORDER BY day;";
            if (groupId is not null)
                cmd.Parameters.AddWithValue("$gid", groupId);
            cmd.Parameters.AddWithValue("$since", since.ToString(DayFormat, CultureInfo.InvariantCulture));
            var list = new List<DailyTraffic>();
            await using var r = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await r.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!DateOnly.TryParseExact(r.GetString(3), DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
                    continue;
                list.Add(new DailyTraffic(r.GetString(0), r.GetString(1), r.GetString(2), day, r.GetInt64(4), r.GetInt64(5)));
            }

            return list;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static UsageSnapshot ReadSnapshot(SqliteDataReader r) => new(
        DateTimeOffset.Parse(r.GetString(0), CultureInfo.InvariantCulture),
        r.GetInt64(1), r.GetInt64(2), r.GetInt64(3),
        r.IsDBNull(4) ? null : DateTimeOffset.Parse(r.GetString(4), CultureInfo.InvariantCulture));
}
