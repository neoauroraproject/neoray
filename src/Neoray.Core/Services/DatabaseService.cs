using Neoray.Protocols.Parsing;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Neoray.Engine.Models;
using Neoray.Protocols.Models;

namespace Neoray.Engine.Services;

/// <summary>
/// SQLite persistence for groups, profiles, route rules, and settings.
/// </summary>
public sealed partial class DatabaseService : IAsyncDisposable, IDisposable
{
    private const string SettingsKey = "app";
    private readonly PathsService _paths;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private SqliteConnection? _connection;
    private bool _initialized;

    public DatabaseService(PathsService paths)
    {
        _paths = paths;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_initialized)
                return;

            _paths.EnsureDirectories();
            _connection = new SqliteConnection($"Data Source={_paths.DatabasePath}");
            await _connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await ExecuteAsync("""
                PRAGMA journal_mode=WAL;
                PRAGMA foreign_keys=ON;

                CREATE TABLE IF NOT EXISTS groups (
                    id TEXT PRIMARY KEY NOT NULL,
                    name TEXT NOT NULL,
                    type INTEGER NOT NULL,
                    url TEXT NULL,
                    auto_update_minutes INTEGER NOT NULL DEFAULT 0,
                    last_updated_utc TEXT NULL,
                    sort_order INTEGER NOT NULL DEFAULT 0,
                    remark TEXT NULL
                );

                CREATE TABLE IF NOT EXISTS profiles (
                    id TEXT PRIMARY KEY NOT NULL,
                    group_id TEXT NOT NULL,
                    name TEXT NOT NULL,
                    protocol INTEGER NOT NULL,
                    address TEXT NOT NULL,
                    port INTEGER NOT NULL,
                    profile_json TEXT NOT NULL,
                    raw_share_link TEXT NULL,
                    latency_ms INTEGER NULL,
                    traffic_up INTEGER NOT NULL DEFAULT 0,
                    traffic_down INTEGER NOT NULL DEFAULT 0,
                    sort_order INTEGER NOT NULL DEFAULT 0,
                    updated_utc TEXT NOT NULL,
                    FOREIGN KEY(group_id) REFERENCES groups(id) ON DELETE CASCADE
                );

                CREATE INDEX IF NOT EXISTS ix_profiles_group ON profiles(group_id);

                CREATE TABLE IF NOT EXISTS route_rules (
                    id TEXT PRIMARY KEY NOT NULL,
                    match_type INTEGER NOT NULL,
                    pattern TEXT NOT NULL,
                    action INTEGER NOT NULL,
                    sort_order INTEGER NOT NULL DEFAULT 0,
                    enabled INTEGER NOT NULL DEFAULT 1,
                    remark TEXT NULL
                );

                CREATE TABLE IF NOT EXISTS sub_usage_snapshots (
                    group_id TEXT NOT NULL,
                    taken_utc TEXT NOT NULL,
                    upload INTEGER NOT NULL,
                    download INTEGER NOT NULL,
                    total INTEGER NOT NULL,
                    expire_utc TEXT NULL,
                    FOREIGN KEY(group_id) REFERENCES groups(id) ON DELETE CASCADE
                );

                CREATE INDEX IF NOT EXISTS ix_sub_usage_group ON sub_usage_snapshots(group_id, taken_utc);

                CREATE TABLE IF NOT EXISTS sub_meta (
                    group_id TEXT PRIMARY KEY NOT NULL,
                    title TEXT NULL,
                    web_page_url TEXT NULL,
                    support_url TEXT NULL,
                    update_interval_hours INTEGER NULL,
                    FOREIGN KEY(group_id) REFERENCES groups(id) ON DELETE CASCADE
                );

                CREATE TABLE IF NOT EXISTS traffic_daily (
                    group_id TEXT NOT NULL,
                    profile_key TEXT NOT NULL,
                    profile_name TEXT NOT NULL,
                    day TEXT NOT NULL,
                    up INTEGER NOT NULL DEFAULT 0,
                    down INTEGER NOT NULL DEFAULT 0,
                    PRIMARY KEY(group_id, profile_key, day),
                    FOREIGN KEY(group_id) REFERENCES groups(id) ON DELETE CASCADE
                );

                CREATE TABLE IF NOT EXISTS service_groups (
                    group_id TEXT PRIMARY KEY NOT NULL,
                    provider TEXT NOT NULL,
                    FOREIGN KEY(group_id) REFERENCES groups(id) ON DELETE CASCADE
                );

                CREATE TABLE IF NOT EXISTS settings (
                    key TEXT PRIMARY KEY NOT NULL,
                    value_json TEXT NOT NULL
                );
                """, cancellationToken).ConfigureAwait(false);

