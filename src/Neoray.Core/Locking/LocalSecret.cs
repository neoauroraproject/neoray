using System.Text;

namespace Neoray.Engine.Locking;

/// <summary>
/// Keeps data readable only on this device, for this user: DPAPI on Windows, the Android Keystore on
/// Android. Locked configs, server addresses in the database and the clock guard are stored this way.
/// </summary>
public interface ISecretStore
{
    byte[] Protect(byte[] plain, string purpose);

    /// <summary>Null when the data was made on another device or by another user, or was edited.</summary>
    byte[]? Unprotect(byte[] protectedData, string purpose);
}

/// <summary>
/// The device's <see cref="ISecretStore"/>. Windows gets DPAPI without any setup; other platforms set
/// <see cref="Store"/> once at start-up (Android: a Keystore-backed store) before the engine runs.
/// Without a store, data is kept as it was before sealing existed: plain, and locks skip the clock check.
/// </summary>
public static class LocalSecret
{
    private static ISecretStore? _store = OperatingSystem.IsWindows() ? new DpapiSecretStore() : null;

    public static ISecretStore? Store
    {
        get => _store;
        set => _store = value;
    }

    public static bool IsAvailable => _store is not null;

    private static ISecretStore Required =>
        _store ?? throw new PlatformNotSupportedException("No secret store is set for this platform.");

    public static byte[] Protect(byte[] plain, string purpose) => Required.Protect(plain, purpose);

    public static byte[]? Unprotect(byte[] protectedData, string purpose) => Required.Unprotect(protectedData, purpose);

    public static string ProtectString(string text, string purpose) =>
        Convert.ToBase64String(Protect(Encoding.UTF8.GetBytes(text), purpose));

    public static string? UnprotectString(string base64, string purpose)
    {
        try
        {
            var plain = Unprotect(Convert.FromBase64String(base64), purpose);
            return plain is null ? null : Encoding.UTF8.GetString(plain);
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
