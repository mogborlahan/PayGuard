namespace PayGuard.Shared.Abstractions;

/// <summary>
/// Computes the bond amount a disputant must post at dispute-open time (spec §14).
/// Pure calculation — no DB or provider dependencies; easy to unit-test.
/// </summary>
public interface IBondCalculator
{
    /// <summary>
    /// Calculates the bond amount in minor units (kobo/cents) for a dispute.
    /// </summary>
    /// <param name="dealAmountMinor">Escrow deal amount in minor units.</param>
    /// <param name="reputationScore">Disputant's current reputation score (0–500).</param>
    /// <param name="completedDeals">Lifetime completed deals for the disputant.</param>
    /// <param name="disputesRaisedLast30Days">Disputes raised by this user in the last 30 days.</param>
    /// <returns>Bond amount in minor units, already clamped to min/max bounds.</returns>
    long CalculateBondAmount(
        long dealAmountMinor,
        int reputationScore,
        int completedDeals,
        int disputesRaisedLast30Days);
}
