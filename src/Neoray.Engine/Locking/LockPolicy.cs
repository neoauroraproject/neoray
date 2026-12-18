using Neoray.Engine.Services;

namespace Neoray.Engine.Locking;

/// <summary>
/// Locked configs are stored as a subscription-like group marked <c>lock:&lt;unix expiry&gt;</c>
/// (0 = never). Every connect checks it here, whatever screen started the connection.
/// </summary>
public static class LockPolicy
{
    public const string LockProvider = "lock";

    public static string ProviderFor(DateTimeOffset? expiresUtc) =>
        $"{LockProvider}:{expiresUtc?.ToUnixTimeSeconds() ?? 0}";

    /// <summary>Expiry of a lock group's provider tag; null when it never expires or isn't a lock.</summary>
    public static DateTimeOffset? ExpiryOf(string? provider)
    {
        if (provider is null || !provider.StartsWith(LockProvider + ":", StringComparison.Ordinal)) return null;
        return long.TryParse(provider[(LockProvider.Length + 1)..], out var unix) && unix > 0
            ? DateTimeOffset.FromUnixTimeSeconds(unix)
            : null;
    }

    public static bool IsLock(string? provider) =>
        provider is not null && provider.StartsWith(LockProvider + ":", StringComparison.Ordinal);

    public static ClockGuard? Clock(PathsService paths) =>
        OperatingSystem.IsWindows() ? new ClockGuard(Path.Combine(paths.Data, "lock.clock")) : null;

    /// <summary>Throws with a plain reason when this server may not be used any more.</summary>
    public static async Task EnsureUsableAsync(DatabaseService db, PathsService paths, string groupId, CancellationToken cancellationToken)
    {
        var services = await db.GetServiceGroupsAsync(cancellationToken).ConfigureAwait(false);
        if (!services.TryGetValue(groupId, out var provider) || !IsLock(provider)) return;

        var now = DateTimeOffset.UtcNow;
        if (OperatingSystem.IsWindows() && Clock(paths) is { } clock && !clock.Check(now))
            throw new InvalidOperationException("This PC's clock was turned back, so locked configs are paused. Set the correct time and try again.");
        if (ExpiryOf(provider) is { } expires && now >= expires)
            throw new InvalidOperationException($"This locked config expired on {expires.ToLocalTime():d MMM yyyy}. Ask whoever shared it for a new one.");
    }
}
