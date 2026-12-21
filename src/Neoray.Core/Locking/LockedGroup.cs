using Neoray.Engine.Models;
using Neoray.Engine.Services;

namespace Neoray.Engine.Locking;

/// <summary>
/// Every locked config lands in one group, "Locked" (like "Local"), instead of a group per lock.
/// The group is marked as a lock, so its servers' details stay hidden; each server carries its own
/// lock tag (and expiry) under its profile id, which <see cref="LockPolicy.EnsureUsableAsync"/> checks.
/// </summary>
public static class LockedGroup
{
    public const string Remark = "locked";
    public const string Name = "Locked";

    public static async Task<GroupEntity> GetOrCreateAsync(DatabaseService db, CancellationToken ct = default)
    {
        var existing = (await db.ListGroupsAsync(ct).ConfigureAwait(false))
            .FirstOrDefault(g => g.Type == GroupType.Local && g.Remark == Remark);
        if (existing is not null)
            return existing;
        var group = new GroupEntity { Name = Name, Type = GroupType.Local, Remark = Remark };
        await db.UpsertGroupAsync(group, ct).ConfigureAwait(false);
        await db.MarkServiceGroupAsync(group.Id, LockPolicy.ProviderFor(null), ct).ConfigureAwait(false);
        return group;
    }

    /// <summary>Adds an opened lock's servers to the Locked group, each tagged with the lock's expiry.</summary>
    public static async Task<IReadOnlyList<ProfileEntity>> ImportAsync(
        DatabaseService db, SubscriptionService subs, LockedPayload payload, CancellationToken ct = default)
    {
        var group = await GetOrCreateAsync(db, ct).ConfigureAwait(false);
        var added = await subs.ImportShareLinksAsync(payload.ShareLink, group.Id, ct).ConfigureAwait(false);
        if (added.Count == 0)
            throw new InvalidOperationException("The locked config opened, but the server inside isn't supported.");

        // Names come from the lock, never from the links inside (a link's own remark can carry an address).
        // A group lock (0.2.3+) names each server; otherwise every server gets the lock's name.
        var names = payload.Names is { Count: > 0 } list && list.Count == added.Count ? list : null;
        var tag = LockPolicy.ProviderFor(payload.ExpiresUtc);
        for (var i = 0; i < added.Count; i++)
        {
            added[i].Name = names is not null && !string.IsNullOrWhiteSpace(names[i]) ? names[i].Trim()
                : string.IsNullOrWhiteSpace(payload.Name) ? $"Locked server {i + 1}"
                : added.Count == 1 ? payload.Name!.Trim()
                : $"{payload.Name!.Trim()} {i + 1}";
            await db.UpsertProfileAsync(added[i], ct).ConfigureAwait(false);
            await db.MarkServiceGroupAsync(added[i].Id, tag, ct).ConfigureAwait(false);
        }
        return added;
    }

    /// <summary>
    /// Older versions gave each lock a group of its own (remark "lock:&lt;id&gt;"): move their servers
    /// into the Locked group, keeping each one's expiry, and drop the empty groups.
    /// </summary>
    public static async Task MergeOldGroupsAsync(DatabaseService db, CancellationToken ct = default)
    {
        var old = (await db.ListGroupsAsync(ct).ConfigureAwait(false))
            .Where(g => g.Remark is { } r && r.StartsWith("lock:", StringComparison.Ordinal))
            .ToList();
        if (old.Count == 0)
            return;
        var services = await db.GetServiceGroupsAsync(ct).ConfigureAwait(false);
        var target = await GetOrCreateAsync(db, ct).ConfigureAwait(false);
        foreach (var g in old)
        {
            var tag = services.TryGetValue(g.Id, out var p) && LockPolicy.IsLock(p) ? p : LockPolicy.ProviderFor(null);
            foreach (var profile in await db.ListProfilesAsync(g.Id, ct).ConfigureAwait(false))
            {
                profile.GroupId = target.Id;
                await db.UpsertProfileAsync(profile, ct).ConfigureAwait(false);
                await db.MarkServiceGroupAsync(profile.Id, tag, ct).ConfigureAwait(false);
            }
            await db.DeleteGroupAsync(g.Id, ct).ConfigureAwait(false);
        }
    }
}
