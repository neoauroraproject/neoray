using System.Text;
using Android.Security.Keystore;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;
using Neoray.Engine.Locking;

namespace Neoray.Android.Platform;

/// <summary>
/// <see cref="ISecretStore"/> on Android: AES-256-GCM with a key generated inside the Android Keystore,
/// so it can't be copied off the phone (StrongBox/TEE where the phone has one). The purpose string is
/// bound as associated data, so data sealed for one purpose does not open for another.
/// Layout: 12-byte IV, then ciphertext with its 16-byte tag.
/// </summary>
public sealed class KeystoreSecretStore : ISecretStore
{
    private const string Provider = "AndroidKeyStore";
    private const string Alias = "neoray.local.v1";
    private const string Transformation = "AES/GCM/NoPadding";
    private const int IvLength = 12;
    private const int TagBits = 128;
    private readonly object _gate = new();
    private IKey? _key;

    public byte[] Protect(byte[] plain, string purpose)
    {
        var cipher = Cipher.GetInstance(Transformation)!;
        cipher.Init(CipherMode.EncryptMode, Key());
        cipher.UpdateAAD(Aad(purpose));
        var sealedBytes = cipher.DoFinal(plain)!;
        var iv = cipher.GetIV()!;
        if (iv.Length != IvLength) throw new InvalidOperationException("Unexpected IV length from the Keystore.");
        var result = new byte[IvLength + sealedBytes.Length];
        Buffer.BlockCopy(iv, 0, result, 0, IvLength);
        Buffer.BlockCopy(sealedBytes, 0, result, IvLength, sealedBytes.Length);
        return result;
    }

    public byte[]? Unprotect(byte[] protectedData, string purpose)
    {
        if (protectedData.Length < IvLength + TagBits / 8) return null;
        try
        {
            var cipher = Cipher.GetInstance(Transformation)!;
            cipher.Init(CipherMode.DecryptMode, Key(), new GCMParameterSpec(TagBits, protectedData, 0, IvLength));
            cipher.UpdateAAD(Aad(purpose));
            return cipher.DoFinal(protectedData, IvLength, protectedData.Length - IvLength);
        }
        catch (Java.Lang.Exception)
        {
            // Wrong purpose, edited data, or a key that was wiped (app data cleared): unreadable.
            return null;
        }
    }

    private static byte[] Aad(string purpose) => Encoding.UTF8.GetBytes("neoray/" + purpose);

    private IKey Key()
    {
        lock (_gate)
        {
            if (_key is not null) return _key;
            var store = KeyStore.GetInstance(Provider)!;
            store.Load(null);
            if (store.GetKey(Alias, null) is { } existing)
                return _key = existing;

            var generator = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, Provider)!;
            generator.Init(new KeyGenParameterSpec.Builder(Alias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
                .SetBlockModes(KeyProperties.BlockModeGcm)
                .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)
                .SetKeySize(256)
                .SetRandomizedEncryptionRequired(true)
                .Build());
            return _key = generator.GenerateKey()!;
        }
    }
}
