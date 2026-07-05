using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace PayGuard.Escrow.Abstractions;

/// <summary>
/// Wraps RabbitMQ.Client v7.x extension-method channel operations
/// (which cannot be mocked by Moq) behind a mockable interface.
/// </summary>
public interface IChannelSetup
{
    /// <summary>
    /// Declares exchange, queue, binds, starts consuming, and wires up
    /// the provided message handler to the consumer.
    /// </summary>
    /// <param name="channel">The RabbitMQ channel to set up.</param>
    /// <param name="onMessage">Handler invoked when a message is received.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task SetupAsync(
        IChannel channel,
        Func<IChannel, BasicDeliverEventArgs, Task> onMessage,
        CancellationToken cancellationToken);
}
