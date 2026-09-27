namespace PayGuard.Shared.Abstractions;

/// <summary>
/// Raw broker transport: publishes a serialized payload under a routing key, with no
/// outboxing of its own. Implemented by the message-broker bus; the transactional outbox
/// (an <see cref="IEventBus"/> decorator + its drain worker in PayGuard.Escrow) sits ON TOP of
/// this, which is why the two interfaces must not be confused — publishing through an outboxing
/// bus from inside the outbox worker would re-queue every event forever.
/// </summary>
public interface IEventPublisher
{
    /// <summary>
    /// Publishes a pre-serialized payload to the broker under the given routing key.
    /// Throws when the broker is unreachable — callers own the retry policy.
    /// </summary>
    Task PublishRawAsync(string routingKey, string payloadJson, CancellationToken cancellationToken = default);
}
