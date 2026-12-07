using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace OpenDeviceToolkit.Core;

/// <summary>
/// Protects small secrets (AI provider API keys) at rest.
/// <list type="bullet">
/// <item>Windows: DPAPI, CurrentUser scope. This is the original format, so existing key files keep working.</item>
/// <item>Linux/macOS: AES-256-GCM with a random key stored in a 0600 file under the per-user config directory.</item>
/// </list>
/// This is local at-rest protection, not a hardware keystore: anyone who can read
/// the user's files can read the key. It exists so plaintext keys never sit in
/// appsettings.json, logs or the repository.
/// </summary>
internal static class SecretProtector
{
    private const byte AesFormatVersion = 1;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int KeySize = 32;

    public static byte[] Protect(byte[] plaintext)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        if (plaintext.Length == 0)
            throw new ArgumentException("Plaintext must not be empty.", nameof(plaintext));

        return OperatingSystem.IsWindows() ? ProtectWithDpapi(plaintext) : ProtectWithAes(plaintext);
    }

    public static byte[] Unprotect(byte[] encrypted)
    {
        ArgumentNullException.ThrowIfNull(encrypted);
        if (encrypted.Length == 0)
            throw new ArgumentException("Encrypted data must not be empty.", nameof(encrypted));

        // A file written by the Windows DPAPI path cannot be read on Unix (and vice
        // versa); the key store treats that as an empty store and asks for the key again.
        return OperatingSystem.IsWindows() ? UnprotectWithDpapi(encrypted) : UnprotectWithAes(encrypted);
    }

    /// <summary>Short description of the protection used, for status output.</summary>
    public static string Describe() => OperatingSystem.IsWindows()
        ? "Windows DPAPI (CurrentUser)"
        : "AES-256-GCM with a user-only key file";

    private static string KeyFilePath => Path.Combine(PlatformPaths.ConfigDirectory, "secret.key");

    private static byte[] LoadOrCreateKey()
    {
        var path = KeyFilePath;
        if (File.Exists(path))
        {
            var existing = File.ReadAllBytes(path);
            if (existing.Length == KeySize)
                return existing;
        }

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var key = RandomNumberGenerator.GetBytes(KeySize);
        File.WriteAllBytes(path, key);
        PlatformPaths.RestrictToOwner(path);
        return key;
    }

    private static byte[] ProtectWithAes(byte[] plaintext)
    {
        var key = LoadOrCreateKey();
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[TagSize];

        using (var aes = new AesGcm(key, TagSize))
            aes.Encrypt(nonce, plaintext, ciphertext, tag, associatedData: null);

        var output = new byte[1 + NonceSize + TagSize + ciphertext.Length];
        output[0] = AesFormatVersion;
        Buffer.BlockCopy(nonce, 0, output, 1, NonceSize);
        Buffer.BlockCopy(tag, 0, output, 1 + NonceSize, TagSize);
        Buffer.BlockCopy(ciphertext, 0, output, 1 + NonceSize + TagSize, ciphertext.Length);
        return output;
    }

    private static byte[] UnprotectWithAes(byte[] encrypted)
    {
        if (encrypted.Length < 1 + NonceSize + TagSize || encrypted[0] != AesFormatVersion)
            throw new CryptographicException("Unrecognised protected file format.");

        var key = LoadOrCreateKey();
        var nonce = encrypted.AsSpan(1, NonceSize);
        var tag = encrypted.AsSpan(1 + NonceSize, TagSize);
        var ciphertext = encrypted.AsSpan(1 + NonceSize + TagSize);
        var plaintext = new byte[ciphertext.Length];

        using var aes = new AesGcm(key, TagSize);
        aes.Decrypt(nonce, ciphertext, tag, plaintext, associatedData: null);
        return plaintext;
    }

    // ---- Windows DPAPI (original implementation, kept byte-for-byte compatible) ----

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Size;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CryptProtectData(ref DataBlob dataIn, string? description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("crypt32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CryptUnprotectData(ref DataBlob dataIn, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalAlloc(uint flags, UIntPtr bytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr memory);

    private const uint LmemZeroInitialize = 0x0008;

    private static byte[] ProtectWithDpapi(byte[] plaintext)
    {
        var dataIn = AllocateBlob(plaintext);
        try
        {
            if (!CryptProtectData(ref dataIn, "OpenDeviceToolkit.Ai", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out var dataOut))
                throw new CryptographicException("DPAPI CryptProtectData failed.");
            try
            {
                return CopyOut(dataOut);
            }
            finally
            {
                LocalFree(dataOut.Data);
            }
        }
        finally
        {
            LocalFree(dataIn.Data);
        }
    }

    private static byte[] UnprotectWithDpapi(byte[] encrypted)
    {
        var dataIn = AllocateBlob(encrypted);
        try
        {
            if (!CryptUnprotectData(ref dataIn, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, out var dataOut))
                throw new CryptographicException("DPAPI CryptUnprotectData failed.");
            try
            {
                return CopyOut(dataOut);
            }
            finally
            {
                LocalFree(dataOut.Data);
            }
        }
        finally
        {
            LocalFree(dataIn.Data);
        }
    }

    private static DataBlob AllocateBlob(byte[] data)
    {
        var pointer = LocalAlloc(LmemZeroInitialize, (UIntPtr)data.Length);
        if (pointer == IntPtr.Zero)
            throw new CryptographicException("LocalAlloc failed while preparing DPAPI data.");
        Marshal.Copy(data, 0, pointer, data.Length);
        return new DataBlob { Size = data.Length, Data = pointer };
    }

    private static byte[] CopyOut(DataBlob blob)
    {
        var result = new byte[blob.Size];
        Marshal.Copy(blob.Data, result, 0, blob.Size);
        return result;
    }
}
