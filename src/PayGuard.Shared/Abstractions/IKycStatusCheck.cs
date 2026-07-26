namespace PayGuard.Shared.Abstractions;

/// <summary>
/// Lightweight abstraction for checking a user's identity verification status.
/// Used by EscrowService to enforce KYC before transaction creation (§2, §7).
/// Decouples the Escrow module from the Identity module's UserManager dependency.
/// </summary>
public interface IKycStatusCheck
{
    /// <summary>
    /// Returns true if the user has completed identity verification (KYCStatus.Verified).
    /// </summary>
    Task<bool> IsIdentityVerifiedAsync(Guid userId);

    /// <summary>
    /// Returns true if the user has a valid Escrow ID assigned.
    /// Escrow IDs are auto-generated after KYC verification completes.
    /// </summary>
    Task<bool> HasEscrowIdAsync(Guid userId);

    /// <summary>
    /// Returns true if the user has completed KYB (Know Your Business) verification.
    /// Sellers without KYB are subject to CBN Tier 3 individual volume limits.
    /// </summary>
    Task<bool> IsKybVerifiedAsync(Guid userId);
}
