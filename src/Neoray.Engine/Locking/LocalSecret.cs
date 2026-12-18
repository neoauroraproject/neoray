using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace Neoray.Engine.Locking;

/// <summary>
/// Windows DPAPI for this user: what it protects can only be read back by the same Windows account
/// on the same PC. Locked configs are stored this way, never as plain text in the database.
/// </summary>
[SupportedOSPlatform("windows")]
public static class LocalSecret
{
    private const int CryptProtectUiForbidden = 0x1;

    public static byte[] Protect(byte[] plain, string purpose)
    {
        var entropy = Entropy(purpose);
        var input = Pin(plain);
        var extra = Pin(entropy);
        try
        {
            if (!CryptProtectData(ref input.Blob, null, ref extra.Blob, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out var output))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            return Take(output);
        }
        finally
        {
            input.Handle.Free();
            extra.Handle.Free();
        }
    }

    /// <summary>Null when the data was made by another user or PC, or was edited.</summary>
    public static byte[]? Unprotect(byte[] protectedData, string purpose)
    {
        var entropy = Entropy(purpose);
        var input = Pin(protectedData);
        var extra = Pin(entropy);
        try
        {
            if (!CryptUnprotectData(ref input.Blob, IntPtr.Zero, ref extra.Blob, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out var output))
                return null;
            return Take(output);
        }
        finally
        {
            input.Handle.Free();
            extra.Handle.Free();
        }
    }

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

    private static byte[] Entropy(string purpose) => Encoding.UTF8.GetBytes("neoray/" + purpose);

    private static (DataBlob Blob, GCHandle Handle) Pin(byte[] data)
    {
        var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
        return (new DataBlob { Size = data.Length, Data = handle.AddrOfPinnedObject() }, handle);
    }

    private static byte[] Take(DataBlob blob)
    {
        try
        {
            var bytes = new byte[blob.Size];
            Marshal.Copy(blob.Data, bytes, 0, blob.Size);
            return bytes;
        }
        finally
        {
            LocalFree(blob.Data);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Size;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref DataBlob dataIn, string? description, ref DataBlob entropy,
        IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("crypt32.dll", SetLastError = true)]
    private static extern bool CryptUnprotectData(ref DataBlob dataIn, IntPtr description, ref DataBlob entropy,
        IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr mem);
}
