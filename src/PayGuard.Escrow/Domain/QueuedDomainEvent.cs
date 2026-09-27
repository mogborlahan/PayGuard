namespace PayGuard.Escrow.Domain;

/// <summary>
/// A domain event queued for reliable publication to RabbitMQ (transactional outbox, §9).
///
/// <see cref="Infrastructure.OutboxEventBus"/> writes a row into this table in the SAME
/// DbContext/transaction that commits the state change the event describes, so an event and
/// the state it announces can never disagree: a crash before commit loses both together, a
/// crash after commit leaves the row for the worker.
/// <see cref="Infrastructure.DomainEventOutboxWorker"/> then publishes queued rows to the
/// broker and stamps them. Delivery is at-least-once: consumers must tolerate replays
/// (the consumer dedupes on EventId).
/// </summary>
public class QueuedDomainEvent
{
    /// <summary>Stable identity of the event; consumers use it to dedupe replays.</summary>
    public Guid EventId { get; private set; } = Guid.NewGuid();

    /// <summary>RabbitMQ routing key (e.g. "transaction.funded").</summary>
    public string RoutingKey { get; private set; }

    /// <summary>JSON-serialized event payload.</summary>
    public string PayloadJson { get; private set; }

    /// <summary>When the event occurred (domain time, not enqueue time).</summary>
    public DateTimeOffset OccurredAt { get; private set; }

    /// <summary>When the row was committed.</summary>
    public DateTimeOffset CreatedAt { get; private set; } = DateTimeOffset.UtcNow;

    /// <summary>When the worker successfully published the event to the broker.</summary>
    public DateTimeOffset? PublishedAt { get; internal set; }

    /// <summary>Number of publication attempts so far.</summary>
    public int AttemptCount { get; private set; }

    /// <summary>Last broker error, when an attempt failed.</summary>
    public string? LastError { get; internal set; }

    private QueuedDomainEvent()
    {
        RoutingKey = string.Empty;
        PayloadJson = string.Empty;
    }

    public QueuedDomainEvent(string routingKey, string payloadJson, DateTimeOffset occurredAt)
    {
        if (string.IsNullOrWhiteSpace(routingKey))
            throw new ArgumentException("Routing key is required", nameof(routingKey));
        if (string.IsNullOrWhiteSpace(payloadJson))
            throw new ArgumentException("Payload is required", nameof(payloadJson));

        RoutingKey = routingKey;
        PayloadJson = payloadJson;
        OccurredAt = occurredAt;
    }

    /// <summary>Records a failed publication attempt (worker bookkeeping).</summary>
    public void RecordAttempt(string? error)
    {
        AttemptCount++;
        LastError = error is null ? null : error[..Math.Min(error.Length, 1000)];
    }

    /// <summary>Marks the event as published to the broker.</summary>
    public void MarkPublished() => PublishedAt = DateTimeOffset.UtcNow;
}
