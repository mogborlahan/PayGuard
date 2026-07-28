using Microsoft.AspNetCore.Identity;
using PayGuard.Shared.Enums;

namespace PayGuard.Identity.Domain;

public class ApplicationUser : IdentityUser<Guid>
{
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string? Username { get; set; }
    public string? DeviceId { get; set; }
    public KYCStatus KYCStatus { get; set; } = KYCStatus.NotSubmitted;
    public decimal TrustScore { get; set; } = 0;

    /// <summary>
    /// Buyer-specific trust score (0-40 max). Based on:
    ///   - NIN + liveness check: 20%
    ///   - Phone + email verification: 5%
    ///   - BVN + bank account: 15%
    /// </summary>
    public decimal BuyerTrustScore { get; set; } = 0;

    /// <summary>
    /// Whether the seller's KYB (Know Your Business) documents have been verified.
    /// Contributes 60 points to the seller trust score.
    /// </summary>
    public bool KybVerified { get; set; }
    public bool EmailVerified { get; set; }
    public bool PhoneVerified { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginAt { get; set; }
    public UserType UserType { get; set; } = UserType.App;

    // ── Escrow IDs ─────────────────────────────────────────────────
    /// <summary>
    /// Seller's permanent escrow ID. Generated after KYC verification.
    /// Never changes — linked to all seller's current and historical transactions.
    /// </summary>
    public string? EscrowId { get; set; }

    /// <summary>
    /// Buyer's escrow ID. Can be rotated if there's been misappropriation by sellers.
    /// Previous transactions retain the old escrowID (immutable audit trail).
    /// </summary>
    public string? BuyerEscrowId { get; set; }

    // ── KYC Component Verification Status ──────────────────────────
    /// <summary>
    /// Whether the user's NIN has been verified via Prembly.
    /// Contributes 20 points to the trust score.
    /// </summary>
    public bool NinVerified { get; set; }

    /// <summary>
    /// Prembly verification reference for NIN verification.
    /// </summary>
    public string? NinVerificationRef { get; set; }

    /// <summary>
    /// Whether the user's BVN has been verified via Prembly.
    /// Contributes 50 points to the trust score.
    /// </summary>
    public bool BvnVerified { get; set; }

    /// <summary>
    /// Prembly verification reference for BVN verification.
    /// </summary>
    public string? BvnVerificationRef { get; set; }

    /// <summary>
    /// Whether the user has passed face-match/liveness check via Prembly.
    /// Contributes 20 points to the trust score.
    /// </summary>
    public bool FaceMatched { get; set; }

    /// <summary>
    /// Prembly verification reference for face match.
    /// </summary>
    public string? FaceMatchRef { get; set; }

    /// <summary>
    /// Whether NIN verification used the combined NIN+Face endpoint (optimized).
    /// False means separate NIN and Face Match API calls were made.
    /// </summary>
    public bool NinVerifiedOptimized { get; set; }

    /// <summary>
    /// Whether BVN verification used the combined BVN+Face endpoint (optimized).
    /// False means separate BVN and Face Match API calls were made.
    /// </summary>
    public bool BvnVerifiedOptimized { get; set; }

    /// <summary>
    /// The NIN number entered during registration (stored for verification).
    /// </summary>
    public string? NinNumber { get; set; }

    /// <summary>
    /// When true, the user must change their password on next sign-in.
    /// Used for admin users created with a temporary password.
    /// </summary>
    public bool MustChangePassword { get; set; }

    // ── Payout Bank Account ────────────────────────────────────────
    /// <summary>Verified bank name for payouts.</summary>
    public string? BankName { get; set; }

    /// <summary>Verified bank account number for payouts.</summary>
    public string? BankAccountNumber { get; set; }

    /// <summary>Verified bank account name (as returned by the bank).</summary>
    public string? BankAccountName { get; set; }

    /// <summary>Bank verification reference from the BaaS provider.</summary>
    public string? BankVerificationRef { get; set; }
}
