using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PayGuard.Escrow.Domain;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Escrow.Infrastructure;

/// <summary>
/// Outbox executor (spec §9, replacing the old chain-transaction submitter). Polls
/// <see cref="PendingPaymentOperation"/> rows and executes them against a hold-capable
/// payment provider (bank-ledger escrow / processor hold). Retries with backoff up to
/// <see cref="MaxAttempts"/>, then flags the operation <see cref="PaymentOpStatus.Failed"/>
/// and records a <see cref="LedgerReconciliationAnomaly"/> for mandatory-justification
/// manual retry — never silently dropped (spec §15).
///
/// Non-custodial guarantee (spec §1): the executor only ever sends release/refund/split
/// instructions to the provider; funds never rest in the platform's own account. Every
/// provider call is idempotency-keyed so replays after a crash can never double-capture
/// or double-refund. A successful op also writes the corresponding append-only
/// <see cref="LedgerEntry"/> keyed by the same idempotency key.
/// </summary>
public class PaymentOperationExecutorService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<PaymentOperationExecutorService> _logger;

    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(10);

    /// <summary>Maximum execution attempts before an operation is permanently marked Failed.</summary>
    private const int MaxAttempts = 6;

    private const int BatchSize = 20;

    public PaymentOperationExecutorService(
        IServiceScopeFactory scopeFactory,
        ILogger<PaymentOperationExecutorService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Payment operation executor started");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessBatchAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Error in payment operation executor loop");
            }

            try
            {
                await Task.Delay(PollInterval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        _logger.LogInformation("Payment operation executor stopped");
    }

    private async Task ProcessBatchAsync(CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EscrowDbContext>();
        var repository = scope.ServiceProvider.GetRequiredService<EscrowRepository>();
        var provider = scope.ServiceProvider.GetService<IHoldCapablePaymentProviderAdapter>();

        var pending = await db.PendingPaymentOperations
            .Where(o => o.Status == PaymentOpStatus.Pending && o.AttemptCount < MaxAttempts)
            .OrderBy(o => o.CreatedAt)
            .Take(BatchSize)
            .ToListAsync(ct);

        if (pending.Count == 0)
            return;

        // The active (routed) provider must be hold-capable for us to execute anything.
        if (provider is null)
        {
            _logger.LogCritical(
                "No IHoldCapablePaymentProviderAdapter registered — {Count} pending payment operations cannot execute.",
                pending.Count);
            foreach (var op in pending)
                await FailWithoutProviderAsync(db, op, ct);
            return;
        }

        foreach (var op in pending)
        {
            try
            {
                await ExecuteOperationAsync(db, repository, provider, op, ct);
            }
            catch (Exception ex)
            {
                await HandleAttemptFailureAsync(db, op, ex, ct);
            }
        }
    }

    private async Task ExecuteOperationAsync(
        EscrowDbContext db,
        EscrowRepository repository,
        IHoldCapablePaymentProviderAdapter provider,
        PendingPaymentOperation op,
        CancellationToken ct)
    {
        using var payload = JsonDocument.Parse(op.PayloadJson);
        var root = payload.RootElement;

        string providerRef;
        LedgerEntryType ledgerType;
        long ledgerAmount;
        long buyerRefundMinor = 0;

        switch (op.OpType)
        {
            case PaymentOpType.CaptureSplit:
            {
                var holdId = root.GetProperty("holdId").GetString()!;
                var sellerToken = root.GetProperty("sellerAccountToken").GetString()!;
                var buyerRefund = root.GetProperty("buyerRefundMinor").GetInt64();
                var sellerPayout = root.GetProperty("sellerPayoutMinor").GetInt64();
                buyerRefundMinor = buyerRefund;

                var result = await provider.CaptureSplitAsync(
                    holdId, sellerToken, buyerRefund, sellerPayout, op.IdempotencyKey);
                if (!result.Success)
                    throw new InvalidOperationException(result.ErrorMessage);

                providerRef = result.ProviderReference ?? holdId;
                ledgerType = LedgerEntryType.CaptureSplit;
                // The held escrow is fully disposed into two legs. Record the seller leg as the
                // signed amount (a disposition/debit); the buyer refund is the complementary leg.
                ledgerAmount = -sellerPayout;
                break;
            }

            case PaymentOpType.Refund:
            {
                var holdId = root.GetProperty("holdId").GetString()!;
                var amount = root.GetProperty("amountMinor").GetInt64();

                var result = await provider.RefundHoldAsync(holdId, amount, op.IdempotencyKey);
                if (!result.Success)
                    throw new InvalidOperationException(result.ErrorMessage);

                providerRef = result.ProviderReference ?? holdId;
                ledgerType = LedgerEntryType.Refund;
                ledgerAmount = -amount;
                break;
            }

            case PaymentOpType.TimeoutRelease:
            {
                var holdId = root.GetProperty("holdId").GetString()!;
                var sellerToken = root.GetProperty("sellerAccountToken").GetString()!;
                var amount = root.GetProperty("amountMinor").GetInt64();

                var result = await provider.ReleaseHoldAsync(holdId, sellerToken, amount, op.IdempotencyKey);
                if (!result.Success)
                    throw new InvalidOperationException(result.ErrorMessage);

                providerRef = result.ProviderReference ?? holdId;
                ledgerType = LedgerEntryType.TimeoutRelease;
                ledgerAmount = -amount;
                break;
            }

            case PaymentOpType.BondRelease:
            {
                var holdId = root.GetProperty("bondHoldId").GetString()!;
                var amount = root.GetProperty("amountMinor").GetInt64();

                var result = await provider.ReleaseHoldAsync(holdId, string.Empty, amount, op.IdempotencyKey);
                if (!result.Success)
                    throw new InvalidOperationException(result.ErrorMessage);

                providerRef = result.ProviderReference ?? holdId;
                ledgerType = LedgerEntryType.BondRelease;
                ledgerAmount = -amount;
                break;
            }

            case PaymentOpType.BondCapture:
            {
                var holdId = root.GetProperty("bondHoldId").GetString()!;
                var counterpartyToken = root.GetProperty("counterpartyAccountToken").GetString()!;
                var treasuryAmt = root.GetProperty("treasuryAmountMinor").GetInt64();
                var counterpartyAmt = root.GetProperty("counterpartyAmountMinor").GetInt64();

                var result = await provider.CaptureBondAsync(
                    holdId, counterpartyToken, treasuryAmt, counterpartyAmt, op.IdempotencyKey);
                if (!result.Success)
                    throw new InvalidOperationException(result.ErrorMessage);

                providerRef = result.ProviderReference ?? holdId;
                ledgerType = LedgerEntryType.BondCapture;
                ledgerAmount = -(treasuryAmt + counterpartyAmt);
                break;
            }

            case PaymentOpType.BondHold:
            {
                var sourceToken = root.GetProperty("sourceAccountToken").GetString()!;
                var amount = root.GetProperty("amountMinor").GetInt64();
                var currency = root.GetProperty("currency").GetString() ?? "NGN";

                var result = await provider.PlaceBondHoldAsync(sourceToken, amount, currency, op.IdempotencyKey);
                if (!result.Success)
                    throw new InvalidOperationException(result.ErrorMessage);

                providerRef = result.ProviderReference ?? result.HoldId ?? string.Empty;
                ledgerType = LedgerEntryType.BondHold;
                ledgerAmount = amount;
                break;
            }

            default:
                throw new NotSupportedException($"Unhandled payment op type {op.OpType}");
        }

        MarkConfirmed(op, providerRef);
        await db.SaveChangesAsync(ct);

        // Append-only ledger entries, de-duplicated by idempotency keys (A4 unique index).
        // Running balances are computed inside AddLedgerEntryWithBalanceAsync.
        if (op.OpType == PaymentOpType.CaptureSplit)
        {
            // A variable-percentage split disposes the WHOLE held escrow into two legs. Record BOTH
            // so the running balance reconciles back to zero after the hold is disposed: the seller
            // payout and the buyer refund, each a distinct money movement with its own idempotency
            // key (the shared A4 unique index requires unique keys for unique moves).
            await repository.AddLedgerEntryWithBalanceAsync(
                op.TransactionId, LedgerEntryType.CaptureSplit, ledgerAmount, Guid.Empty,
                providerRef, $"Payment op {op.OpType} — seller leg confirmed", $"{op.IdempotencyKey}:seller");

            await repository.AddLedgerEntryWithBalanceAsync(
                op.TransactionId, LedgerEntryType.Refund, -buyerRefundMinor, Guid.Empty,
                providerRef, $"Payment op {op.OpType} — buyer leg confirmed", $"{op.IdempotencyKey}:buyer");
        }
        else
        {
            await repository.AddLedgerEntryWithBalanceAsync(
                op.TransactionId, ledgerType, ledgerAmount, Guid.Empty,
                providerRef, $"Payment op {op.OpType} confirmed", op.IdempotencyKey);
        }
    }

    private async Task HandleAttemptFailureAsync(
        EscrowDbContext db, PendingPaymentOperation op, Exception ex, CancellationToken ct)
    {
        op.AttemptCount += 1;
        op.LastError = ex.Message;

        if (op.AttemptCount >= MaxAttempts)
        {
            op.Status = PaymentOpStatus.Failed;
            db.LedgerReconciliationAnomalies.Add(new LedgerReconciliationAnomaly(
                "PAYMENT_OP_PERMANENTLY_FAILED",
                JsonSerializer.Serialize(new { op.Id, op.OpType, op.LastError }),
                op.TransactionId, op.DisputeId));

            _logger.LogCritical(
                "Payment operation {OpId} ({OpType}) permanently failed after {Attempts} attempts. Manual intervention required.",
                op.Id, op.OpType, op.AttemptCount);
        }
        else
        {
            _logger.LogWarning(
                "Payment op {OpId} ({OpType}) attempt {Attempt}/{Max} failed: {Error}",
                op.Id, op.OpType, op.AttemptCount, MaxAttempts, ex.Message);
        }

        await db.SaveChangesAsync(ct);
    }

    private async Task FailWithoutProviderAsync(EscrowDbContext db, PendingPaymentOperation op, CancellationToken ct)
    {
        op.AttemptCount += 1;
        op.LastError = "No IHoldCapablePaymentProviderAdapter configured";
        if (op.AttemptCount >= MaxAttempts)
        {
            op.Status = PaymentOpStatus.Failed;
            db.LedgerReconciliationAnomalies.Add(new LedgerReconciliationAnomaly(
                "PAYMENT_OP_PERMANENTLY_FAILED",
                JsonSerializer.Serialize(new { op.Id, op.OpType, op.LastError }),
                op.TransactionId, op.DisputeId));
        }
        await db.SaveChangesAsync(ct);
    }

    private static void MarkConfirmed(PendingPaymentOperation op, string providerRef)
    {
        op.Status = PaymentOpStatus.Confirmed;
        op.ProviderReference = providerRef;
        op.AttemptCount += 1;
        op.SubmittedAt ??= DateTimeOffset.UtcNow;
        op.ConfirmedAt = DateTimeOffset.UtcNow;
        op.LastError = null;
    }
}
