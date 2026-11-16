using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;

namespace PayGuard.Shared.Infrastructure;

/// <summary>
/// Produces deterministic HMAC-SHA256 hashes of National Identification Numbers.
/// The HMAC key is read from the <c>NIN_HMAC_SECRET</c> environment variable so
/// the same NIN always maps to the same lookup value without storing the NIN
/// itself or a fast, offline-enumerable plain hash.
/// </summary>
public sealed class NinHashingService
{
    public const string ConfigKey = "NIN_HMAC_SECRET";
    private const int MinimumSecretLength = 32;

    private readonly byte[]? _key;

    public NinHashingService(IConfiguration configuration)
    {
        var secret = configuration[ConfigKey];
        if (!string.IsNullOrWhiteSpace(secret) && secret.Length >= MinimumSecretLength)
            _key = Encoding.UTF8.GetBytes(secret);
    }

    /// <summary>Whether <c>NIN_HMAC_SECRET</c> is configured with a usable key.</summary>
    public bool IsConfigured => _key is not null;

    /// <summary>
    /// Normalize a NIN (trim whitespace and remove formatting) and return its
    /// uppercase hex HMAC-SHA256 hash.
    /// </summary>
    public string Hash(string nin)
    {
        if (_key is null)
        {
            throw new InvalidOperationException(
                $"{ConfigKey} must be set to at least {MinimumSecretLength} characters before NINs can be hashed.");
        }

        var normalized = Normalize(nin);
        var hash = HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(normalized));
        return Convert.ToHexString(hash);
    }

    /// <summary>
    /// Canonical NIN form: trimmed and containing exactly 11 digits, so
    /// formatting differences (spaces, dashes, dots) cannot produce different
    /// hashes while letters and other symbols are rejected.
    /// </summary>
    public static string Normalize(string nin)
    {
        ArgumentNullException.ThrowIfNull(nin);

        var trimmed = nin.Trim();
        var digits = new char[trimmed.Length];
        var count = 0;

        foreach (var c in trimmed)
        {
            if (char.IsAsciiDigit(c))
            {
                digits[count++] = c;
            }
            else if (!char.IsWhiteSpace(c) && c is not '-' and not '.')
            {
                throw new ArgumentException("NIN may contain only digits, spaces, dashes, and dots.", nameof(nin));
            }
        }

        if (count != 11)
            throw new ArgumentException("NIN must normalize to exactly 11 digits.", nameof(nin));

        return new string(digits, 0, count);
    }
}
