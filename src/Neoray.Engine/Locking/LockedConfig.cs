using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Neoray.Engine.Locking;

/// <summary>What a locked config carries once it is opened. Only Neoray ever sees it.</summary>
public sealed record LockedPayload
{
    /// <summary>
    /// The original server link (vless://, vmess://, wireguard://, openvpn://, …). Never shown or
    /// exported. A lock of several servers holds one link per line.
    /// </summary>
    public required string ShareLink { get; init; }

    /// <summary>Name to show instead of the address (the group's name when there are several servers).</summary>
    public string? Name { get; init; }

    /// <summary>
    /// Since 0.2.3: one display name per line of <see cref="ShareLink"/>, in order, for locks of a
    /// whole group. Older versions ignore it and use <see cref="Name"/> for every server.
    /// </summary>
    public IReadOnlyList<string>? Names { get; init; }

    /// <summary>Random id, so a lock can be recognised (and later revoked) without its contents.</summary>
    public string LockId { get; init; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();

    public DateTimeOffset IssuedUtc { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>After this the config stops connecting. Null: never expires.</summary>
    public DateTimeOffset? ExpiresUtc { get; init; }
}

/// <summary>What can be read from a locked link without the password: enough to explain it.</summary>
public sealed record LockedHeader(bool NeedsPassword, DateTimeOffset? ExpiresUtc);

public enum LockError
{
    None,
    NotALock,
    BadFormat,
    UnsupportedVersion,
    PasswordRequired,
    /// <summary>Wrong password, or the link was edited. AES-GCM cannot tell the two apart, on purpose.</summary>
    WrongPasswordOrTampered,
    Expired,
    /// <summary>The PC clock is earlier than a time this PC has already seen: someone turned it back.</summary>
    ClockRolledBack,
}

public sealed record LockedOpenResult(LockError Error, LockedPayload? Payload)
{
    public bool Ok => Error == LockError.None;
}

/// <summary>
/// Locked configs: <c>neoray://lock/1/&lt;base64url&gt;</c>. The server link inside is encrypted with
/// AES-256-GCM; the key comes from the password (PBKDF2-SHA512, 600k rounds) mixed through HKDF with
/// a key only Neoray knows. The header (version, salt, rounds, expiry) is authenticated as associated
/// data, so changing the expiry breaks the link instead of extending it.
/// <para>
/// Limits, stated plainly: without a password the key is only as secret as Neoray's own code, which is
/// open source; anyone who can run Neoray can open the config in memory; and the server address is
/// visible on the network while connected. A password is what makes a lock hard to open.
/// </para>
/// </summary>
public static class LockedConfig
{
    public const string Prefix = "neoray://lock/1/";

    private const byte Version = 1;
    private const byte FlagPassword = 0x01;
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int HeaderSize = 3 + 1 + 1 + 4 + SaltSize + 8 + NonceSize; // 45
    public const int DefaultIterations = 600_000;
    private const int MinIterations = 100_000;
    private const int MaxIterations = 5_000_000;

    // Mixed into every key. It keeps other apps from opening password-less locks with a generic
    // tool; it is not a secret from anyone who reads this file.
    private static readonly byte[] AppKey = Convert.FromHexString(
        "6E656F7261792D6C6F636B2D7631A3F14C2E9B7D05E8C61A4F3B92D7E0581C");

    private static readonly JsonSerializerOptions Json = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static bool IsLockedLink(string? text) =>
        text is not null && text.TrimStart().StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>Starts like a sealed lock ("NRL" + version) and is long enough to be one.</summary>
    public static bool IsLockedBytes(ReadOnlySpan<byte> data) =>
        data.Length >= HeaderSize + TagSize + 2 && data[..3].SequenceEqual("NRL"u8);

    /// <summary>The sealed bytes inside a locked link (what a <c>.neoray</c> file holds); null when it isn't one.</summary>
    public static byte[]? ToBytes(string link) =>
        Decode(link, out var error) is { } blob && error == LockError.None ? blob : null;

    /// <summary>The locked link for sealed bytes read from a <c>.neoray</c> file.</summary>
    public static string FromBytes(ReadOnlySpan<byte> blob) => Prefix + Base64Url(blob.ToArray());

    /// <summary>Lock a server link. A password is strongly recommended; an empty one means none.</summary>
    public static string Seal(LockedPayload payload, string? password, int iterations = DefaultIterations)
    {
        ArgumentNullException.ThrowIfNull(payload);
        if (string.IsNullOrWhiteSpace(payload.ShareLink)) throw new ArgumentException("Nothing to lock.", nameof(payload));
        if (IsLockedLink(payload.ShareLink)) throw new ArgumentException("This config is already locked.", nameof(payload));
        if (iterations is < MinIterations or > MaxIterations) throw new ArgumentOutOfRangeException(nameof(iterations));

        var hasPassword = !string.IsNullOrEmpty(password);
        var header = new byte[HeaderSize];
        "NRL"u8.CopyTo(header);
        header[3] = Version;
        header[4] = hasPassword ? FlagPassword : (byte)0;
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(5, 4), hasPassword ? (uint)iterations : 0u);
        RandomNumberGenerator.Fill(header.AsSpan(9, SaltSize));
        BinaryPrimitives.WriteInt64BigEndian(header.AsSpan(25, 8), payload.ExpiresUtc?.ToUnixTimeSeconds() ?? 0);
        RandomNumberGenerator.Fill(header.AsSpan(33, NonceSize));

        var plain = JsonSerializer.SerializeToUtf8Bytes(payload, Json);
        var key = DeriveKey(password, header.AsSpan(9, SaltSize), hasPassword ? iterations : 0);
        var blob = new byte[HeaderSize + plain.Length + TagSize];
        header.CopyTo(blob, 0);
        try
        {
            using var gcm = new AesGcm(key, TagSize);
            gcm.Encrypt(header.AsSpan(33, NonceSize), plain,
                blob.AsSpan(HeaderSize, plain.Length), blob.AsSpan(HeaderSize + plain.Length, TagSize), header);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plain);
        }
        return Prefix + Base64Url(blob);
    }