            var settings = await GetSettingsCoreAsync(cancellationToken).ConfigureAwait(false);
            if (settings is null)
            {
                await SaveSettingsCoreAsync(new AppSettings(), cancellationToken).ConfigureAwait(false);
            }

            var groups = await ListGroupsCoreAsync(cancellationToken).ConfigureAwait(false);
            if (groups.Count == 0)
            {
                await UpsertGroupCoreAsync(new GroupEntity
                {
                    Name = "Local",
                    Type = GroupType.Local,
                    SortOrder = 0,
                }, cancellationToken).ConfigureAwait(false);
            }

            await SealPlainProfilesCoreAsync(cancellationToken).ConfigureAwait(false);
            _initialized = true;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>One-time move of rows saved by older versions to encrypted storage.</summary>
    private async Task SealPlainProfilesCoreAsync(CancellationToken cancellationToken)
    {
        if (!Locking.LocalSecret.IsAvailable) return;
        var plain = new List<(string Id, string Address, string Json, string? Raw)>();
        await using (var read = Conn().CreateCommand())
        {
            read.CommandText = $"SELECT id, address, profile_json, raw_share_link FROM profiles WHERE profile_json NOT LIKE '{SealedPrefix}%'";
            await using var reader = await read.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                plain.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetString(3)));
        }
        if (plain.Count == 0) return;

        await using var tx = (SqliteTransaction)await Conn().BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        foreach (var row in plain)
        {
            await using var cmd = Conn().CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE profiles SET address = $a, profile_json = $j, raw_share_link = $r WHERE id = $id";
            cmd.Parameters.AddWithValue("$a", Seal(row.Address));
            cmd.Parameters.AddWithValue("$j", Seal(row.Json));
            cmd.Parameters.AddWithValue("$r", row.Raw is null ? DBNull.Value : Seal(row.Raw));
            cmd.Parameters.AddWithValue("$id", row.Id);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Subscriptions that came from a service code: their servers stay hidden and unshareable.</summary>
    public async Task<IReadOnlyDictionary<string, string>> GetServiceGroupsAsync(CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var map = new Dictionary<string, string>();
            await using var cmd = Conn().CreateCommand();
            cmd.CommandText = "SELECT group_id, provider FROM service_groups";
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                map[reader.GetString(0)] = reader.GetString(1);
            return map;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task MarkServiceGroupAsync(string groupId, string provider, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var cmd = Conn().CreateCommand();
            cmd.CommandText = """
                INSERT INTO service_groups (group_id, provider) VALUES ($g, $p)
                ON CONFLICT(group_id) DO UPDATE SET provider = excluded.provider;
                """;
            cmd.Parameters.AddWithValue("$g", groupId);
            cmd.Parameters.AddWithValue("$p", provider);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<AppSettings> GetSettingsAsync(CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await GetSettingsCoreAsync(cancellationToken).ConfigureAwait(false) ?? new AppSettings();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SaveSettingsAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await SaveSettingsCoreAsync(settings, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<GroupEntity>> ListGroupsAsync(CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await ListGroupsCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task UpsertGroupAsync(GroupEntity group, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(group);
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await UpsertGroupCoreAsync(group, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task DeleteGroupAsync(string groupId, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var cmd = Conn().CreateCommand();
            cmd.CommandText = "DELETE FROM groups WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", groupId);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<GroupEntity?> GetGroupAsync(string groupId, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var cmd = Conn().CreateCommand();
            cmd.CommandText = """
                SELECT id, name, type, url, auto_update_minutes, last_updated_utc, sort_order, remark
                FROM groups WHERE id = $id;
                """;
            cmd.Parameters.AddWithValue("$id", groupId);
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                return null;
            return ReadGroup(reader);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<ProfileEntity>> ListProfilesAsync(string? groupId = null, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var cmd = Conn().CreateCommand();
            if (string.IsNullOrEmpty(groupId))
            {
                cmd.CommandText = """
                    SELECT id, group_id, name, protocol, address, port, profile_json, raw_share_link,
                           latency_ms, traffic_up, traffic_down, sort_order, updated_utc
                    FROM profiles ORDER BY sort_order, name;
                    """;
            }
            else
            {
                cmd.CommandText = """
                    SELECT id, group_id, name, protocol, address, port, profile_json, raw_share_link,
                           latency_ms, traffic_up, traffic_down, sort_order, updated_utc
                    FROM profiles WHERE group_id = $gid ORDER BY sort_order, name;
                    """;
                cmd.Parameters.AddWithValue("$gid", groupId);
            }

            var list = new List<ProfileEntity>();
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                list.Add(ReadProfile(reader));
            return list;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ProfileEntity?> GetProfileAsync(string profileId, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var cmd = Conn().CreateCommand();
            cmd.CommandText = """
                SELECT id, group_id, name, protocol, address, port, profile_json, raw_share_link,
                       latency_ms, traffic_up, traffic_down, sort_order, updated_utc
                FROM profiles WHERE id = $id;
                """;
            cmd.Parameters.AddWithValue("$id", profileId);
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                return null;
            return ReadProfile(reader);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task UpsertProfileAsync(ProfileEntity profile, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await UpsertProfileCoreAsync(profile, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task UpsertProfilesAsync(IEnumerable<ProfileEntity> profiles, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var tx = await Conn().BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            foreach (var profile in profiles)
                await UpsertProfileCoreAsync(profile, cancellationToken).ConfigureAwait(false);
            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ReplaceGroupProfilesAsync(string groupId, IReadOnlyList<ProxyProfile> profiles, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);

        // A refresh must not change the ids of servers that are still there: the selected server,
        // its ping and its saved flag all hang on the id ("Profile '…' not found" otherwise).
        var existing = await ListProfilesAsync(groupId, cancellationToken).ConfigureAwait(false);
        KeepIdentities(existing, profiles);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var tx = await Conn().BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

            await using (var del = Conn().CreateCommand())
            {
                del.Transaction = (SqliteTransaction)tx;
                del.CommandText = "DELETE FROM profiles WHERE group_id = $gid;";
                del.Parameters.AddWithValue("$gid", groupId);
                await del.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            var order = 0;
            foreach (var p in profiles)
            {
                p.GroupId = groupId;
                var entity = ProfileMapper.FromProxyProfile(p, groupId);
                entity.SortOrder = order++;
                await UpsertProfileCoreAsync(entity, cancellationToken, (SqliteTransaction)tx).ConfigureAwait(false);
            }

            await using (var upd = Conn().CreateCommand())
            {
                upd.Transaction = (SqliteTransaction)tx;
                upd.CommandText = "UPDATE groups SET last_updated_utc = $ts WHERE id = $id;";
                upd.Parameters.AddWithValue("$ts", DateTimeOffset.UtcNow.ToString("O"));
                upd.Parameters.AddWithValue("$id", groupId);
                await upd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static void KeepIdentities(IReadOnlyList<ProfileEntity> existing, IReadOnlyList<ProxyProfile> incoming)
    {
        if (existing.Count == 0)
            return;

        var pool = existing.ToList();
        var used = new HashSet<string>(StringComparer.Ordinal);

        ProfileEntity? Take(Func<ProfileEntity, bool> match)
        {
            var hit = pool.FirstOrDefault(e => !used.Contains(e.Id) && match(e));
            if (hit is not null)
                used.Add(hit.Id);
            return hit;
        }

        foreach (var p in incoming)
        {
            var old =
                (string.IsNullOrEmpty(p.RawShareLink) ? null : Take(e => e.RawShareLink == p.RawShareLink))
                ?? Take(e => e.Protocol == p.Type && e.Port == p.Port
                             && string.Equals(e.Address, p.Address, StringComparison.OrdinalIgnoreCase)
                             && e.Name == p.Name)
                ?? Take(e => e.Protocol == p.Type && e.Port == p.Port
                             && string.Equals(e.Address, p.Address, StringComparison.OrdinalIgnoreCase));
            if (old is null)
                continue;

            p.Id = old.Id;
            p.LatencyMs ??= old.LatencyMs;
            try
            {
                var before = ProfileMapper.ToProxyProfile(old);
                if (string.IsNullOrEmpty(p.Country))
                    p.Country = before.Country;
                // The certificate switch the user set by hand outlives a subscription refresh.
                if (ExtraJson.Get(before, ExtraJson.UserInsecureKey) is { } choice)
                {
                    ExtraJson.SetInsecure(p, choice == "1");
                    p.RawShareLink = ShareLinkWriter.Write(p) ?? p.RawShareLink;
                    ExtraJson.Set(p, ExtraJson.UserInsecureKey, choice);
                }
            }
            catch { /* old row unreadable: nothing to keep */ }
        }
    }

    /// <summary>
    /// Remembers the country a server really exits in (found by Safeguard after connecting), so a
    /// server whose name carries no flag still shows one. Returns false when nothing changed.
    /// </summary>
    public async Task<bool> SetProfileCountryAsync(string profileId, string countryCode, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(countryCode) || countryCode.Length != 2)
            return false;
        var entity = await GetProfileAsync(profileId, cancellationToken).ConfigureAwait(false);
        if (entity is null)
            return false;
        var profile = ProfileMapper.ToProxyProfile(entity);
        var cc = countryCode.ToLowerInvariant();
        if (string.Equals(profile.Country, cc, StringComparison.OrdinalIgnoreCase))
            return false;
        profile.Country = cc;
        entity.ProfileJson = JsonSerializer.Serialize(profile, JsonDefaults.Options);
        await UpsertProfileAsync(entity, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>The country saved for a server by <see cref="SetProfileCountryAsync"/>, if any.</summary>
    public static string? SavedCountry(ProfileEntity entity)
    {
        try
        {
            var c = ProfileMapper.ToProxyProfile(entity).Country;
            return string.IsNullOrWhiteSpace(c) || c.Length != 2 ? null : c.ToLowerInvariant();
        }
        catch
        {
            return null;
        }
    }

    public async Task DeleteProfileAsync(string profileId, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var cmd = Conn().CreateCommand();
            cmd.CommandText = "DELETE FROM profiles WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", profileId);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task UpdateLatencyAsync(string profileId, int? latencyMs, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var cmd = Conn().CreateCommand();
            cmd.CommandText = "UPDATE profiles SET latency_ms = $lat WHERE id = $id;";
            cmd.Parameters.AddWithValue("$lat", (object?)latencyMs ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$id", profileId);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<RouteRule>> ListRouteRulesAsync(CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var cmd = Conn().CreateCommand();
            cmd.CommandText = """
                SELECT id, match_type, pattern, action, sort_order, enabled, remark
                FROM route_rules ORDER BY sort_order, pattern;
                """;
            var list = new List<RouteRule>();
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                list.Add(ReadRule(reader));
            return list;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task UpsertRouteRuleAsync(RouteRule rule, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rule);
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var cmd = Conn().CreateCommand();
            cmd.CommandText = """
                INSERT INTO route_rules (id, match_type, pattern, action, sort_order, enabled, remark)
                VALUES ($id, $mt, $pat, $act, $ord, $en, $rm)
                ON CONFLICT(id) DO UPDATE SET
                    match_type = excluded.match_type,
                    pattern = excluded.pattern,
                    action = excluded.action,
                    sort_order = excluded.sort_order,
                    enabled = excluded.enabled,
                    remark = excluded.remark;
                """;
            cmd.Parameters.AddWithValue("$id", rule.Id);
            cmd.Parameters.AddWithValue("$mt", (int)rule.MatchType);
            cmd.Parameters.AddWithValue("$pat", rule.Pattern);
            cmd.Parameters.AddWithValue("$act", (int)rule.Action);
            cmd.Parameters.AddWithValue("$ord", rule.SortOrder);
            cmd.Parameters.AddWithValue("$en", rule.Enabled ? 1 : 0);
            cmd.Parameters.AddWithValue("$rm", (object?)rule.Remark ?? DBNull.Value);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task DeleteRouteRuleAsync(string ruleId, CancellationToken cancellationToken = default)
    {
        await EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var cmd = Conn().CreateCommand();
            cmd.CommandText = "DELETE FROM route_rules WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", ruleId);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        _connection?.Dispose();
        _connection = null;
        _gate.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync().ConfigureAwait(false);
            _connection = null;
        }

        _gate.Dispose();
    }

    private async Task EnsureInitializedAsync(CancellationToken cancellationToken)
    {
        if (!_initialized)
            await InitializeAsync(cancellationToken).ConfigureAwait(false);
    }

    private SqliteConnection Conn() =>
        _connection ?? throw new InvalidOperationException("Database is not initialized.");

    private async Task ExecuteAsync(string sql, CancellationToken cancellationToken)
    {
        await using var cmd = Conn().CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<AppSettings?> GetSettingsCoreAsync(CancellationToken cancellationToken)
    {
        await using var cmd = Conn().CreateCommand();
        cmd.CommandText = "SELECT value_json FROM settings WHERE key = $key;";
        cmd.Parameters.AddWithValue("$key", SettingsKey);
        var result = await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        if (result is not string json || string.IsNullOrWhiteSpace(json))
            return null;
        var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonDefaults.Options) ?? new AppSettings();
        if (settings.DefaultsRevision < 1)
        {
            // Older versions turned the kill switch on for everyone; most never chose it.
            settings.SafeguardKillSwitch = false;
            settings.DefaultsRevision = 1;
            await SaveSettingsCoreAsync(settings, cancellationToken).ConfigureAwait(false);
        }
        return settings;
    }

    private async Task SaveSettingsCoreAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(settings, JsonDefaults.Options);
        await using var cmd = Conn().CreateCommand();
        cmd.CommandText = """
            INSERT INTO settings (key, value_json) VALUES ($key, $val)
            ON CONFLICT(key) DO UPDATE SET value_json = excluded.value_json;
            """;
        cmd.Parameters.AddWithValue("$key", SettingsKey);
        cmd.Parameters.AddWithValue("$val", json);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<List<GroupEntity>> ListGroupsCoreAsync(CancellationToken cancellationToken)
    {
        await using var cmd = Conn().CreateCommand();
        cmd.CommandText = """
            SELECT id, name, type, url, auto_update_minutes, last_updated_utc, sort_order, remark
            FROM groups ORDER BY sort_order, name;
            """;
        var list = new List<GroupEntity>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            list.Add(ReadGroup(reader));
        return list;
    }

    private async Task UpsertGroupCoreAsync(GroupEntity group, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(group.Id))
            group.Id = Guid.NewGuid().ToString("N");

        await using var cmd = Conn().CreateCommand();
        cmd.CommandText = """
            INSERT INTO groups (id, name, type, url, auto_update_minutes, last_updated_utc, sort_order, remark)
            VALUES ($id, $name, $type, $url, $aum, $lu, $ord, $rm)
            ON CONFLICT(id) DO UPDATE SET
                name = excluded.name,
                type = excluded.type,
                url = excluded.url,
                auto_update_minutes = excluded.auto_update_minutes,
                last_updated_utc = excluded.last_updated_utc,
                sort_order = excluded.sort_order,
                remark = excluded.remark;
            """;
        cmd.Parameters.AddWithValue("$id", group.Id);
        cmd.Parameters.AddWithValue("$name", group.Name);
        cmd.Parameters.AddWithValue("$type", (int)group.Type);
        cmd.Parameters.AddWithValue("$url", (object?)group.Url ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$aum", group.AutoUpdateMinutes);
        cmd.Parameters.AddWithValue("$lu", group.LastUpdatedUtc is null ? DBNull.Value : group.LastUpdatedUtc.Value.ToString("O"));
        cmd.Parameters.AddWithValue("$ord", group.SortOrder);
        cmd.Parameters.AddWithValue("$rm", (object?)group.Remark ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task UpsertProfileCoreAsync(ProfileEntity profile, CancellationToken cancellationToken, SqliteTransaction? tx = null)
    {
        if (string.IsNullOrWhiteSpace(profile.Id))
            profile.Id = Guid.NewGuid().ToString("N");

        await using var cmd = Conn().CreateCommand();
        if (tx is not null)
            cmd.Transaction = tx;

        cmd.CommandText = """
            INSERT INTO profiles (
                id, group_id, name, protocol, address, port, profile_json, raw_share_link,
                latency_ms, traffic_up, traffic_down, sort_order, updated_utc)
            VALUES (
                $id, $gid, $name, $proto, $addr, $port, $json, $raw,
                $lat, $up, $down, $ord, $upd)
            ON CONFLICT(id) DO UPDATE SET
                group_id = excluded.group_id,
                name = excluded.name,
                protocol = excluded.protocol,
                address = excluded.address,
                port = excluded.port,
                profile_json = excluded.profile_json,
                raw_share_link = excluded.raw_share_link,
                latency_ms = excluded.latency_ms,
                traffic_up = excluded.traffic_up,
                traffic_down = excluded.traffic_down,
                sort_order = excluded.sort_order,
                updated_utc = excluded.updated_utc;
            """;
        cmd.Parameters.AddWithValue("$id", profile.Id);
        cmd.Parameters.AddWithValue("$gid", profile.GroupId);
        cmd.Parameters.AddWithValue("$name", profile.Name);
        cmd.Parameters.AddWithValue("$proto", (int)profile.Protocol);
        cmd.Parameters.AddWithValue("$addr", Seal(profile.Address));
        cmd.Parameters.AddWithValue("$port", profile.Port);
        cmd.Parameters.AddWithValue("$json", Seal(profile.ProfileJson));
        cmd.Parameters.AddWithValue("$raw", profile.RawShareLink is null ? DBNull.Value : Seal(profile.RawShareLink));
        cmd.Parameters.AddWithValue("$lat", (object?)profile.LatencyMs ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$up", profile.TrafficUp);
        cmd.Parameters.AddWithValue("$down", profile.TrafficDown);
        cmd.Parameters.AddWithValue("$ord", profile.SortOrder);
        cmd.Parameters.AddWithValue("$upd", profile.UpdatedUtc.ToString("O"));
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    // Server addresses, configs and links are kept encrypted for this user and device (LocalSecret), so the
    // database file alone reveals no server. Rows written by older versions are still read as-is.
    private const string SealedPrefix = "enc1:";

    private static string Seal(string value) =>
        Locking.LocalSecret.IsAvailable && value.Length > 0 && !value.StartsWith(SealedPrefix, StringComparison.Ordinal)
            ? SealedPrefix + Locking.LocalSecret.ProtectString(value, "profile")
            : value;

    private static string Unseal(string value)
    {
        if (!value.StartsWith(SealedPrefix, StringComparison.Ordinal)) return value;
        return Locking.LocalSecret.IsAvailable
            ? Locking.LocalSecret.UnprotectString(value[SealedPrefix.Length..], "profile") ?? ""
            : "";
    }

    internal static bool IsSealed(string value) => value.StartsWith(SealedPrefix, StringComparison.Ordinal);

    private static GroupEntity ReadGroup(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(0),
        Name = reader.GetString(1),
        Type = (GroupType)reader.GetInt32(2),
        Url = reader.IsDBNull(3) ? null : reader.GetString(3),
        AutoUpdateMinutes = reader.GetInt32(4),
        LastUpdatedUtc = reader.IsDBNull(5) ? null : DateTimeOffset.Parse(reader.GetString(5)),
        SortOrder = reader.GetInt32(6),
        Remark = reader.IsDBNull(7) ? null : reader.GetString(7),
    };

    private static ProfileEntity ReadProfile(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(0),
        GroupId = reader.GetString(1),
        Name = reader.GetString(2),
        Protocol = (ProtocolType)reader.GetInt32(3),
        Address = Unseal(reader.GetString(4)),
        Port = reader.GetInt32(5),
        ProfileJson = Unseal(reader.GetString(6)),
        RawShareLink = reader.IsDBNull(7) ? null : Unseal(reader.GetString(7)),
        LatencyMs = reader.IsDBNull(8) ? null : reader.GetInt32(8),
        TrafficUp = reader.GetInt64(9),
        TrafficDown = reader.GetInt64(10),
        SortOrder = reader.GetInt32(11),
        UpdatedUtc = DateTimeOffset.Parse(reader.GetString(12)),
    };

    private static RouteRule ReadRule(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(0),
        MatchType = (Models.MatchType)reader.GetInt32(1),
        Pattern = reader.GetString(2),
        Action = (RuleAction)reader.GetInt32(3),
        SortOrder = reader.GetInt32(4),
        Enabled = reader.GetInt32(5) != 0,
        Remark = reader.IsDBNull(6) ? null : reader.GetString(6),
    };
}
