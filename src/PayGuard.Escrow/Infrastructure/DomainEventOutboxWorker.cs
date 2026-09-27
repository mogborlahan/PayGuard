using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PayGuard.Escrow.Domain;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Escrow.Infrastructure;

/// <summary>
/// Drains <see cref="QueuedDomainEvent"/> rows to the broker (transactional outbox, §9).
///
/// Rows are committed by <see cref="OutboxEventBus"/> in the same transaction as the state
/// change they announce; this worker publishes them through the raw transport
/// (<see cref="IEventPublisher"/> — NOT the outboxing <see cref="IEventBus"/>, which would
/// re-queue every event) and stamps <c>PublishedAt</c>.
///
/// Delivery is at-least-once: the worker retries until the broker accepts, so consumers dedupe
/// on the message's EventId (added to the payload if the event doesn't already carry one).
///
/// Retry policy mirrors <see cref="PaymentOperationExecutorService"/>: bounded attempts, after
/// which the row stops being selected and is logged loudly for operator attention — a
/// permanently broken broker must not grow the queue silently.
/// </summary>
public class DomainEventOutboxWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<DomainEventOutboxWorker> _logger;

    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(5);

    /// <summary>Attempts before a queued event stops being retried and is reported.</summary>
    internal const int MaxAttempts = 10;

    private const int BatchSize = 50;

    public DomainEventOutboxWorker(
        IServiceScopeFactory scopeFactory,
        ILogger<DomainEventOutboxWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Domain event outbox worker started");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessBatchAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Error in domain event outbox worker loop");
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

        _logger.LogInformation("Domain event outbox worker stopping");
    }

    private async Task ProcessBatchAsync(CancellationToken stoppingToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var publisher = scope.ServiceProvider.GetService<IEventPublisher>();
        if (publisher is null)
            return; // in-memory/mock bus mode: no broker to drain to; the direct publish already ran

        var dbContext = scope.ServiceProvider.GetRequiredService<EscrowDbContext>();

        // Grace period for the bus's best-effort immediate publish, so the worker mostly
        // handles genuine broker outages rather than racing the bus on every event.
        var cutoff = DateTimeOffset.UtcNow.AddMinutes(-1);
        var queued = await dbContext.QueuedDomainEvents
            .Where(e => e.PublishedAt == null
                        && e.AttemptCount < MaxAttempts
                        && e.CreatedAt < cutoff)
            .OrderBy(e => e.CreatedAt)
            .Take(BatchSize)
            .ToListAsync(stoppingToken);
        if (queued.Count == 0)
            return;

        var published = 0;
        foreach (var row in queued)
        {
            if (stoppingToken.IsCancellationRequested)
                break;

            try
            {
                await publisher.PublishRawAsync(row.RoutingKey, WithEventId(row.PayloadJson, row.EventId), stoppingToken);
                row.MarkPublished();
                published++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                row.RecordAttempt(ex.Message);
                _logger.LogWarning(ex, "Outbox publish attempt {Attempt}/{Max} failed for {EventId} ({RoutingKey})",
                    row.AttemptCount, MaxAttempts, row.EventId, row.RoutingKey);
            }
        }

        await dbContext.SaveChangesAsync(stoppingToken);

        if (published > 0)
            _logger.LogInformation("Outbox worker published {Published} event(s)", published);

        var exhausted = await dbContext.QueuedDomainEvents
            .CountAsync(e => e.PublishedAt == null && e.AttemptCount >= MaxAttempts, stoppingToken);
        if (exhausted > 0)
            _logger.LogError(
                "{Exhausted} outbox event(s) exhausted {Max} attempts and are NOT being retried — operator attention required (broker unreachable?)",
                exhausted, MaxAttempts);
    }

    /// <summary>
    /// Ensures the payload carries the outbox row's EventId so consumers can dedupe
    /// at-least-once redelivery. Existing EventId properties are left untouched.
    /// </summary>
    internal static string WithEventId(string payloadJson, Guid eventId)
    {
        try
        {
            var node = JsonNode.Parse(payloadJson);
            if (node is JsonObject obj)
            {
                if (obj.ContainsKey("EventId"))
                    return payloadJson;
                obj["EventId"] = eventId.ToString();
                return obj.ToJsonString(JsonSerializerOptions.Default);
            }
        }
        catch (JsonException)
        {
            // Malformed payload — publish as-is; the broker consumer's deserializer will report it.
        }

        return payloadJson;
    }
}
