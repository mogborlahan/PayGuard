using Microsoft.Extensions.Logging;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Escrow.Infrastructure;

/// <summary>
/// Mock implementation of <see cref="IEventBus"/> for development and testing.
/// All published events are logged — no messages are actually sent.
/// Toggle via configuration: eventbus.adapter.mock_enabled = true
/// </summary>
public class MockEventBus : IEventBus
{
    private readonly ILogger<MockEventBus> _logger;

    public MockEventBus(ILogger<MockEventBus> logger)
    {
        _logger = logger;
    }

    public Task PublishAsync<T>(T @event, CancellationToken cancellationToken = default) where T : class
    {
        var routingKey = @event switch
        {
        PayGuard.Shared.Abstractions.TransactionEventMessage m => $"transaction.{m.EventType}",
        PayGuard.Shared.Events.PaymentLinkEventMessage m => $"payment-link.{m.EventType}",
            _ => $"event.{typeof(T).Name}"
        };

        _logger.LogInformation("[MOCK EVENT BUS] Published {EventType} | Routing key: {RoutingKey} | Data: {@Event}",
            typeof(T).Name, routingKey, @event);

        return Task.CompletedTask;
    }
}
