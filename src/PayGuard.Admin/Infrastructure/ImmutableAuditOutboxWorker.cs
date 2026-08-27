using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PayGuard.Admin.Domain;

namespace PayGuard.Admin.Infrastructure;

/// <summary>
/// Polls the PostgreSQL audit outbox and delivers immutable audit entries to immudb.
/// Multiple worker instances are safe because rows are claimed with PostgreSQL locks.
/// </summary>
public sealed class ImmutableAuditOutboxWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ImmutableAuditOutboxWorker> _logger;

    public ImmutableAuditOutboxWorker(
        IServiceScopeFactory scopeFactory,
        ILogger<ImmutableAuditOutboxWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var processed = await ProcessBatchAsync(stoppingToken);
                if (processed == 0)
                    await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Immutable audit outbox worker iteration failed");
                await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
            }
        }
    }

    internal async Task<int> ProcessBatchAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
        var immudb = scope.ServiceProvider.GetRequiredService<ImmuDbAuditService>();
        var now = DateTime.UtcNow;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var rows = await db.ImmutableAuditOutbox
            .FromSqlInterpolated($@"
                SELECT * FROM admin.immutable_audit_outbox
                WHERE ""DeliveredAtUtc"" IS NULL
                  AND ""NextAttemptAtUtc"" <= {now}
                  AND (""ClaimedAtUtc"" IS NULL OR ""ClaimedAtUtc"" < {now.AddMinutes(-5)})
                ORDER BY ""NextAttemptAtUtc""
                FOR UPDATE SKIP LOCKED
                LIMIT 50")
            .ToListAsync(cancellationToken);

        var processed = 0;
        foreach (var row in rows)
        {
            row.Claim(now);
            await db.SaveChangesAsync(cancellationToken);

            try
            {
                var delivered = await immudb.TryWriteAuditAsync(
                    row.ActorId, row.Action, row.EntityType, row.EntityId, row.Details,
                    cancellationToken);

                if (delivered)
                {
                    row.MarkDelivered(DateTime.UtcNow);
                    _logger.LogDebug("Delivered immutable audit outbox row {OutboxId}", row.Id);
                }
                else
                {
                    row.MarkFailed("immudb rejected the audit write", DateTime.UtcNow);
                    _logger.LogWarning("immudb rejected immutable audit outbox row {OutboxId}; retry {Attempt}", row.Id, row.AttemptCount);
                }
            }
            catch (Exception ex)
            {
                row.MarkFailed(ex.Message, DateTime.UtcNow);
                _logger.LogWarning(ex, "Failed immutable audit outbox row {OutboxId}; retry {Attempt}", row.Id, row.AttemptCount);
            }

            await db.SaveChangesAsync(cancellationToken);
            processed++;
        }

        await transaction.CommitAsync(cancellationToken);
        return processed;
    }
}
