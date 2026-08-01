using System.Security.Cryptography;

namespace PayGuard.Shared.Infrastructure;

/// <summary>
/// Generates and validates Escrow IDs — unified public identifiers for both
/// buyer and seller roles on the platform.
/// Format: 8 random chars + 1 checksum char, displayed as XXXX-XXXX-C.
/// Auto-generated after KYC verification completes.
/// Uses a restricted alphabet excluding visually ambiguous characters (0/O, 1/I/l).
/// </summary>
public static class EscrowIdGenerator
{
    /// <summary>
    /// Safe alphabet: 30 chars excluding 0/O, 1/I/l to prevent visual ambiguity.
    /// </summary>
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    private const int IdLength = 8;
    private const int TotalLength = 9; // 8 + 1 checksum

    /// <summary>
    /// Generates a new random Escrow ID with checksum.
    /// Format: XXXXXXXXX (9 chars — 8 random + 1 checksum).
    /// Display as: XXXX-XXXX-C
    /// </summary>
    public static string Generate()
    {
        var chars = new char[TotalLength];

        // Generate 8 random characters — GetInt32 applies rejection sampling
        // internally, eliminating the modulo bias of the previous byte-fill approach.
        for (int i = 0; i < IdLength; i++)
        {
            chars[i] = Alphabet[RandomNumberGenerator.GetInt32(0, Alphabet.Length)];
        }

        // Compute checksum from the 8 characters
        chars[TotalLength - 1] = ComputeChecksumChar(new string(chars, 0, IdLength));

        return new string(chars);
    }

    /// <summary>
    /// Computes a weighted-sum checksum character from the given string.
    /// Uses prime-weighted positions to catch transposition errors.
    /// </summary>
    public static char ComputeChecksumChar(string input)
    {
        int sum = 0;
        int[] weights = [3, 5, 7, 11, 13, 17, 19, 23];
        for (int i = 0; i < input.Length && i < weights.Length; i++)
        {
            int idx = Alphabet.IndexOf(input[i]);
            if (idx >= 0)
                sum += (idx + 1) * weights[i];
            else
                sum += (int)input[i] * weights[i];
        }

        return Alphabet[sum % Alphabet.Length];
    }

    /// <summary>
    /// Validates an Escrow ID's format and checksum.
    /// </summary>
    public static bool Validate(string? escrowId)
    {
        if (string.IsNullOrEmpty(escrowId) || escrowId.Length != TotalLength)
            return false;

        // Strip any group separators if accidentally included
        var clean = escrowId.Replace("-", "").Trim();
        if (clean.Length != TotalLength)
            return false;

        // Verify all characters are from the alphabet
        for (int i = 0; i < TotalLength - 1; i++)
        {
            if (!Alphabet.Contains(clean[i]))
                return false;
        }

        // Verify checksum
        var body = clean[..^1];
        var expectedChecksum = ComputeChecksumChar(body);
        return clean[^1] == expectedChecksum;
    }

    /// <summary>
    /// Formats an Escrow ID for display: XXXX-XXXX-C
    /// </summary>
    public static string FormatForDisplay(string raw)
    {
        var clean = raw.Replace("-", "").Trim();
        if (clean.Length != TotalLength)
            return raw;

        return $"{clean[..4]}-{clean.Substring(4, 4)}-{clean[^1]}";
    }
}
