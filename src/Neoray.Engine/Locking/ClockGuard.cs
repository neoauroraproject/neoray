using System.Buffers.Binary;
using System.Runtime.Versioning;

namespace Neoray.Engine.Locking;

/// <summary>
/// Expiry only means something if the clock cannot simply be turned back. This keeps the latest time
/// this PC has seen (DPAPI-protected, so it cannot be edited by hand) and refuses times well before it.
/// Deleting the file resets it, so this stops a casual clock change, not a determined user; a
/// server-backed lock is the strong answer to expiry.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ClockGuard
{
    /// <summary>Normal clock drift and time-zone sync must never lock anyone out.</summary>
    public static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(30);

    private readonly string _path;
    private readonly object _gate = new();

    public ClockGuard(string path) => _path = path;

    /// <summary>Records <paramref name="now"/> and says whether it can be trusted.</summary>
    public bool Check(DateTimeOffset now)
    {
        lock (_gate)
        {
            var seen = ReadHighWater();
            if (seen is { } last && now < last - Tolerance) return false;
            if (seen is null || now > seen.Value) WriteHighWater(now);
            return true;
        }
    }

    private DateTimeOffset? ReadHighWater()
    {
        try
        {
            if (!File.Exists(_path)) return null;
            var plain = LocalSecret.Unprotect(File.ReadAllBytes(_path), "clock");
            if (plain is null || plain.Length != 8) return null; // unreadable (other PC, edited): start over
            return DateTimeOffset.FromUnixTimeSeconds(BinaryPrimitives.ReadInt64BigEndian(plain));
        }
        catch (IOException)
        {
            return null;
        }
    }

    private void WriteHighWater(DateTimeOffset now)
    {
        try
        {
            var plain = new byte[8];
            BinaryPrimitives.WriteInt64BigEndian(plain, now.ToUnixTimeSeconds());
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllBytes(_path, LocalSecret.Protect(plain, "clock"));
        }
        catch (IOException)
        {
            // Next check tries again.
        }
    }
}