    /// <summary>Read what a lock says about itself, without opening it.</summary>
    public static LockedHeader? PeekHeader(string link)
    {
        var blob = Decode(link, out var error);
        if (blob is null || error != LockError.None) return null;
        var expires = BinaryPrimitives.ReadInt64BigEndian(blob.AsSpan(25, 8));
        return new LockedHeader((blob[4] & FlagPassword) != 0,
            expires == 0 ? null : DateTimeOffset.FromUnixTimeSeconds(expires));
    }

    /// <summary>Open a lock. <paramref name="now"/> must already be checked against <see cref="ClockGuard"/>.</summary>
    public static LockedOpenResult Open(string link, string? password, DateTimeOffset now)
    {
        var blob = Decode(link, out var error);
        if (blob is null) return new(error, null);

        var needsPassword = (blob[4] & FlagPassword) != 0;
        if (needsPassword && string.IsNullOrEmpty(password)) return new(LockError.PasswordRequired, null);
        var iterations = (int)BinaryPrimitives.ReadUInt32BigEndian(blob.AsSpan(5, 4));
        if (needsPassword && iterations is < MinIterations or > MaxIterations) return new(LockError.BadFormat, null);

        var header = blob.AsSpan(0, HeaderSize);
        var cipherLength = blob.Length - HeaderSize - TagSize;
        var plain = new byte[cipherLength];
        var key = DeriveKey(needsPassword ? password : null, blob.AsSpan(9, SaltSize), needsPassword ? iterations : 0);
        try
        {
            using var gcm = new AesGcm(key, TagSize);
            gcm.Decrypt(blob.AsSpan(33, NonceSize), blob.AsSpan(HeaderSize, cipherLength),
                blob.AsSpan(HeaderSize + cipherLength, TagSize), plain, header);
        }
        catch (AuthenticationTagMismatchException)
        {
            return new(LockError.WrongPasswordOrTampered, null);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }

        LockedPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<LockedPayload>(plain, Json);
        }
        catch (JsonException)
        {
            payload = null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
        if (payload is null || string.IsNullOrWhiteSpace(payload.ShareLink)) return new(LockError.BadFormat, null);

        // The header's expiry is the one that counts: it is authenticated and readable before opening.
        var expires = BinaryPrimitives.ReadInt64BigEndian(blob.AsSpan(25, 8));
        if (expires != 0 && now.ToUnixTimeSeconds() >= expires) return new(LockError.Expired, null);
        return new(LockError.None, payload with
        {
            ExpiresUtc = expires == 0 ? null : DateTimeOffset.FromUnixTimeSeconds(expires),
        });
    }

    private static byte[]? Decode(string link, out LockError error)
    {
        error = LockError.None;
        if (!IsLockedLink(link))
        {
            error = LockError.NotALock;
            return null;
        }
        var body = link.Trim()[Prefix.Length..];
        byte[] blob;
        try
        {
            blob = FromBase64Url(body);
        }
        catch (FormatException)
        {
            error = LockError.BadFormat;
            return null;
        }
        if (blob.Length < HeaderSize + TagSize + 2 || !blob.AsSpan(0, 3).SequenceEqual("NRL"u8))
        {
            error = LockError.BadFormat;
            return null;
        }
        if (blob[3] != Version)
        {
            error = LockError.UnsupportedVersion;
            return null;
        }
        return blob;
    }

    private static byte[] DeriveKey(string? password, ReadOnlySpan<byte> salt, int iterations)
    {
        var ikm = new byte[32];
        try
        {
            if (!string.IsNullOrEmpty(password))
            {
                var pw = Encoding.UTF8.GetBytes(password.Normalize(NormalizationForm.FormC));
                try
                {
                    Rfc2898DeriveBytes.Pbkdf2(pw, salt, ikm, iterations, HashAlgorithmName.SHA512);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(pw);
                }
            }
            var info = new byte[AppKey.Length + 1];
            AppKey.CopyTo(info, 0);
            info[^1] = Version;
            return HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 32, salt.ToArray(), info);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(ikm);
        }
    }

    private static string Base64Url(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] FromBase64Url(string s)
    {
        s = s.Trim().Replace('-', '+').Replace('_', '/');
        s = (s.Length % 4) switch { 2 => s + "==", 3 => s + "=", 0 => s, _ => throw new FormatException() };
        return Convert.FromBase64String(s);
    }
}
