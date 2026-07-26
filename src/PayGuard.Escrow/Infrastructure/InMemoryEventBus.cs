using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Escrow.Infrastructure;

/// <summary>
/// In-memory event bus implementation of <see cref="IEventBus"/>.
/// Useful for development, testing, and as a fallback when RabbitMQ is unavailable.
/// Events are dispatched synchronously to registered handlers.
/// 
/// This implementation does NOT provide persistence or delivery guarantees — if the
/// process restarts, unprocessed events are lost. For production, use <see cref="RabbitMqEventBus"/>.
/// 
/// Toggle via configuration: eventbus.adapter.inmemory_enabled = true
/// </summary>
public class InMemoryEventBus : IEventBus, IDisposable
{
    private readonly ILogger<InMemoryEventBus> _logger;
    private readonly ConcurrentDictionary<string, List<Func<object, Task>>> _handlers = new();
    private bool _disposed;

    public InMemoryEventBus(ILogger<InMemoryEventBus> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Publishes an event to all registered handlers for that event type.
    /// </summary>
    public async Task PublishAsync<T>(T @event, CancellationToken cancellationToken = default) where T : class
    {
        if (_disposed)
        {
            _logger.LogWarning("Attempted to publish event after bus was disposed");
            return;
        }

        var eventType = typeof(T).Name;
        var routingKey = ResolveRoutingKey(@event);

        _logger.LogInformation("[IN-MEMORY BUS] Publishing event {EventType} with routing key {RoutingKey}",
            eventType, routingKey);

        if (_handlers.TryGetValue(routingKey, out var handlers))
        {
            var tasks = handlers.Select(handler =>
            {
                try
                {
                    return handler(@event);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "In-memory event handler failed for {RoutingKey}", routingKey);
                    return Task.CompletedTask;
                }
            });

            await Task.WhenAll(tasks);
        }
        else
        {
            _logger.LogDebug("No handlers registered for {RoutingKey}", routingKey);
        }
    }

    /// <summary>
    /// Registers a handler for a specific event type.
    /// </summary>
    public IDisposable Subscribe<T>(Func<T, Task> handler) where T : class
    {
        var eventType = typeof(T);
        var routingKey = $"event.{eventType.Name}";

        Func<object, Task> wrappedHandler = async (obj) =>
        {
            if (obj is T typedEvent)
                await handler(typedEvent);
        };

        _handlers.AddOrUpdate(routingKey,
            _ => [wrappedHandler],
            (_, list) =>
            {
                list.Add(wrappedHandler);
                return list;
            });

        return new Subscription(() =>
        {
            if (_handlers.TryGetValue(routingKey, out var handlers))
            {
                handlers.Remove(wrappedHandler);
            }
        });
    }

    /// <summary>
    /// Clears all registered handlers.
    /// </summary>
    public void ClearHandlers()
    {
        _handlers.Clear();
    }

    private static string ResolveRoutingKey(object @event) => @event switch
    {
        PayGuard.Shared.Abstractions.TransactionEventMessage m => $"transaction.{m.EventType}",
        PayGuard.Shared.Events.PaymentLinkEventMessage m => $"payment-link.{m.EventType}",
        _ => $"event.{@event.GetType().Name}"
    };

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _handlers.Clear();
    }

    private class Subscription : IDisposable
    {
        private readonly Action _unsubscribe;
        public Subscription(Action unsubscribe) => _unsubscribe = unsubscribe;
        public void Dispose() => _unsubscribe();
    }
}
