namespace PayGuard.Shared.DTOs;

/// <summary>
/// Result of resolving a public buyer ID (§2.1, §8).
/// Returns the buyer's verified identity info from NIN-verified records,
/// not user-entered data.
/// </summary>
public record BuyerResolveResult(
    Guid UserId,
    string FirstName,
    string LastName,
    string TrustScoreBand,
    decimal TrustScore);
