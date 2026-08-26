using System.Security.Cryptography;
using System.Text;

namespace PayGuard.Escrow.Services;

/// <summary>
/// Generates 12-digit delivery codes, splits them into seller (first 6) and buyer (last 6) halves,
/// and stores the full code as a SHA-256 hash for secure verification.
/// The code is split so each party only sees their half: the first 6 digits are announced on the
/// seller's handoff call (the seller enters them in the app to confirm dispatch), and the last 6
/// digits are announced on the rider-arrival call (the buyer enters them in the app to confirm
/// delivery). Both halves are relayed to the rider/bus operator by voice.
/// </summary>
public class PinSplitService
{
    /// <summary>
    /// Generates a 12-digit numeric code and splits it into two 6-digit halves.
    /// The full code is NOT stored in plaintext — only the SHA-256 hash.
    /// Returns the seller PIN (first 6 digits) and buyer PIN (last 6 digits).
    /// </summary>
    public PinSplitResult GenerateCode()
    {
        // Generate 12 cryptographically random digits
        var bytes = new byte[8];
        RandomNumberGenerator.Fill(bytes);
        var val = BitConverter.ToUInt64(bytes, 0) % 1_000_000_000_000UL; // 0-999,999,999,999
        var fullCode = val.ToString("D12");

        var sellerPin = fullCode[..6];  // First 6 digits — announced to seller's handoff call
        var buyerPin = fullCode[6..];   // Last 6 digits — announced to rider on arrival

        var hash = HashCode(fullCode);

        return new PinSplitResult(sellerPin, buyerPin, hash);
    }

    /// <summary>
    /// Verifies a full 12-digit code against its stored hash.
    /// </summary>
    public bool VerifyFullCode(string fullCode, string fullCodeHash)
    {
        if (string.IsNullOrEmpty(fullCode) || fullCode.Length != 12 || string.IsNullOrEmpty(fullCodeHash))
            return false;
        var computed = HashCode(fullCode);
        return string.Equals(computed, fullCodeHash, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Reconstructs a candidate full code from a known half and brute-forces the other half
    /// against the stored hash. O(1,000,000) — fast enough for server-side verification.
    /// </summary>
    public bool VerifyPinHalf(string enteredPin, string fullCodeHash, bool isSellerLeg)
    {
        if (string.IsNullOrEmpty(enteredPin) || enteredPin.Length != 6 || string.IsNullOrEmpty(fullCodeHash))
            return false;

        // Brute-force the unknown 6-digit half (000000-999999)
        for (int i = 0; i < 1_000_000; i++)
        {
            var unknownHalf = i.ToString("D6");
            var candidate = isSellerLeg
                ? enteredPin + unknownHalf   // seller has first 6, brute-force last 6
                : unknownHalf + enteredPin;  // buyer has last 6, brute-force first 6

            if (string.Equals(HashCode(candidate), fullCodeHash, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Computes the SHA-256 hash of the full 12-digit code.
    /// </summary>
    public static string HashCode(string fullCode)
    {
        var bytes = Encoding.UTF8.GetBytes(fullCode);
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}

/// <summary>
/// Result of PIN code generation — contains the split halves and the full code hash.
/// </summary>
public record PinSplitResult(string SellerPin, string BuyerPin, string FullCodeHash);
