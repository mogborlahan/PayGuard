namespace PayGuard.Shared.DTOs;

/// <summary>
/// Result of resolving a public buyer ID (§2.1, §3.3, §8).
/// Returns the buyer's verified identity info from NIN-verified records,
/// not user-entered data. The public-facing reference is now the user's
/// self-chosen Username (§3.3) rather than the escrow-provider identity.
/// </summary>
public record BuyerResolveResult(
    Guid UserId,
    string FirstName,
    string LastName,
    string Username,
    string TrustScoreBand,
    decimal TrustScore);
