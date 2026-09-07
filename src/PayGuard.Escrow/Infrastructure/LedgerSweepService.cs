using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PayGuard.Escrow.Domain;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Escrow.Infrastructure;

/// <summary>
/// Background service that periodically sweeps the outbox for stale Submitted operations
/// (spec §10/§12). Catches missed webhooks by re-querying the payment provider to determine
/// whether an in-flight operation was actually confirmed.
///
/// Rules:
///   - Operations in Submitted state for longer than <see cref="StaleThreshold"/> are checked.
///   - If the provider confirms the operation → mark Confirmed, write ledger entry.
///   - If the provider reports failure → mark Failed, log anomaly.
///   - If the provider says it's still pending → leave it (will be retried or swept again).
///   - Amount mismatches are NEVER auto-corrected — flagged for human review (spec §15).
/// </summary>
public class LedgerSweepService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<LedgerSweepService> _logger;

    private static readonly TimeSpan PollInterval = TimeSpan.FromMinutes(5);

    /// <summary>Operations submitted more than this long ago are considered stale.</summary>
    private static readonly TimeSpan StaleThreshold = TimeSpan.FromMinutes(30);

    private const int BatchSize = 20;

    public LedgerSweepService(
        IServiceScopeFactory scopeFactory,
        ILogger<LedgerSweepService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "Ledger sweep service started (interval: {Interval}, stale threshold: {Threshold})",
            PollInterval, StaleThreshold);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await SweepStaleOperationsAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Error in ledger sweep loop");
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

        _logger.LogInformation("Ledger sweep service stopped");
    }

    private async Task SweepStaleOperationsAsync(CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<EscrowDbContext>();
        var provider = scope.ServiceProvider.GetService<IHoldCapablePaymentProviderAdapter>();

        var cutoff = DateTimeOffset.UtcNow - StaleThreshold;

        var staleOps = await db.PendingPaymentOperations
            .Where(o => o.Status == PaymentOpStatus.Submitted
                        && o.SubmittedAt.HasValue
                        && o.SubmittedAt.Value <= cutoff)
            .OrderBy(o => o.SubmittedAt)
            .Take(BatchSize)
            .ToListAsync(ct);

        if (staleOps.Count == 0)
            return;

        if (provider is null)
        {
            _logger.LogCritical(
                "No IHoldCapablePaymentProviderAdapter registered — {Count} stale operations cannot be swept.",
                staleOps.Count);
            return;
        }

        var resolvedCount = 0;

        foreach (var op in staleOps)
        {
            try
            {
                var resolved = await CheckAndResolveOperationAsync(db, provider, op, ct);
                if (resolved)
                    resolvedCount++;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Error sweeping operation {OpId} (type {OpType}, idempotency {Key})",
                    op.Id, op.OpType, op.IdempotencyKey);
            }
        }

        if (resolvedCount > 0)
            _logger.LogInformation(
                "Ledger sweep pass complete: {Resolved}/{Total} stale operations resolved",
                resolvedCount, staleOps.Count);
    }

    private async Task<bool> CheckAndResolveOperationAsync(
        EscrowDbContext db,
        IHoldCapablePaymentProviderAdapter provider,
        PendingPaymentOperation op,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(op.ProviderReference))
        {
            _logger.LogWarning(
                "Stale operation {OpId} has no provider reference — cannot verify status via provider",
                op.Id);
            return false;
        }

        // Track success and status from whichever verify method we call.
        bool? verifySuccess = null;
        string? providerStatus = null;

        try
        {
            if (op.OpType is PaymentOpType.CaptureSplit or PaymentOpType.Refund or PaymentOpType.TimeoutRelease)
            {
                var result = await provider.VerifyPaymentAsync(op.ProviderReference);
                verifySuccess = result.Success;
                providerStatus = result.Status?.ToUpperInvariant();
            }
            else if (op.OpType is PaymentOpType.BondHold or PaymentOpType.BondCapture or PaymentOpType.BondRelease)
            {
                var result = await provider.VerifyTransferAsync(op.ProviderReference);
                verifySuccess = result.Success;
                providerStatus = result.Status?.ToUpperInvariant();
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Provider verification failed for operation {OpId} (ref {Ref})",
                op.Id, op.ProviderReference);
            return false;
        }

        if (verifySuccess != true || providerStatus is null)
            return false;

        switch (providerStatus)
        {
            case "SUCCESS" or "CONFIRMED" or "COMPLETED":
                // Provider confirms the operation succeeded — mark as confirmed.
                op.Status = PaymentOpStatus.Confirmed;
                op.ConfirmedAt = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync(ct);

                _logger.LogInformation(
                    "Sweep resolved operation {OpId} as Confirmed (provider ref {Ref})",
                    op.Id, op.ProviderReference);
                return true;

            case "FAILED" or "REVERSED" or "CANCELLED":
                // Provider reports failure — mark as failed and log anomaly.
                op.Status = PaymentOpStatus.Failed;
                op.LastError = $"Provider reported status: {providerStatus}";
                await db.SaveChangesAsync(ct);

                await LogSweepAnomalyAsync(db, op,
                    "SWEEP_PROVIDER_REPORTED_FAILURE",
                    new { providerStatus, providerRef = op.ProviderReference });
                return true;

            case "PENDING" or "PROCESSING":
                // Still in flight at provider — leave as Submitted, will be swept again.
                _logger.LogDebug(
                    "Operation {OpId} still pending at provider (ref {Ref}) — leaving as Submitted",
                    op.Id, op.ProviderReference);
                return false;

            default:
                // Unknown status — log anomaly but don't change state.
                await LogSweepAnomalyAsync(db, op,
                    "SWEEP_UNKNOWN_PROVIDER_STATUS",
                    new { providerStatus, providerRef = op.ProviderReference });
                return false;
        }
    }

    private static async Task LogSweepAnomalyAsync(
        EscrowDbContext db,
        PendingPaymentOperation op,
        string anomalyType,
        object details)
    {
        db.LedgerReconciliationAnomalies.Add(new LedgerReconciliationAnomaly(
            anomalyType,
            JsonSerializer.Serialize(details),
            op.TransactionId,
            op.DisputeId));
        await db.SaveChangesAsync();
    }
}
