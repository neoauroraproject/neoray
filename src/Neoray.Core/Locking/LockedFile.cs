using System.Text;

namespace Neoray.Engine.Locking;

/// <summary>
/// A locked config as a file: <c>Frankfurt.neoray</c>. The file holds the same sealed bytes as a
/// <c>neoray://lock/1/…</c> link (see <see cref="LockedConfig"/>), written raw instead of base64, so
/// the two are interchangeable and every Neoray (Windows now, Android later) opens both. The
/// byte layout is documented in <c>docs/LOCKED-FILE.md</c>.
/// <para>
/// Any server Neoray can write a link for can be locked: V2Ray/Xray and sing-box protocols, WireGuard,
/// OpenVPN (the whole .ovpn travels inside) and the Windows VPNs. One file can hold a whole group.
/// </para>
/// </summary>
public static class LockedFile
{
    public const string Extension = ".neoray";

    /// <summary>Far above any real lock (an .ovpn with certificates is ~10 KB); keeps junk out.</summary>
    public const long MaxSize = 2_000_000;

    /// <summary>The file's bytes for a locked link.</summary>
    public static byte[] ToFileBytes(string lockedLink) =>
        LockedConfig.ToBytes(lockedLink) ?? throw new ArgumentException("Not a locked config.", nameof(lockedLink));

    /// <summary>
    /// The locked link inside a file: raw sealed bytes, or (for files saved by hand) a text file
    /// holding a <c>neoray://lock/</c> link. Null when the file is something else.
    /// </summary>
    public static string? ToLink(ReadOnlySpan<byte> file)
    {
        if (LockedConfig.IsLockedBytes(file))
            return LockedConfig.FromBytes(file);
        if (file.Length > MaxSize) return null;
        var text = Encoding.UTF8.GetString(file).Trim().TrimStart('\uFEFF').Trim();
        return LockedConfig.IsLockedLink(text) && !text.Contains('\n') ? text : null;
    }

    /// <summary>Reads a file and returns its locked link, or null when it isn't a lock (or can't be read).</summary>
    public static string? TryRead(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > MaxSize) return null;
            return ToLink(File.ReadAllBytes(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>A safe file name for a lock: the name people will see, without characters Windows refuses.</summary>
    public static string FileNameFor(string? name)
    {
        var bad = Path.GetInvalidFileNameChars().Concat(['/', '\\', ':', '*', '?', '"', '<', '>', '|']).ToHashSet();
        var clean = new string((name ?? "").Where(c => !bad.Contains(c) && !char.IsControl(c)).ToArray()).Trim().Trim('.');
        if (clean.Length > 60) clean = clean[..60].Trim();
        return (clean.Length == 0 ? "Locked config" : clean) + Extension;
    }
}
