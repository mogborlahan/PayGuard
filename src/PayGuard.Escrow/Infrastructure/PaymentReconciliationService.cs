using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PayGuard.Escrow.Domain;

namespace PayGuard.Escrow.Infrastructure;

/// <summary>
/// Reconciles the internal append-only ledger against the payment processor (spec §10,
/// replacing the on-chain event watcher). The provider pushes confirmations (webhooks) which we
/// reconcile against our own operations and ledger entries; a periodic sweep catches anything a
/// dropped webhook missed.
///
/// Rules (spec §15):
///   - Amount mismatches are NEVER auto-corrected — they are flagged as a
///     <see cref="LedgerReconciliationAnomaly"/> and left for a human to resolve.
///   - An unknown provider reference is flagged, not silently ignored.
///   - The outbox ledger is idempotency-keyed (A4), so a duplicate webhook for an already
///     recorded operation is a benign no-op — but a provider reference that we did not originate
///     (possible double-capture) is flagged.
/// </summary>
public class PaymentReconciliationService
{
    private readonly EscrowDbContext _db;
    private readonly ILogger<PaymentReconciliationService> _logger;

    public PaymentReconciliationService(
        EscrowDbContext db,
        ILogger<PaymentReconciliationService> logger)
    {
        _db = db;
        _logger = logger;
    }

    /// <summary>
    /// Matches a provider confirmation against the internal ledger by provider reference.
    /// </summary>
    /// <param name="providerRef">The provider's reference for the operation (e.g. a ledger entry ref).</param>
    /// <param name="eventType">The provider event type, e.g. "transfer.success" or "charge.captured".</param>
    /// <param name="providerAmountMinor">The amount the provider reports, in minor units.</param>
    public async Task HandleProviderConfirmationAsync(
        string providerRef,
        string eventType,
        long providerAmountMinor)
    {
        if (string.IsNullOrWhiteSpace(providerRef))
            return;

        // A confirmation must correspond to an append-only ledger entry we recorded.
        var matchingEntry = await _db.LedgerEntries
            .Where(l => l.ExternalReference == providerRef)
            .OrderByDescending(l => l.CreatedAt)
            .FirstOrDefaultAsync();

        if (matchingEntry is null)
        {
            await LogAnomalyAsync(null, null, "UNKNOWN_PROVIDER_REFERENCE", new
            {
                providerRef,
                eventType
            });
            return;
        }

        // Compare magnitudes — ledger holds signed kobo; the provider reports an unsigned amount.
        if (Math.Abs(matchingEntry.AmountKobo) != providerAmountMinor)
        {
            await LogAnomalyAsync(matchingEntry.TransactionId, null, "AMOUNT_MISMATCH", new
            {
                ledgerAmountMinor = matchingEntry.AmountKobo,
                providerAmountMinor,
                providerRef,
                eventType
            });
            _logger.LogCritical(
                "AMOUNT MISMATCH for ledger entry {Id}: internal={Ledger} vs provider={Provider} (ref {Ref})",
                matchingEntry.Id, matchingEntry.AmountKobo, providerAmountMinor, providerRef);
            return; // do NOT silently correct — flagged for human review
        }

        // Any ledger entry we originated already has its own idempotency key, so a re-confirmation
        // for the same reference is a benign duplicate (webhook replays are expected).
        _logger.LogInformation(
            "Provider confirmation matched ledger entry {EntryId} (ref {Ref}, {Amount}k, {Event})",
            matchingEntry.Id, providerRef, matchingEntry.AmountKobo, eventType);
    }

    /// <summary>Validates that a fresh capture instruction never reuses an already-settled provider reference.</summary>
    public async Task<bool> IsProviderCaptureReusedAsync(string providerRef)
    {
        if (string.IsNullOrWhiteSpace(providerRef))
            return false;

        return await _db.LedgerEntries.AnyAsync(l =>
            l.ExternalReference == providerRef
            && (l.EntryType == LedgerEntryType.CaptureSplit
                || l.EntryType == LedgerEntryType.BondCapture
                || l.EntryType == LedgerEntryType.Release
                || l.EntryType == LedgerEntryType.TimeoutRelease));
    }

    private async Task LogAnomalyAsync(Guid? transactionId, Guid? disputeId, string anomalyType, object details)
    {
        _db.LedgerReconciliationAnomalies.Add(new LedgerReconciliationAnomaly(
            anomalyType,
            JsonSerializer.Serialize(details),
            transactionId,
            disputeId));
        await _db.SaveChangesAsync();
        _logger.LogWarning("Ledger reconciliation anomaly [{Type}]: {Details}",
            anomalyType, JsonSerializer.Serialize(details));
    }
}
