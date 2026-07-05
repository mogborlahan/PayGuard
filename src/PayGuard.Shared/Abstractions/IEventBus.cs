namespace PayGuard.Shared.Abstractions;

/// <summary>
/// Abstraction for publishing domain events to a message broker (RabbitMQ).
/// Allows the escrow module (and other modules) to emit transactional events
/// without depending directly on the messaging infrastructure.
/// </summary>
public interface IEventBus
{
    /// <summary>
    /// Publishes an event message to the specified RabbitMQ exchange/routing key.
    /// </summary>
    /// <typeparam name="T">The event payload type.</typeparam>
    /// <param name="event">The event message to publish.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    Task PublishAsync<T>(T @event, CancellationToken cancellationToken = default) where T : class;
}
