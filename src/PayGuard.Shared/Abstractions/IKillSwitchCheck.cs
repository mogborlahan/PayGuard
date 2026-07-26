namespace PayGuard.Shared.Abstractions;

/// <summary>
/// Checks whether global kill switches are active.
/// Follows the same abstraction pattern as <see cref="IKycStatusCheck"/>
/// to decouple domain modules (Escrow, Payments, Identity) from the
/// Admin configuration system.
///
/// Kill switches are Tier 3 (Critical) config keys that a single SuperAdmin
/// can toggle with mandatory reason and immediate broadcast (§13.6).
/// </summary>
public interface IKillSwitchCheck
{
    /// <summary>
    /// Returns true if new escrow/transaction creation is halted globally.
    /// </summary>
    Task<bool> IsNewEscrowsHaltedAsync(CancellationToken ct = default);

    /// <summary>
    /// Returns true if ALL outgoing payouts and settlements are halted.
    /// </summary>
    Task<bool> IsDisbursementsHaltedAsync(CancellationToken ct = default);

    /// <summary>
    /// Returns true if new user registration is blocked.
    /// </summary>
    Task<bool> IsNewRegistrationsHaltedAsync(CancellationToken ct = default);
}
