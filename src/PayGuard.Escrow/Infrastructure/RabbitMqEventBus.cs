using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using PayGuard.Shared.Events;
using PayGuard.Shared.Abstractions;
using RabbitMQ.Client;

namespace PayGuard.Escrow.Infrastructure;

/// <summary>
/// Publishes domain events to a RabbitMQ exchange using topic-based routing.
/// Each event type maps to a routing key (e.g., "transaction.funded", "transaction.released").
///
/// Connection is injected from DI (created synchronously). The channel is created
/// lazily on first publish to avoid async-in-constructor issues.
/// </summary>
public class RabbitMqEventBus : IEventBus, IDisposable
{
    private readonly IConnection _connection;
    private readonly ILogger<RabbitMqEventBus> _logger;
    private readonly Lazy<Task<IChannel>> _channelLazy;
    private bool _disposed;

    private const string ExchangeName = "payguard.events";

    public RabbitMqEventBus(IConnection connection, ILogger<RabbitMqEventBus> logger)
    {
        _connection = connection;
        _logger = logger;

        _channelLazy = new Lazy<Task<IChannel>>(async () =>
        {
            var channel = await _connection.CreateChannelAsync().ConfigureAwait(false);
            await channel.ExchangeDeclareAsync(
                exchange: ExchangeName,
                type: ExchangeType.Topic,
                durable: true,
                autoDelete: false).ConfigureAwait(false);
            return channel;
        });
    }

    public async Task PublishAsync<T>(T @event, CancellationToken cancellationToken = default) where T : class
    {
        if (_disposed)
        {
            _logger.LogWarning("Attempted to publish event after bus was disposed");
            return;
        }

        try
        {
            var channel = await _channelLazy.Value.ConfigureAwait(false);
            var routingKey = ResolveRoutingKey(@event);
            var body = new ReadOnlyMemory<byte>(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(@event)));

            var props = new BasicProperties
            {
                Persistent = true,
                ContentType = "application/json",
                MessageId = Guid.NewGuid().ToString("N"),
                Timestamp = new AmqpTimestamp(DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            };

            await channel.BasicPublishAsync(
                exchange: ExchangeName,
                routingKey: routingKey,
                mandatory: false,
                basicProperties: props,
                body: body,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            _logger.LogDebug("Published event {EventType} to exchange {Exchange} with routing key {RoutingKey}",
                typeof(T).Name, ExchangeName, routingKey);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to publish event {EventType} to RabbitMQ", typeof(T).Name);
        }
    }

    private static string ResolveRoutingKey(object @event) => @event switch
    {
        TransactionEventMessage m => $"transaction.{m.EventType}",
        PaymentLinkEventMessage m => $"payment-link.{m.EventType}",
        _ => $"event.{@event.GetType().Name}"
    };

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;

        try
        {
            // Gracefully close channel if it was successfully created
            if (_channelLazy.IsValueCreated)
            {
                try
                {
                    if (_channelLazy.Value.IsCompletedSuccessfully)
                    {
                        var channel = _channelLazy.Value.Result;
                        if (channel is { IsOpen: true })
                            channel.CloseAsync().GetAwaiter().GetResult();
                    }
                }
                catch
                {
                    // Channel faulted or still running — skip cleanup
                }
            }

            if (_connection is { IsOpen: true })
                _connection.CloseAsync().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Error while disposing RabbitMQ connections");
        }
    }
}
