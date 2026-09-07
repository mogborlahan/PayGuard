using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PayGuard.Escrow.Domain;

namespace PayGuard.Escrow.Infrastructure;

/// <summary>
/// Computes and enqueues the bond settlement for a resolved dispute (spec §9.1). A small bond
/// hold is placed on the disputant at dispute-open; after the appeal window closes (final ruling)
/// the bond is either:
///   - CAPTURED (slashed) when the disputant's ruling was frivolous — disputant's basis points
///     at or below the threshold — routing ~30% to the platform treasury and the remainder to the
///     innocent counterparty; or
///   - RELEASED back to the disputant when the ruling favoured them (disputant bps above threshold).
///
/// This service does NOT move money directly — it only writes the outbox row (§9). The background
/// executor performs the actual capture/release against the hold-capable provider and writes the
/// append-only ledger entries. Both outcomes are idempotency-keyed per dispute so a re-settlement
/// can never double-capture or double-release.
/// </summary>
public class BondSettlementService
{
    private readonly EscrowDbContext _db;
    private readonly ILogger<BondSettlementService> _logger;

    /// <summary>Disputant basis points at or below this counts as a frivolous (losing) dispute.</summary>
    private const int FrivolousThresholdBps = 2000;

    /// <summary>Share of a slashed bond captured to the platform treasury (remainder → counterparty).</summary>
    private const decimal SlashToTreasuryPct = 0.30m;

    public BondSettlementService(
        EscrowDbContext db,
        ILogger<BondSettlementService> logger)
    {
        _db = db;
        _logger = logger;
    }

    /// <summary>
    /// Enqueues the bond settlement for a resolved/finalised dispute, locating the placed bond
    /// hold from the outbox (the <see cref="PaymentOpType.BondHold"/> op recorded at dispute-open).
    /// This is the automated path used by the appeal-window finaliser and the senior-tier ruling
    /// executor — no admin-supplied hold id required (spec §9.1).
    /// </summary>
    /// <param name="disputeId">The resolved/finalised dispute the bond belongs to.</param>
    /// <param name="transactionId">The escrow transaction the dispute was opened on.</param>
    /// <param name="openedByUserId">The user who opened the dispute (the disputant).</param>
    /// <param name="executedBuyerBps">Executed-ruling buyer basis points (0..10000).</param>
    /// <param name="executedSellerBps">Executed-ruling seller basis points (0..10000).</param>
    /// <param name="releaseBond">
    /// When true the bond is always released back to the disputant regardless of bps — used for
    /// dismissals or rulings recorded without basis points (disputant not adjudicated frivolous).
    /// </param>
    public async Task EnqueueBondSettlementAsync(
        Guid disputeId,
        Guid transactionId,
        Guid openedByUserId,
        int executedBuyerBps,
        int executedSellerBps,
        bool releaseBond = false)
    {
        var bond = await FindConfirmedBondHoldAsync(disputeId);
        if (bond is null)
        {
            _logger.LogInformation(
                "Bond settlement for dispute {DisputeId} skipped — no confirmed bond hold op recorded at dispute-open.",
                disputeId);
            return;
        }

        if (releaseBond)
        {
            await EnqueueBondReleaseCoreAsync(disputeId, transactionId, bond.Value.BondHoldId, bond.Value.AmountMinor);
            await _db.SaveChangesAsync();
            _logger.LogInformation(
                "Bond {Bond} released back for dispute {DisputeId} (no-bps/dismissed outcome).",
                bond.Value.BondHoldId, disputeId);
            return;
        }

        await EnqueueBondSettlementAsync(
            disputeId, transactionId, openedByUserId,
            executedBuyerBps, executedSellerBps,
            bond.Value.BondHoldId, bond.Value.AmountMinor);
    }

