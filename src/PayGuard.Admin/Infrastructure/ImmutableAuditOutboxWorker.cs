using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PayGuard.Admin.Domain;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Admin.Infrastructure;

public sealed class ImmutableAuditOutboxWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ImmutableAuditOutboxWorker> _logger;
    private readonly WorkerMetrics? _metrics;

    public ImmutableAuditOutboxWorker(IServiceScopeFactory scopeFactory, ILogger<ImmutableAuditOutboxWorker> logger, WorkerMetrics? metrics = null)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _metrics = metrics;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var processed = 0;
            try { processed = await ProcessBatchAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { _logger.LogError(ex, "Immutable audit outbox worker iteration failed"); }
            finally
            {
                try { await UpdateHeartbeatAsync(stoppingToken); }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
                catch (Exception ex) { _logger.LogWarning(ex, "Failed to update immutable audit worker heartbeat"); }
            }
            if (processed == 0 && !stoppingToken.IsCancellationRequested)
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
        }
    }

    internal async Task<int> ProcessBatchAsync(CancellationToken cancellationToken)
    {
        var rows = await ClaimBatchAsync(cancellationToken);
        var processed = 0;
        foreach (var row in rows)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var immudb = scope.ServiceProvider.GetRequiredService<ImmuDbAuditService>();
                var delivered = await immudb.TryWriteAuditAsync(row.ActorId, row.Action, row.EntityType, row.EntityId, row.Details, cancellationToken);
                await CompleteClaimAsync(row.Id, delivered, delivered ? null : "immudb rejected the audit write", cancellationToken);
                if (delivered) _metrics?.RecordDelivered(); else _metrics?.RecordFailed();
            }
            catch (Exception ex)
            {
                _metrics?.RecordFailed();
                await CompleteClaimAsync(row.Id, false, ex.Message, cancellationToken);
                _logger.LogWarning(ex, "Failed immutable audit outbox row {OutboxId}", row.Id);
            }
            processed++;
            _metrics?.RecordProcessed();
        }
        return processed;
    }

    private async Task<List<ImmutableAuditOutbox>> ClaimBatchAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
        var now = DateTime.UtcNow;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var rows = await db.ImmutableAuditOutbox.FromSqlInterpolated($@"
            SELECT * FROM admin.immutable_audit_outbox
            WHERE ""DeliveredAtUtc"" IS NULL
              AND ""NextAttemptAtUtc"" <= {now}
              AND (""ClaimedAtUtc"" IS NULL OR ""ClaimedAtUtc"" < {now.AddMinutes(-5)})
            ORDER BY ""NextAttemptAtUtc""
            FOR UPDATE SKIP LOCKED
            LIMIT 50").ToListAsync(cancellationToken);
        foreach (var row in rows) row.Claim(now);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return rows;
    }

    private async Task CompleteClaimAsync(Guid id, bool delivered, string? error, CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
        var row = await db.ImmutableAuditOutbox.FindAsync([id], cancellationToken);
        if (row is null || row.DeliveredAtUtc is not null) return;
        if (delivered) row.MarkDelivered(DateTime.UtcNow);
        else row.MarkFailed(error ?? "Unknown immutable audit delivery failure", DateTime.UtcNow);
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task UpdateHeartbeatAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
        var heartbeat = await db.ImmutableAuditWorkerHeartbeats.FindAsync([1], cancellationToken);
        if (heartbeat is null)
        {
            heartbeat = new ImmutableAuditWorkerHeartbeat { Id = 1 };
            db.ImmutableAuditWorkerHeartbeats.Add(heartbeat);
        }
        heartbeat.LastSeenAtUtc = DateTime.UtcNow;
        heartbeat.ProcessedCount = _metrics?.Processed ?? 0;
        heartbeat.DeliveredCount = _metrics?.Delivered ?? 0;
        heartbeat.FailedCount = _metrics?.Failed ?? 0;
        await db.SaveChangesAsync(cancellationToken);
    }
}
