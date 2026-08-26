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

    // Versioned acceptance captured before NIN verification begins.
    public string? AcceptedContractVersion { get; set; }
    public DateTime? ContractAcceptedAtUtc { get; set; }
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
    /// The NIN number entered during registration (stored encrypted at rest via PiiEncryptionService).
    /// </summary>
    public string? NinNumber { get; set; }

    /// <summary>
    /// SHA-256 hash of the plaintext NIN, used for duplicate-check lookups
    /// (since the encrypted NinNumber uses random IVs and cannot be compared directly).
    /// </summary>
    public string? NinHash { get; set; }

    /// <summary>
    /// When true, the user must change their password on next sign-in.
    /// Used for admin users created with a temporary password.
    /// </summary>
    public bool MustChangePassword { get; set; }

    // ── Payout Bank Account ────────────────────────────────────────
    /// <summary>Verified bank name for payouts.</summary>
    public string? BankName { get; set; }

    /// <summary>Verified bank account number for payouts (stored encrypted at rest via PiiEncryptionService).</summary>
    public string? BankAccountNumber { get; set; }

    /// <summary>SHA-256 hash of the plaintext bank account number for lookups.</summary>
    public string? BankAccountNumberHash { get; set; }

    /// <summary>Verified bank account name (as returned by the bank).</summary>
    public string? BankAccountName { get; set; }

    /// <summary>Bank verification reference from the BaaS provider.</summary>
    public string? BankVerificationRef { get; set; }

    // ── KYC Completion (single source of truth) ─────────────────────
    /// <summary>
    /// True when the core identity components are complete: BVN verified AND a payout
    /// bank account is supplied. This is THE definition of KYC completion used by the
    /// write path (<c>TryCompleteKycFromComponents</c>), the user-facing self-heal
    /// (<c>/auth/profile</c>, <c>/kyc/verification-status</c>), and the admin user view
    /// (<c>AdminController.MapUser</c>). NIN + face match boost trust scores but never
    /// block completion. Consolidating it here prevents the three call sites from
    /// silently drifting if the definition ever changes.
    /// </summary>
    public bool HasCompleteKycComponents =>
        BvnVerified && !string.IsNullOrWhiteSpace(BankAccountNumber);

    /// <summary>
    /// The EFFECTIVE KYC status derived from components: a user whose components are
    /// complete is Verified regardless of the stored status (which can lag on accounts
    /// completed before component-based completion). Never demotes — an admin-set
    /// Rejected stays Rejected until a component change or admin override.
    /// </summary>
    public KYCStatus EffectiveKycStatus =>
        HasCompleteKycComponents ? KYCStatus.Verified : KYCStatus;
}