    /// <summary>
    /// Enqueues the bond settlement outbox operation for a resolved dispute.
    /// </summary>
    /// <param name="disputeId">The resolved dispute the bond belongs to.</param>
    /// <param name="transactionId">The escrow transaction the dispute was opened on.</param>
    /// <param name="openedByUserId">The user who opened the dispute (the disputant).</param>
    /// <param name="executedBuyerBps">Executed-ruling buyer basis points (0..10000).</param>
    /// <param name="executedSellerBps">Executed-ruling seller basis points (0..10000).</param>
    /// <param name="bondHoldId">Provider hold id of the placed bond.</param>
    /// <param name="bondAmountMinor">Bond amount in minor units (held).</param>
    public async Task EnqueueBondSettlementAsync(
        Guid disputeId,
        Guid transactionId,
        Guid openedByUserId,
        int executedBuyerBps,
        int executedSellerBps,
        string bondHoldId,
        long bondAmountMinor)
    {
        if (string.IsNullOrWhiteSpace(bondHoldId) || bondAmountMinor <= 0)
        {
            _logger.LogInformation(
                "Bond settlement for dispute {DisputeId} skipped — no bond hold to settle.", disputeId);
            return;
        }

        // Idempotency: a settlement may be triggered more than once (admin retry, reconciliation),
        // but only one outbox row per dispute may exist. A re-run is a no-op.
        var existing = await _db.PendingPaymentOperations
            .AnyAsync(o => o.DisputeId == disputeId && o.IdempotencyKey == $"bond-settle-{disputeId:N}");
        if (existing)
        {
            _logger.LogInformation("Bond settlement for dispute {DisputeId} already enqueued — skipping.", disputeId);
            return;
        }

        var transaction = await _db.Transactions.FindAsync(transactionId);
        if (transaction is null)
            throw new KeyNotFoundException($"Transaction {transactionId} not found");

        var disputantIsBuyer = openedByUserId == transaction.BuyerId;
        var disputantBps = disputantIsBuyer ? executedBuyerBps : executedSellerBps;
        var counterpartyAccountToken = (disputantIsBuyer ? transaction.SellerAccountToken : transaction.BuyerAccountToken)
            ?? string.Empty;

        var idempotencyKey = $"bond-settle-{disputeId:N}";

        if (disputantBps <= FrivolousThresholdBps)
        {
            var treasuryAmt = (long)(bondAmountMinor * SlashToTreasuryPct);
            var counterpartyAmt = bondAmountMinor - treasuryAmt;

            _db.PendingPaymentOperations.Add(new PendingPaymentOperation(
                transactionId, PaymentOpType.BondCapture,
                JsonSerializer.Serialize(new
                {
                    bondHoldId,
                    counterpartyAccountToken,
                    treasuryAmountMinor = treasuryAmt,
                    counterpartyAmountMinor = counterpartyAmt
                }),
                idempotencyKey, disputeId));

            _logger.LogWarning(
                "Frivolous dispute settlement for {DisputeId}: slashing bond {Bond} " +
                "(treasury {Treasury}k / counterparty {Counterparty}k)",
                disputeId, bondHoldId, treasuryAmt, counterpartyAmt);
        }
        else
        {
            await EnqueueBondReleaseCoreAsync(disputeId, transactionId, bondHoldId, bondAmountMinor);

            _logger.LogInformation(
                "Bond {Bond} released back for dispute {DisputeId} (disputant favoured: {DisputantBps} bps).",
                bondHoldId, disputeId, disputantBps);
        }

        await _db.SaveChangesAsync();
    }

    /// <summary>
    /// Enqueues the BondRelease outbox operation for a bond that must go back to its owner
    /// (disputant favoured / dismissal / no-bps ruling). Idempotency-keyed per dispute.
    /// </summary>
    private async Task EnqueueBondReleaseCoreAsync(
        Guid disputeId,
        Guid transactionId,
        string bondHoldId,
        long bondAmountMinor)
    {
        _db.PendingPaymentOperations.Add(new PendingPaymentOperation(
            transactionId, PaymentOpType.BondRelease,
            JsonSerializer.Serialize(new
            {
                bondHoldId,
                amountMinor = bondAmountMinor
            }),
            $"bond-settle-{disputeId:N}", disputeId));
    }

    /// <summary>
    /// Finds the confirmed bond-hold outbox op recorded at dispute-open (spec §9). Only a
    /// Confirmed op carries a provider hold id that can be captured/released; a still-pending
    /// or permanently-failed hold cannot be settled yet.
    /// </summary>
    private async Task<(string BondHoldId, long AmountMinor)?> FindConfirmedBondHoldAsync(Guid disputeId)
    {
        var bondOp = await _db.PendingPaymentOperations
            .Where(o => o.DisputeId == disputeId && o.OpType == PaymentOpType.BondHold)
            .OrderByDescending(o => o.CreatedAt)
            .FirstOrDefaultAsync();

        if (bondOp is null)
            return null;
        if (bondOp.Status != PaymentOpStatus.Confirmed || string.IsNullOrWhiteSpace(bondOp.ProviderReference))
        {
            _logger.LogInformation(
                "Bond settlement for dispute {DisputeId} deferred — bond hold op {OpId} is {Status}, not yet confirmed.",
                disputeId, bondOp.Id, bondOp.Status);
            return null;
        }

        long amountMinor;
        try
        {
            using var payload = JsonDocument.Parse(bondOp.PayloadJson);
            amountMinor = payload.RootElement.GetProperty("amountMinor").GetInt64();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Bond settlement for dispute {DisputeId} skipped — could not read bond amount from op {OpId}.",
                disputeId, bondOp.Id);
            return null;
        }

        return (bondOp.ProviderReference, amountMinor);
    }
}
