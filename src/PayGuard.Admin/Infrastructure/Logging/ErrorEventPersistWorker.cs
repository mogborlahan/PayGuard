using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace PayGuard.Admin.Infrastructure.Logging;

/// <summary>
/// Background worker that drains <see cref="ErrorLogEntry"/> items captured by the
/// <see cref="ErrorEventSink"/> and persists them to the admin error_events table.
///
/// It writes through <see cref="AdminRepository"/> directly (not <see cref="ErrorEventsService"/>)
/// so that persistence never emits additional Error/Critical log events of its own — which would
/// otherwise feed back into the sink and loop forever.
/// </summary>
public sealed class ErrorEventPersistWorker : BackgroundService
{
    private readonly ConcurrentQueue<ErrorLogEntry> _queue;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ErrorEventPersistWorker> _logger;
    private readonly int _maxBatch;

    public ErrorEventPersistWorker(
        ConcurrentQueue<ErrorLogEntry> queue,
        IServiceScopeFactory scopeFactory,
        ILogger<ErrorEventPersistWorker> logger,
        int maxBatch = 200)
    {
        _queue = queue;
        _scopeFactory = scopeFactory;
        _logger = logger;
        _maxBatch = maxBatch;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await TryDrainAsync(stoppingToken);

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // Best-effort flush of anything left in the queue on a graceful stop.
                await TryDrainAsync(CancellationToken.None);
                break;
            }
        }
    }

    /// <summary>
    /// Single-threaded drain (only <see cref="ExecuteAsync"/> calls it), so there is no
    /// concurrent-context risk — but the persistence calls are still awaited rather
    /// than blocked via <c>GetAwaiter().GetResult()</c>: blocking a thread-pool thread
    /// per batch is exactly the sync-over-async pattern that hides latency and
    /// deadlocks under synchronization-context changes.
    /// </summary>
    private async Task TryDrainAsync(CancellationToken cancellationToken)
    {
        if (_queue.IsEmpty)
            return;

        var entries = DequeueBatch();
        if (entries.Count == 0)
            return;

        try
        {
            using (var scope = _scopeFactory.CreateScope())
            {
                var repository = scope.ServiceProvider.GetRequiredService<AdminRepository>();
                var persisted = await repository.PersistErrorEvents(entries, cancellationToken);

                // Mirror the same events (same GUIDs) into the immutable immudb store —
                // the admin Error Events section reads from it. Best-effort: the store
                // never throws and logs at Warning, so an immudb outage can't loop this
                // worker or roll back the PostgreSQL write.
                var immudbStore = scope.ServiceProvider.GetRequiredService<ImmuDbErrorEventStore>();
                await immudbStore.AppendBatchAsync(persisted, cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Surrender cleanly during shutdown; remaining entries stay queued for the final flush.
            Requeue(entries);
        }
        catch (Exception ex)
        {
            // Log at Warning so a persistence failure cannot re-enter the sink (which only
            // captures Error/Fatal) and loop forever.
            _logger.LogWarning(ex, "Failed to persist {Count} error event(s) to admin.error_events", entries.Count);
            Requeue(entries);
        }
    }

    private List<ErrorLogEntry> DequeueBatch()
    {
        var batch = new List<ErrorLogEntry>(_maxBatch);
        while (batch.Count < _maxBatch && _queue.TryDequeue(out var entry))
            batch.Add(entry);
        return batch;
    }

    private void Requeue(IEnumerable<ErrorLogEntry> entries)
    {
        foreach (var entry in entries)
            _queue.Enqueue(entry);
    }
}