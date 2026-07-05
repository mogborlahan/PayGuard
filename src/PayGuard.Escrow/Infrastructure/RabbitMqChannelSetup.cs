using Microsoft.Extensions.Logging;
using PayGuard.Escrow.Abstractions;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace PayGuard.Escrow.Infrastructure;

public class RabbitMqChannelSetup : IChannelSetup
{
    private readonly ILogger<RabbitMqChannelSetup> _logger;
    private const string ExchangeName = "payguard.events";
    private const string QueueName = "payguard.notifications";
    private const string RoutingKey = "transaction.#";

    public RabbitMqChannelSetup(ILogger<RabbitMqChannelSetup> logger)
    {
        _logger = logger;
    }

    public async Task SetupAsync(
        IChannel channel,
        Func<IChannel, BasicDeliverEventArgs, Task> onMessage,
        CancellationToken cancellationToken)
    {
        await channel.ExchangeDeclareAsync(
            exchange: ExchangeName,
            type: ExchangeType.Topic,
            durable: true,
            autoDelete: false,
            cancellationToken: cancellationToken);

        var queueDeclareOk = await channel.QueueDeclareAsync(
            queue: QueueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: cancellationToken);

        await channel.QueueBindAsync(
            queue: queueDeclareOk.QueueName,
            exchange: ExchangeName,
            routingKey: RoutingKey,
            cancellationToken: cancellationToken);

        _logger.LogInformation(
            "Bound queue {Queue} to exchange {Exchange} with routing key {RoutingKey}",
            queueDeclareOk.QueueName, ExchangeName, RoutingKey);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += (sender, args) => onMessage(channel, args);

        await channel.BasicConsumeAsync(
            queue: queueDeclareOk.QueueName,
            autoAck: false,
            consumer: consumer,
            cancellationToken: cancellationToken);

        _logger.LogInformation("Transaction event consumer is now listening for messages");
    }
}
