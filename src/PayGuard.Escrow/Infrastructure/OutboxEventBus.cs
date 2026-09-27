using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PayGuard.Escrow.Domain;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Events;

namespace PayGuard.Escrow.Infrastructure;

/// <summary>
/// Transactional-outbox decorator over <see cref="IEventBus"/> (§9).
///
/// Every published event is first queued as a <see cref="QueuedDomainEvent"/> row on the
/// caller's <see cref="EscrowDbContext"/>, so it commits atomically with the state change the
/// event announces — the event can no longer be lost to a crash between commit and publish,
/// which is exactly the gap left by publishing straight to RabbitMQ after SaveChanges.
/// The row is then handed to the inner bus best-effort; if the broker is down the
/// <see cref="DomainEventOutboxWorker"/> drains the queue until it succeeds.
///
/// Delivery is at-least-once: the worker retries until the broker accepts, so consumers
/// dedupe on the message's EventId.
/// </summary>
public class OutboxEventBus : IEventBus
{
    private readonly IEventBus _inner;
    private readonly EscrowDbContext _dbContext;
    private readonly ILogger<OutboxEventBus> _logger;

    public OutboxEventBus(IEventBus inner, EscrowDbContext dbContext, ILogger<OutboxEventBus> logger)
    {
        _inner = inner;
        _dbContext = dbContext;
        _logger = logger;
    }

    public async Task PublishAsync<T>(T @event, CancellationToken cancellationToken = default) where T : class
    {
        var routingKey = RabbitMqEventBus.ResolveRoutingKey(@event);
        var payload = JsonSerializer.Serialize(@event);

        var queued = new QueuedDomainEvent(routingKey, payload, ExtractOccurredAt(@event));

        _dbContext.QueuedDomainEvents.Add(queued);
        await _dbContext.SaveChangesAsync(cancellationToken);

        // Best-effort immediate publish; the worker sweeps whatever fails here.
        try
        {
            await _inner.PublishAsync(@event, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Outbox event {EventId} ({RoutingKey}) queued but the broker publish failed — the worker will retry",
                queued.EventId, routingKey);
        }
    }

    private static DateTimeOffset ExtractOccurredAt(object @event) => @event switch
    {
        TransactionEventMessage m => new DateTimeOffset(m.OccurredAt, TimeSpan.Zero),
        PaymentLinkEventMessage m => new DateTimeOffset(m.Timestamp, TimeSpan.Zero),
        _ => DateTimeOffset.UtcNow
    };
}
