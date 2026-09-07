namespace PayGuard.Shared.Abstractions;

/// <summary>
/// Outcome of placing a hold on a payment method (manual-capture hold).
/// A successful hold means the funds are reserved with the processor but NOT yet
/// captured; they will be split/refunded/released later via a separate instruction.
/// </summary>
public record HoldResult(
    bool Success,
    string? ErrorMessage,
    string? HoldId,
    string? ProviderReference,
    long AmountMinor,
    string Currency);

/// <summary>
/// Outcome of splitting a held payment between two parties (buyer refund + seller payout).
/// This is the fund movement that executes a variable-percentage split ruling.
/// </summary>
public record CaptureSplitResult(
    bool Success,
    string? ErrorMessage,
    string? ProviderReference,
    long BuyerRefundMinor,
    long SellerPayoutMinor,
    string Currency);

/// <summary>
/// Outcome of refunding a previously held payment in full (buyer-favourable rulings).
/// </summary>
public record RefundHoldResult(
    bool Success,
    string? ErrorMessage,
    string? ProviderReference,
    long AmountMinor,
    string Currency);

/// <summary>
/// Outcome of releasing a held payment in full to the seller (seller-favourable rulings /
/// no-dispute timeout). Also used for releasing an unused bond hold back to the party.
/// </summary>
public record ReleaseHoldResult(
    bool Success,
    string? ErrorMessage,
    string? ProviderReference,
    long AmountMinor,
    string Currency);

/// <summary>
/// Outcome of capturing an (already placed) bond hold for slashing. Splits the bond
/// between the platform treasury and the counterparty.
/// </summary>
public record CaptureBondResult(
    bool Success,
    string? ErrorMessage,
    string? ProviderReference,
    long TreasuryAmountMinor,
    long CounterpartyAmountMinor,
    string Currency);

    /// <summary>
    /// Optional capability interface: not every provider supports escrow/ledger holds.
    /// Adapters that DO (e.g. a bank ledger service supporting escrow holds, or a Stripe
    /// Connect manual-capture reference implementation) implement this in addition to
    /// <see cref="IPaymentProviderAdapter"/>. Consumers check capability with
    /// <c>adapter is IHoldCapablePaymentProviderAdapter</c> before calling any hold op, so
    /// existing non-hold adapters (Paystack, Flutterwave, ...) are unaffected.
    ///
    /// This is the fund-movement contract behind the non-custodial model: the platform's own
    /// account never holds transaction funds. Funds rest in a segregated/connected escrow
    /// (a bank-ledger escrow or a processor hold), and the platform only emits release /
    /// refund / split instructions against that escrow.
    ///
    /// Money is always in integer minor units (the codebase convention is kobo; a Stripe
    /// reference impl would treat them as cents) — never decimal currency.
    /// Every state-changing call takes an explicit <c>idempotencyKey</c> so the provider
    /// deduplicates retries and we can never double-capture/double-refund.
    /// </summary>
    public interface IHoldCapablePaymentProviderAdapter : IPaymentProviderAdapter
    {
        /// <summary>
        /// Places an escrow hold on the buyer's account for <paramref name="amountMinor"/>.
        /// The platform does NOT receive the funds — they are reserved with the bank-ledger /
        /// processor in an escrow. Call this at deal-funding time (and for bond holds).
        /// </summary>
        Task<HoldResult> PlaceHoldAsync(
            string sourceAccountToken,
            long amountMinor,
            string currency,
            string idempotencyKey);

        /// <summary>
        /// Splits a held escrow: credits <paramref name="buyerRefundMinor"/> back to the buyer
        /// and pays <paramref name="sellerPayoutMinor"/> to the seller. Buyer + seller must
        /// equal the held amount. This executes a variable-percentage split ruling.
        /// </summary>
        Task<CaptureSplitResult> CaptureSplitAsync(
            string holdId,
            string sellerAccountToken,
            long buyerRefundMinor,
            long sellerPayoutMinor,
            string idempotencyKey);

        /// <summary>
        /// Refunds an entire held escrow back to the buyer (buyer-favourable full ruling).
        /// </summary>
        Task<RefundHoldResult> RefundHoldAsync(
            string holdId,
            long amountMinor,
            string idempotencyKey);

        /// <summary>
        /// Releases an entire held escrow to the seller (seller-favourable full ruling or
        /// no-dispute timeout auto-release). Also releases a bond hold back to its owner.
        /// </summary>
        Task<ReleaseHoldResult> ReleaseHoldAsync(
            string holdId,
            string sellerAccountToken,
            long amountMinor,
            string idempotencyKey);

        /// <summary>
        /// Places a separate bond hold on a party's account. The bond is a small amount
        /// computed from the dispute/bond formula, reserved at dispute-open time and either
        /// released back or slashed after the appeal window closes.
        /// </summary>
        Task<HoldResult> PlaceBondHoldAsync(
            string sourceAccountToken,
            long bondAmountMinor,
            string currency,
            string idempotencyKey);

    /// <summary>
    /// Captures an already-placed bond hold for slashing: routes <paramref name="treasuryAmountMinor"/>
    /// to the platform treasury and <paramref name="counterpartyAmountMinor"/> to the counterparty.
    /// </summary>
    Task<CaptureBondResult> CaptureBondAsync(
        string bondHoldId,
        string counterpartyAccountToken,
        long treasuryAmountMinor,
        long counterpartyAmountMinor,
        string idempotencyKey);

    /// <summary>
    /// Releases an unused bond hold back to the party that posted it (dispute resolved in
    /// their favour / no longer frivolous).
    /// </summary>
    Task<ReleaseHoldResult> ReleaseBondHoldAsync(
        string bondHoldId,
        long bondAmountMinor,
        string idempotencyKey);
}
