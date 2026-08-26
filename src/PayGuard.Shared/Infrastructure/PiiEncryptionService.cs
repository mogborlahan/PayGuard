using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;

namespace PayGuard.Shared.Infrastructure;

/// <summary>
/// Encrypts and decrypts PII fields (NIN, BVN, bank account numbers) at rest
/// using AES-256-GCM. The encryption key is read from the environment variable
/// <c>PiiEncryption__Key</c> (a 32-byte / 64-hex-character key).
///
/// Format of ciphertext stored in DB: base64(iv + tag + plaintext)
///   - 12-byte IV (nonce)
///   - 16-byte GCM authentication tag
///   - variable-length encrypted plaintext
///
/// In Development mode (key not set), encryption is disabled and plaintext is
/// returned as-is so local testing continues to work. NEVER deploy to Production
/// without setting the key.
/// </summary>
public sealed class PiiEncryptionService
{
    private readonly byte[]? _key;
    private readonly bool _enabled;

    public PiiEncryptionService(IConfiguration configuration)
    {
        var hexKey = configuration["PiiEncryption__Key"];
        if (!string.IsNullOrEmpty(hexKey) && hexKey.Length == 64)
        {
            _key = Convert.FromHexString(hexKey);
            _enabled = true;
        }
        else
        {
            _enabled = false;
        }
    }

    /// <summary>
    /// Whether encryption is active. When false, Encrypt/Decrypt are pass-through
    /// (plaintext stored and returned as-is).
    /// </summary>
    public bool IsEnabled => _enabled;

    /// <summary>
    /// Encrypt a plaintext PII string. Returns the original value unchanged
    /// if encryption is not configured.
    /// </summary>
    public string Encrypt(string plaintext)
    {
        if (!_enabled || string.IsNullOrEmpty(plaintext))
            return plaintext;

        var plainBytes = Encoding.UTF8.GetBytes(plaintext);
        var iv = new byte[12]; // 96-bit nonce for GCM
        RandomNumberGenerator.Fill(iv);

        var cipherBytes = new byte[plainBytes.Length];
        var tag = new byte[16]; // 128-bit auth tag

        using var aes = new AesGcm(_key!, 16);
        aes.Encrypt(iv, plainBytes, cipherBytes, tag);

        // Pack: iv(12) + tag(16) + cipher(N)
        var result = new byte[12 + 16 + cipherBytes.Length];
        Buffer.BlockCopy(iv, 0, result, 0, 12);
        Buffer.BlockCopy(tag, 0, result, 12, 16);
        Buffer.BlockCopy(cipherBytes, 0, result, 28, cipherBytes.Length);

        return Convert.ToBase64String(result);
    }

    /// <summary>
    /// Decrypt a PII string that was encrypted by <see cref="Encrypt"/>.
    /// If the value does not appear to be encrypted (not base64 or wrong length),
    /// it is returned as-is (handles migration from plaintext).
    /// </summary>
    public string Decrypt(string ciphertext)
    {
        if (!_enabled || string.IsNullOrEmpty(ciphertext))
            return ciphertext;

        try
        {
            var bytes = Convert.FromBase64String(ciphertext);
            // Minimum: 12 (iv) + 16 (tag) + 0 (empty plaintext) = 28 bytes
            if (bytes.Length < 28)
                return ciphertext; // Not our format — return as-is

            var iv = new byte[12];
            var tag = new byte[16];
            var cipherLength = bytes.Length - 28;
            var cipherBytes = new byte[cipherLength];
            var plainBytes = new byte[cipherLength];

            Buffer.BlockCopy(bytes, 0, iv, 0, 12);
            Buffer.BlockCopy(bytes, 12, tag, 0, 16);
            Buffer.BlockCopy(bytes, 28, cipherBytes, 0, cipherLength);

            using var aes = new AesGcm(_key!, 16);
            aes.Decrypt(iv, cipherBytes, tag, plainBytes);

            return Encoding.UTF8.GetString(plainBytes);
        }
        catch (FormatException)
        {
            // Not valid base64 — likely plaintext from before encryption was enabled
            return ciphertext;
        }
        catch (CryptographicException)
        {
            // Decryption failed — wrong key or corrupted data. Return as-is to avoid
            // breaking reads during key rotation or migration. Log externally.
            return ciphertext;
        }
    }

    /// <summary>
    /// Mask a PII value for display (show only last 4 characters).
    /// Used in admin/audit endpoints where the full value should not be shown.
    /// </summary>
    public static string Mask(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= 4)
            return "****";
        return new string('*', value.Length - 4) + value[^4..];
    }

    /// <summary>
    /// Returns true if the value appears to be encrypted (base64, >= 28 bytes decoded).
    /// Useful for migration checks.
    /// </summary>
    public static bool IsEncrypted(string value)
    {
        if (string.IsNullOrEmpty(value)) return false;
        try
        {
            var bytes = Convert.FromBase64String(value);
            return bytes.Length >= 28;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
